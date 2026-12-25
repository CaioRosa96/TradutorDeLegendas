using Tdl.Domain.Config;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;
using Tdl.Domain.Subtitles;
using Tdl.Domain.Text;

namespace Tdl.Application.Translation;

/// <summary>
/// Serviço assíncrono de tradução de legendas em lotes concorrentes com cache em 2 níveis e fallback sequencial.
/// </summary>
public sealed class ServicoTraducao
{
    private readonly ITradutor _engine;
    private readonly IEscudoTagsPort _escudo;
    private readonly ICacheTraducaoPort _cache;
    private readonly ILeitorLegendasPort _leitorLegendas;
    private readonly Action<string> _logger;
    private readonly Action<int, int> _progressCallback;
    private readonly Func<bool> _isCancelled;
    private readonly string _provedorCache;
    private readonly int _pausaFallbackMs;
    private readonly object _lockStats = new();
    private readonly object _lockProgresso = new();

    private int _linhasProcessadas;
    private int _totalLinhas;
    private int _linhasTraduzidasSucesso;
    private bool _disjuntorDisparado;

    public ServicoTraducao(
        ITradutor engine,
        IEscudoTagsPort escudo,
        ICacheTraducaoPort cache,
        ILeitorLegendasPort leitorLegendas,
        Action<string> logger,
        Action<int, int> progressCallback,
        Func<bool>? isCancelledCallback = null,
        int pausaFallbackMs = ConstantesPipeline.PausaFallbackMs)
    {
        _engine = engine ?? throw new ArgumentNullException(nameof(engine));
        _escudo = escudo ?? throw new ArgumentNullException(nameof(escudo));
        _cache = cache ?? throw new ArgumentNullException(nameof(cache));
        _leitorLegendas = leitorLegendas ?? throw new ArgumentNullException(nameof(leitorLegendas));
        _logger = logger ?? (_ => { });
        _progressCallback = progressCallback ?? ((_, _) => { });
        _isCancelled = isCancelledCallback ?? (() => false);
        _provedorCache = string.IsNullOrEmpty(engine.IdentificadorCache) ? "google" : engine.IdentificadorCache;
        _pausaFallbackMs = Math.Max(0, pausaFallbackMs);
    }

    public static bool EhErroDisjuntor(Exception exc)
    {
        if (exc is ExcecaoDisjuntorAberto)
            return true;
        var msg = exc.Message.ToLowerInvariant();
        return msg.Contains("circuit breaker", StringComparison.Ordinal)
            || msg.Contains("disjuntor", StringComparison.Ordinal);
    }

    public static List<string> PrepararTextosLote(IReadOnlyList<EventoLegenda> eventos, IReadOnlyList<int> loteIndices)
    {
        var textos = new List<string>(loteIndices.Count);
        foreach (var idx in loteIndices)
        {
            var texto = eventos[idx].Texto
                .Replace("\r\n", @"\N", StringComparison.Ordinal)
                .Replace("\n", @"\N", StringComparison.Ordinal)
                .Replace(@"\N", @" \N ", StringComparison.Ordinal)
                .Replace(@"\n", @" \n ", StringComparison.Ordinal);
            textos.Add(texto);
        }
        return textos;
    }

    public static string[] NormalizarLinhasTraduzidas(string texto, int esperado)
    {
        var linhas = texto.Split('\n');
        if (linhas.Length == esperado + 1 && string.IsNullOrWhiteSpace(linhas[^1]))
            return linhas[..^1];
        return linhas;
    }

    public static List<List<int>> MontarLotes(
        IReadOnlyList<EventoLegenda> eventos,
        IReadOnlyList<int> indicesMap,
        int maxLinhas = ConstantesPipeline.TamanhoLote,
        int maxChars = ConstantesPipeline.LimiteCaracteresLote)
    {
        maxLinhas = Math.Max(1, maxLinhas);
        maxChars = Math.Max(200, maxChars);

        var lotes = new List<List<int>>();
        var loteAtual = new List<int>();
        var charsAtual = 0;

        foreach (var idx in indicesMap)
        {
            var tamLinha = eventos[idx].Texto.Length + 1;
            if (loteAtual.Count > 0 && (loteAtual.Count >= maxLinhas || charsAtual + tamLinha > maxChars))
            {
                lotes.Add(loteAtual);
                loteAtual = [idx];
                charsAtual = tamLinha;
            }
            else
            {
                loteAtual.Add(idx);
                charsAtual += tamLinha;
            }
        }

        if (loteAtual.Count > 0)
            lotes.Add(loteAtual);

        return lotes;
    }

