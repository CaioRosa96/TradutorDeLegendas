using System.Collections.Concurrent;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;
using Tdl.Domain.Text;

namespace Tdl.Application.Translation;

/// <summary>
/// Traduz textos extensos (sinopses, descrições) com orçamento dinâmico, cache e fallback hierárquico.
/// </summary>
public sealed class TradutorTextosExtensos
{
    private readonly ITradutor _tradutor;
    private readonly ICacheTraducaoPort? _cache;
    private readonly ParticionadorTexto _particionador;
    private readonly int _maxConcorrente;
    private readonly Action<string> _logger;
    private readonly Func<bool> _isCancelled;
    private readonly Action<int, int> _progressCallback;
    private readonly string _provedorCache;

    public TradutorTextosExtensos(
        ITradutor tradutor,
        ICacheTraducaoPort? cache = null,
        int limiteCaracteres = 3500,
        int maxConcorrente = 3,
        Action<string>? logger = null,
        Func<bool>? isCancelledCallback = null,
        Action<int, int>? progressCallback = null,
        ParticionadorTexto? particionador = null)
    {
        _tradutor = tradutor ?? throw new ArgumentNullException(nameof(tradutor));
        _cache = cache;
        LimiteCaracteres = Math.Max(1, limiteCaracteres);
        _maxConcorrente = Math.Max(1, maxConcorrente);
        _logger = logger ?? (_ => { });
        _isCancelled = isCancelledCallback ?? (() => false);
        _progressCallback = progressCallback ?? ((_, _) => { });
        _particionador = particionador ?? new ParticionadorTexto(LimiteCaracteres);
        _provedorCache = string.IsNullOrEmpty(tradutor.IdentificadorCache) ? "google" : tradutor.IdentificadorCache;
    }

    public int LimiteCaracteres { get; }

    public List<string> Particionar(string texto) => _particionador.Particionar(texto);

    public async Task<string> TraduzirAsync(
        string texto,
        string idiomaOrigem = "auto",
        string idiomaDestino = "pt",
        CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(texto))
            return texto;

        var destNorm = Idiomas.NormalizarDestino(idiomaDestino) ?? idiomaDestino;
        var srcNorm = Idiomas.ParaGoogle(idiomaOrigem);
        var blocos = Particionar(texto);
        if (blocos.Count == 0 || Cancelado(ct))
            return texto;

        var totalBlocos = blocos.Count;
        var concluidos = 0;
        var cacheMap = ObterCacheEmLote(blocos, srcNorm, destNorm);
        var novosParaCache = new ConcurrentDictionary<string, string>(StringComparer.Ordinal);
        var blocosTraduzidos = new string[totalBlocos];
        using var semaforo = new SemaphoreSlim(_maxConcorrente, _maxConcorrente);

        var tarefas = Enumerable.Range(0, totalBlocos).Select(async idx =>
        {
            var bloco = blocos[idx];
            if (Cancelado(ct))
            {
                blocosTraduzidos[idx] = bloco;
                return;
            }

            if (cacheMap.TryGetValue(bloco, out var cached))
            {
                blocosTraduzidos[idx] = cached;
                _progressCallback(Interlocked.Increment(ref concluidos), totalBlocos);
                return;
            }

            await semaforo.WaitAsync(ct).ConfigureAwait(false);
            try
            {
                if (Cancelado(ct))
                {
                    blocosTraduzidos[idx] = bloco;
                    return;
                }

                var (traduzido, sucessoTotal) = await ExecutarComFallbackAsync(bloco, srcNorm, destNorm, ct)
                    .ConfigureAwait(false);
                if (sucessoTotal && !Cancelado(ct))
                    novosParaCache[bloco] = traduzido;

                blocosTraduzidos[idx] = traduzido;
                _progressCallback(Interlocked.Increment(ref concluidos), totalBlocos);
            }
            finally
            {
                semaforo.Release();
            }
        });