    public async Task<bool> PipelineAsync(
        string origem,
        string destino,
        string idiomaPreferido = "auto",
        string idiomaDestino = "pt",
        string? idiomaOrigem = null,
        CancellationToken ct = default)
    {
        var destNorm = Idiomas.NormalizarDestino(idiomaDestino);
        if (string.IsNullOrEmpty(destNorm))
            throw new ArgumentException($"Idioma de destino invalido ou nao suportado: '{idiomaDestino}'", nameof(idiomaDestino));

        var srcEfetivo = string.IsNullOrWhiteSpace(idiomaOrigem) ? (idiomaPreferido ?? "auto") : idiomaOrigem;
        var srcLang = Idiomas.ParaGoogle(srcEfetivo);

        _logger($"Carregando legendas de {Path.GetFileName(origem)}...");
        DocumentoLegenda doc;
        try
        {
            doc = _leitorLegendas.Carregar(origem);
        }
        catch (Exception ex)
        {
            _logger($"Erro ao carregar legenda: {ex.Message}");
            throw;
        }

        var indicesMap = new List<int>();
        for (var i = 0; i < doc.Eventos.Count; i++)
        {
            if (!string.IsNullOrWhiteSpace(doc.Eventos[i].Texto))
                indicesMap.Add(i);
        }

        _totalLinhas = indicesMap.Count;
        _linhasProcessadas = 0;
        lock (_lockStats)
        {
            _linhasTraduzidasSucesso = 0;
            _disjuntorDisparado = false;
        }

        _logger($"Total de diálogos encontrados: {_totalLinhas}");
        _progressCallback(0, _totalLinhas);

        var lotes = MontarLotes(doc.Eventos, indicesMap);
        using var semaforo = new SemaphoreSlim(ConstantesPipeline.MaxConcorrente, ConstantesPipeline.MaxConcorrente);

        var tarefas = lotes.Select(lote =>
            TraduzirLoteAsync(semaforo, lote, doc.Eventos, srcLang, destNorm, ct));
        await Task.WhenAll(tarefas).ConfigureAwait(false);

        if (Cancelado(ct))
        {
            _logger("[AVISO] Tradução abortada pelo usuário.");
            return false;
        }

        bool disjuntor;
        int sucessos;
        lock (_lockStats)
        {
            disjuntor = _disjuntorDisparado;
            sucessos = _linhasTraduzidasSucesso;
        }

        if (disjuntor)
        {
            _logger("[ERRO CRÍTICO] Tradução interrompida: Circuit Breaker disparado.");
            throw new ExcecaoDisjuntorAberto("Circuit Breaker ABERTO: Abortando para evitar banimentos.");
        }

        if (_totalLinhas > 0 && sucessos == 0)
        {
            _logger("[ERRO CRÍTICO] Falha total: nenhuma linha pôde ser traduzida com sucesso.");
            throw new InvalidOperationException("Falha total na tradução: nenhuma linha foi traduzida.");
        }

        _logger("Salvando arquivo de legendas traduzido...");
        _leitorLegendas.SalvarAtomico(doc, destino);
        return true;
    }

    private bool Cancelado(CancellationToken ct) => ct.IsCancellationRequested || _isCancelled();

    private void AvancarProgresso(int quantidade)
    {
        int atual;
        int total;
        lock (_lockProgresso)
        {
            _linhasProcessadas += quantidade;
            atual = _linhasProcessadas;
            total = _totalLinhas;
        }
        _progressCallback(atual, total);
    }

    private static void RestaurarOriginais(IReadOnlyList<EventoLegenda> eventos, IEnumerable<(int Idx, string TextoOriginal)> pares)
    {
        foreach (var (idx, textoOriginal) in pares)
            eventos[idx].Texto = LimparQuebrasHelper.Compactar(textoOriginal);
    }

    private void SalvarCacheSeguro(string texto, string srcLang, string destLang, string traducao)
    {
        if (texto.Contains("TKGLOSS", StringComparison.Ordinal) || traducao.Contains("TKGLOSS", StringComparison.Ordinal))
            return;
        try
        {
            _cache.Put(texto, srcLang, destLang, traducao, _provedorCache);
        }
        catch (Exception ex)
        {
            _logger($"[Aviso] Falha ao gravar no cache local (ignorada): {ex.Message}");
        }
    }

    private void SalvarLoteCacheSeguro(Dictionary<string, string> itens, string srcLang, string destLang)
    {
        if (itens.Count == 0)
            return;

        var limpos = new Dictionary<string, string>(itens.Count, StringComparer.Ordinal);
        foreach (var (chave, valor) in itens)
        {
            if (!chave.Contains("TKGLOSS", StringComparison.Ordinal) && !valor.Contains("TKGLOSS", StringComparison.Ordinal))
                limpos[chave] = valor;
        }

        if (limpos.Count == 0)
            return;

        try
        {
            _cache.PutMany(limpos, srcLang, destLang, _provedorCache);
        }
        catch (Exception ex)
        {
            _logger($"[Aviso] Falha ao gravar lote no cache local (ignorada): {ex.Message}");
        }
    }

    private async Task TraduzirLoteAsync(
        SemaphoreSlim semaforo,
        List<int> loteIndices,
        List<EventoLegenda> eventos,
        string srcLang,
        string destLang,
        CancellationToken ct)
    {
        if (Cancelado(ct))
            return;

        var textosPreparados = PrepararTextosLote(eventos, loteIndices);
        var bloco = string.Join('\n', textosPreparados);
        var payloadBloco = _escudo.Proteger(bloco, 0);
        var blocoProtegido = payloadBloco.TextoMascarado;

        try
        {
            await semaforo.WaitAsync(ct).ConfigureAwait(false);
        }
        catch (OperationCanceledException)
        {
            return;
        }

        try
        {
            if (Cancelado(ct))
                return;

            try
            {
                var traduzidoCache = _cache.Get(blocoProtegido, srcLang, destLang, _provedorCache);
                List<LinhaProtegida>? payloadsLinhas = null;
                string traduzido;

                if (traduzidoCache is not null)
                {
                    traduzido = traduzidoCache;
                }
                else
                {
                    bool tratadoN2;
                    (tratadoN2, payloadsLinhas) = await TentarCacheNivel2Async(
                        loteIndices, textosPreparados, eventos, srcLang, destLang, ct).ConfigureAwait(false);
                    if (tratadoN2)
                        return;

                    var traduzidoBruto = await _engine.TraduzirAsync(blocoProtegido, srcLang, destLang, ct).ConfigureAwait(false);
                    traduzido = traduzidoBruto ?? throw new InvalidOperationException("Motor de tradução retornou resposta nula.");

                    if (!payloadBloco.PossuiTokens)
                        SalvarCacheSeguro(blocoProtegido, srcLang, destLang, traduzido);
                }

                var traduzidoRestaurado = _escudo.Restaurar(traduzido, payloadBloco);
                var linhasRetornadas = NormalizarLinhasTraduzidas(traduzidoRestaurado, loteIndices.Count);
                var frasesLimpas = linhasRetornadas
                    .Select(static f => LimparQuebrasHelper.Compactar(f.Trim()))
                    .ToArray();

                if (frasesLimpas.Length == loteIndices.Count)
                {
                    for (var i = 0; i < loteIndices.Count; i++)
                        eventos[loteIndices[i]].Texto = frasesLimpas[i];

                    lock (_lockStats)
                        _linhasTraduzidasSucesso += loteIndices.Count;

                    if (payloadsLinhas is not null)
                    {
                        var novosIndividuais = new Dictionary<string, string>(loteIndices.Count, StringComparer.Ordinal);
                        for (var i = 0; i < payloadsLinhas.Count; i++)
                        {
                            var pLinha = payloadsLinhas[i];
                            if (!pLinha.PossuiTokens && !string.IsNullOrEmpty(pLinha.TextoMascarado))
                                novosIndividuais[pLinha.TextoMascarado] = frasesLimpas[i];
                        }
                        SalvarLoteCacheSeguro(novosIndividuais, srcLang, destLang);
                    }
                }
                else
                {
                    await ExecutarFallbackSequencialAsync(
                        loteIndices, textosPreparados, eventos, srcLang, destLang, ct).ConfigureAwait(false);
                }
            }
            catch (ExcecaoAutenticacaoProvedor)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (EhErroDisjuntor(ex))
                {
                    lock (_lockStats)
                        _disjuntorDisparado = true;
                }
                _logger($"[Erro Crítico] Lote ignorado. Motivo: {ex.Message}");
                RestaurarOriginais(eventos, loteIndices.Zip(textosPreparados));
            }
        }
        finally
        {
            semaforo.Release();
        }