        await Task.WhenAll(tarefas).ConfigureAwait(false);

        if (novosParaCache.Count > 0 && !Cancelado(ct))
            PersistirCacheEmLote(novosParaCache, srcNorm, destNorm);

        return _particionador.RecomporTexto(texto, blocos, blocosTraduzidos);
    }

    private bool Cancelado(CancellationToken ct) => ct.IsCancellationRequested || _isCancelled();

    private Dictionary<string, string> ObterCacheEmLote(IReadOnlyList<string> blocos, string srcLang, string destLang)
    {
        if (_cache is null)
            return [];
        try
        {
            return _cache.GetMany(blocos, srcLang, destLang, _provedorCache);
        }
        catch (Exception ex)
        {
            _logger($"[Aviso] Falha ao consultar cache em lote: {ex.Message}");
            return [];
        }
    }

    private void PersistirCacheEmLote(ConcurrentDictionary<string, string> itens, string srcLang, string destLang)
    {
        if (_cache is null || itens.IsEmpty)
            return;
        try
        {
            _cache.PutMany(itens, srcLang, destLang, _provedorCache);
        }
        catch (Exception ex)
        {
            _logger($"[Aviso] Falha ao persistir lote no cache: {ex.Message}");
        }
    }

    private async Task<(string Texto, bool SucessoTotal)> ExecutarComFallbackAsync(
        string bloco,
        string srcLang,
        string destLang,
        CancellationToken ct)
    {
        try
        {
            var trad = await _tradutor.TraduzirAsync(bloco, srcLang, destLang, ct).ConfigureAwait(false);
            return (trad, true);
        }
        catch (ExcecaoDisjuntorAberto)
        {
            throw;
        }
        catch (Exception ex)
        {
            _logger($"[Aviso] Falha na tradução de bloco ({bloco.Length} chars): {ex.Message}. Executando fallback...");
        }

        if (Cancelado(ct))
            return (bloco, false);

        return await FallbackHierarquicoAsync(bloco, srcLang, destLang, 0, ct).ConfigureAwait(false);
    }

    private async Task<(string Texto, bool SucessoTotal)> FallbackHierarquicoAsync(
        string bloco,
        string srcLang,
        string destLang,
        int nivelInicial,
        CancellationToken ct)
    {
        var delimitadores = _particionador.Delimitadores;
        for (var idxSep = nivelInicial; idxSep < delimitadores.Count; idxSep++)
        {
            var sep = delimitadores[idxSep];
            if (string.IsNullOrEmpty(sep) || sep == " " || !bloco.Contains(sep, StringComparison.Ordinal))
                continue;

            var subBlocos = bloco.Split(sep, StringSplitOptions.None)
                .Where(static p => p.Length > 0)
                .ToList();
            if (subBlocos.Count <= 1)
                continue;

            var subTraduzidos = new List<string>(subBlocos.Count);
            var falhaParcial = false;

            foreach (var sb in subBlocos)
            {
                if (Cancelado(ct))
                {
                    falhaParcial = true;
                    subTraduzidos.Add(sb);
                    continue;
                }

                try
                {
                    var tradSb = await _tradutor.TraduzirAsync(sb, srcLang, destLang, ct).ConfigureAwait(false);
                    subTraduzidos.Add(tradSb);
                }
                catch (ExcecaoDisjuntorAberto)
                {
                    throw;
                }
                catch
                {
                    var (tradRec, okRec) = await FallbackHierarquicoAsync(sb, srcLang, destLang, idxSep + 1, ct)
                        .ConfigureAwait(false);
                    if (!okRec)
                        falhaParcial = true;
                    subTraduzidos.Add(tradRec);
                }
            }

            var recomposto = _particionador.RecomporTexto(bloco, subBlocos, subTraduzidos);
            return (recomposto, !falhaParcial && !Cancelado(ct));
        }

        return (bloco, false);
    }
}