        AvancarProgresso(loteIndices.Count);
    }

    private async Task<(bool Tratado, List<LinhaProtegida> Payloads)> TentarCacheNivel2Async(
        List<int> loteIndices,
        List<string> textosPreparados,
        List<EventoLegenda> eventos,
        string srcLang,
        string destLang,
        CancellationToken ct)
    {
        var payloads = new List<LinhaProtegida>(loteIndices.Count);
        var chaves = new List<string>(loteIndices.Count);
        for (var i = 0; i < loteIndices.Count; i++)
        {
            var payload = _escudo.Proteger(textosPreparados[i], loteIndices[i]);
            payloads.Add(payload);
            chaves.Add(payload.TextoMascarado);
        }

        var cacheParcial = _cache.GetMany(chaves, srcLang, destLang, _provedorCache);
        if (cacheParcial.Count == 0)
            return (false, payloads);

        if (chaves.All(cacheParcial.ContainsKey))
        {
            for (var i = 0; i < loteIndices.Count; i++)
            {
                var p = payloads[i];
                var rRest = _escudo.Restaurar(cacheParcial[p.TextoMascarado], p);
                eventos[loteIndices[i]].Texto = LimparQuebrasHelper.Compactar(rRest.Trim());
            }
            lock (_lockStats)
                _linhasTraduzidasSucesso += loteIndices.Count;
            AvancarProgresso(loteIndices.Count);
            return (true, payloads);
        }

        var pendentes = new List<(int Idx, LinhaProtegida Payload)>();
        var acertosParciais = 0;
        for (var i = 0; i < loteIndices.Count; i++)
        {
            var p = payloads[i];
            if (cacheParcial.TryGetValue(p.TextoMascarado, out var trad))
            {
                var rRest = _escudo.Restaurar(trad, p);
                eventos[loteIndices[i]].Texto = LimparQuebrasHelper.Compactar(rRest.Trim());
                acertosParciais++;
            }
            else
            {
                pendentes.Add((loteIndices[i], p));
            }
        }

        if (pendentes.Count > 0)
        {
            await TraduzirSublotePendenteAsync(
                loteIndices.Count, pendentes, acertosParciais, eventos, srcLang, destLang, ct).ConfigureAwait(false);
            AvancarProgresso(loteIndices.Count);
            return (true, payloads);
        }

        return (false, payloads);
    }

    private async Task TraduzirSublotePendenteAsync(
        int totalLote,
        List<(int Idx, LinhaProtegida Payload)> pendentes,
        int acertosParciais,
        List<EventoLegenda> eventos,
        string srcLang,
        string destLang,
        CancellationToken ct)
    {
        try
        {
            var subBloco = string.Join('\n', pendentes.Select(static item => item.Payload.TextoMascarado));
            var subTrad = await _engine.TraduzirAsync(subBloco, srcLang, destLang, ct).ConfigureAwait(false);
            var subLinhas = NormalizarLinhasTraduzidas(subTrad, pendentes.Count);
            if (subLinhas.Length == pendentes.Count)
            {
                var novosLote = new Dictionary<string, string>(pendentes.Count, StringComparer.Ordinal);
                for (var i = 0; i < pendentes.Count; i++)
                {
                    var (idx, pLinha) = pendentes[i];
                    var rRest = _escudo.Restaurar(subLinhas[i], pLinha);
                    var fLimpa = LimparQuebrasHelper.Compactar(rRest.Trim());
                    eventos[idx].Texto = fLimpa;
                    if (!pLinha.PossuiTokens && !string.IsNullOrEmpty(pLinha.TextoMascarado))
                        novosLote[pLinha.TextoMascarado] = fLimpa;
                }
                SalvarLoteCacheSeguro(novosLote, srcLang, destLang);
                lock (_lockStats)
                    _linhasTraduzidasSucesso += totalLote;
                return;
            }
        }
        catch (ExcecaoAutenticacaoProvedor)
        {
            throw;
        }
        catch (Exception ex)
        {
            if (EhErroDisjuntor(ex))
            {
                lock (_lockStats)
                {
                    _disjuntorDisparado = true;
                    _linhasTraduzidasSucesso += acertosParciais;
                }
                RestaurarOriginais(eventos, pendentes.Select(static p => (p.Idx, p.Payload.TextoOriginal)));
                return;
            }
        }

        await ExecutarFallbackPendentesAsync(pendentes, acertosParciais, eventos, srcLang, destLang, ct).ConfigureAwait(false);
    }

    private async Task ExecutarFallbackPendentesAsync(
        List<(int Idx, LinhaProtegida Payload)> pendentes,
        int acertosParciais,
        List<EventoLegenda> eventos,
        string srcLang,
        string destLang,
        CancellationToken ct)
    {
        lock (_lockStats)
            _linhasTraduzidasSucesso += acertosParciais;

        for (var pos = 0; pos < pendentes.Count; pos++)
        {
            if (Cancelado(ct))
            {
                RestaurarOriginais(eventos, pendentes.Skip(pos).Select(static p => (p.Idx, p.Payload.TextoOriginal)));
                break;
            }

            var (idxPend, pPend) = pendentes[pos];
            string rPend;
            try
            {
                rPend = await _engine.TraduzirAsync(pPend.TextoMascarado, srcLang, destLang, ct).ConfigureAwait(false);
            }
            catch (ExcecaoAutenticacaoProvedor)
            {
                throw;
            }
            catch (Exception ex)
            {
                if (EhErroDisjuntor(ex))
                {
                    lock (_lockStats)
                        _disjuntorDisparado = true;
                    RestaurarOriginais(eventos, pendentes.Skip(pos).Select(static p => (p.Idx, p.Payload.TextoOriginal)));
                    break;
                }
                eventos[idxPend].Texto = LimparQuebrasHelper.Compactar(pPend.TextoOriginal);
                continue;
            }

            if (!pPend.PossuiTokens)
                SalvarCacheSeguro(pPend.TextoMascarado, srcLang, destLang, rPend);

            var rRest = _escudo.Restaurar(rPend, pPend);
            eventos[idxPend].Texto = LimparQuebrasHelper.Compactar(rRest);
            lock (_lockStats)
                _linhasTraduzidasSucesso++;

            if (_pausaFallbackMs > 0)
                await Task.Delay(_pausaFallbackMs, ct).ConfigureAwait(false);
        }
    }

    private async Task ExecutarFallbackSequencialAsync(
        List<int> loteIndices,
        List<string> textosPreparados,
        List<EventoLegenda> eventos,
        string srcLang,
        string destLang,
        CancellationToken ct)
    {
        _logger("[Aviso] Dessincronia no lote. Executando fallback sequencial...");

        for (var pos = 0; pos < loteIndices.Count; pos++)
        {
            if (Cancelado(ct))
            {
                RestaurarOriginais(eventos, loteIndices.Skip(pos).Zip(textosPreparados.Skip(pos)));
                break;
            }

            var idx = loteIndices[pos];
            var texto = textosPreparados[pos];
            var payload = _escudo.Proteger(texto, idx);
            var r = _cache.Get(payload.TextoMascarado, srcLang, destLang, _provedorCache);
            var consultouRede = false;

            if (r is null)
            {
                try
                {
                    r = await _engine.TraduzirAsync(payload.TextoMascarado, srcLang, destLang, ct).ConfigureAwait(false);
                    consultouRede = true;
                }
                catch (ExcecaoAutenticacaoProvedor)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (EhErroDisjuntor(ex))
                    {
                        lock (_lockStats)
                            _disjuntorDisparado = true;
                        RestaurarOriginais(eventos, loteIndices.Skip(pos).Zip(textosPreparados.Skip(pos)));
                        break;
                    }
                    eventos[idx].Texto = LimparQuebrasHelper.Compactar(texto);
                    continue;
                }

                if (!payload.PossuiTokens)
                    SalvarCacheSeguro(payload.TextoMascarado, srcLang, destLang, r);
            }

            var rRestaurado = _escudo.Restaurar(r, payload);
            eventos[idx].Texto = LimparQuebrasHelper.Compactar(rRestaurado);
            lock (_lockStats)
                _linhasTraduzidasSucesso++;

            if (Cancelado(ct))
            {
                RestaurarOriginais(eventos, loteIndices.Skip(pos + 1).Zip(textosPreparados.Skip(pos + 1)));
                break;
            }

            if (consultouRede && _pausaFallbackMs > 0)
                await Task.Delay(_pausaFallbackMs, ct).ConfigureAwait(false);
        }
    }
}
