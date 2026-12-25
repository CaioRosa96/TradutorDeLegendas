using Tdl.Application.Orchestration;
using Tdl.Application.Strategies;
using Tdl.Application.Transcription;
using Tdl.Application.Translation;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Glossary;
using Tdl.Domain.Ports;
using Tdl.Domain.Subtitles;

namespace Tdl.Application.Tests;

public sealed class ApplicationServicesTests
{
    [Fact]
    public async Task ServicoTraducao_BloqueiaTkglossNoCacheEUsaTetoDuplo()
    {
        var doc = new DocumentoLegenda();
        for (var i = 0; i < 10; i++)
            doc.Eventos.Add(new EventoLegenda { Texto = new string('A', 600) });

        var lotes = ServicoTraducao.MontarLotes(doc.Eventos, Enumerable.Range(0, 10).ToList());
        Assert.True(lotes.Count >= 2);
        Assert.All(lotes, lote => Assert.True(lote.Sum(i => doc.Eventos[i].Texto.Length) <= 3500));

        var docGloss = new DocumentoLegenda();
        docGloss.Eventos.Add(new EventoLegenda { Texto = "Goku atacou!" });
        var cache = new FakeCacheTraducao();
        var leitor = new FakeLeitorLegendas(docGloss);
        var escudo = new EscudoGlossario(new Dictionary<string, string> { ["Goku"] = "Goku" });
        var motor = new FakeTradutor((t, _, _) => t.Replace("atacou", "struck", StringComparison.Ordinal));
        var destino = Path.Combine(Path.GetTempPath(), $"tdl_app_{Guid.NewGuid():N}.srt");
        try
        {
            var svc = new ServicoTraducao(motor, escudo, cache, leitor, _ => { }, (_, _) => { }, pausaFallbackMs: 0);
            var ok = await svc.PipelineAsync("orig.srt", destino, "pt", "en");

            Assert.True(ok);
            Assert.Equal("Goku struck!", docGloss.Eventos[0].Texto);
            Assert.Equal(0, cache.ContarTraducoes());
        }
        finally
        {
            if (File.Exists(destino)) File.Delete(destino);
        }
    }

    [Fact]
    public async Task ServicoTraducao_DessincroniaAcionaFallbackSequencialEPreservaLinhasVazias()
    {
        var linhas = ServicoTraducao.NormalizarLinhasTraduzidas("A\n\nC\n", esperado: 3);
        Assert.Equal(["A", "", "C"], linhas);

        var doc = new DocumentoLegenda();
        doc.Eventos.Add(new EventoLegenda { Texto = "Line 1" });
        doc.Eventos.Add(new EventoLegenda { Texto = "Line 2" });

        var cache = new FakeCacheTraducao();
        var leitor = new FakeLeitorLegendas(doc);
        var motor = new FakeTradutor((t, _, _) => t.Contains('\n') ? "APENAS_UMA_LINHA" : $"TRAD_{t}");
        var logs = new List<string>();
        var destino = Path.Combine(Path.GetTempPath(), $"tdl_fb_{Guid.NewGuid():N}.srt");
        try
        {
            var svc = new ServicoTraducao(motor, new EscudoGlossario(), cache, leitor, logs.Add, (_, _) => { }, pausaFallbackMs: 0);
            var ok = await svc.PipelineAsync("orig.srt", destino, "en", "pt");

            Assert.True(ok);
            Assert.Contains(logs, l => l.Contains("fallback sequencial", StringComparison.OrdinalIgnoreCase));
            Assert.Equal("TRAD_Line 1", doc.Eventos[0].Texto);
            Assert.Equal("TRAD_Line 2", doc.Eventos[1].Texto);
        }
        finally
        {
            if (File.Exists(destino)) File.Delete(destino);
        }
    }

    [Fact]
    public async Task ServicoTraducao_AntiFalhaSilenciosa_NaoSalvaSeDisjuntorOuZeroSucesso()
    {
        var doc = new DocumentoLegenda();
        doc.Eventos.Add(new EventoLegenda { Texto = "Hello" });
        var leitor = new FakeLeitorLegendas(doc);
        var motorDisjuntor = new FakeTradutor((_, _, _) => throw new ExcecaoDisjuntorAberto("aberto"));
        var destino = Path.Combine(Path.GetTempPath(), $"tdl_cb_{Guid.NewGuid():N}.srt");

        var svc = new ServicoTraducao(motorDisjuntor, new EscudoGlossario(), new FakeCacheTraducao(), leitor, _ => { }, (_, _) => { }, pausaFallbackMs: 0);
        await Assert.ThrowsAsync<ExcecaoDisjuntorAberto>(() => svc.PipelineAsync("orig.srt", destino, "en", "pt"));
        Assert.Equal(0, leitor.VezesSalvo);
        Assert.False(File.Exists(destino));
    }

    [Fact]
    public async Task TradutorTextosExtensos_NaoSalvaFalhaParcialNoCache()
    {
        var cache = new FakeCacheTraducao();
        var motor = new FakeTradutor((t, _, _) =>
        {
            if (t.Contains("Primeira", StringComparison.Ordinal) && t.Contains("Segunda", StringComparison.Ordinal))
                throw new InvalidOperationException("Falha bloco");
            if (t.Contains("Erro", StringComparison.Ordinal))
                throw new InvalidOperationException("Falha item");
            return $"[OK]{t}";
        });

        var tradutor = new TradutorTextosExtensos(motor, cache, limiteCaracteres: 120);
        const string parcial = "\n\nPrimeira frase. Segunda frase com Erro.\n\n";
        var res = await tradutor.TraduzirAsync(parcial, "en", "pt");
        Assert.Contains("[OK]", res);
        Assert.Contains("Erro", res);
        Assert.Equal(0, cache.ContarTraducoes());
    }

    [Fact]
    public void ProcessadorVideo_AviEmManterOriginal_PreservaApenasLegendaExterna()
    {
        var proc = new ProcessadorVideo(
            _ => { }, (_, _) => { }, _ => true, () => true,
            new FakeTradutor(), new FakeCacheTraducao(), new FakeLeitorLegendas(new DocumentoLegenda()),
            _ => new EscudoGlossario(), new FakeManipuladorMidia(),
            config: new ConfiguracaoPipeline(FormatoSaidaVideo: "manter_original"));

        var caminhos = proc.GetOutputPaths("filme.avi", "pt", "filme_ORIGINAL.ass");
        Assert.Null(caminhos.Video);
        Assert.Equal("filme_PT.srt", caminhos.Legenda);
    }

    [Fact]
    public void ProcessadorBase_CancelamentoPreservaLegendaPreexistenteEOrigem()
    {
        var tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_pres_{Guid.NewGuid():N}");
        Directory.CreateDirectory(tmpDir);
        try
        {
            var preexistente = Path.Combine(tmpDir, "video_PT.srt");
            var origem = Path.Combine(tmpDir, "video.mkv");
            File.WriteAllText(preexistente, "INTACTO");
            File.WriteAllText(origem, "VIDEO");

            ProcessadorArquivoBase.LimparLegendaIntermediaria(preexistente, origem, false, legendaPreexistente: true, legendaGeradaNestaExecucao: false);
            Assert.True(File.Exists(preexistente));

            ProcessadorArquivoBase.LimparLegendaIntermediaria(origem, origem, false, legendaPreexistente: false, legendaGeradaNestaExecucao: true);
            Assert.True(File.Exists(origem));
        }
        finally
        {
            Directory.Delete(tmpDir, recursive: true);
        }
    }

    [Fact]
    public async Task Orquestrador_AbortaFilaAoAbrirDisjuntorEResetaEstado()
    {
        var chamadas = 0;
        var motor = new FakeTradutor((_, _, _) =>
        {
            chamadas++;
            throw new ExcecaoDisjuntorAberto("aberto");
        });
        var doc = new DocumentoLegenda();
        doc.Eventos.Add(new EventoLegenda { Texto = "Hello" });

        var orq = new OrquestradorTraducoes(
            (_, _) => motor,
            new FakeCacheTraducao(),
            new FakeLeitorLegendas(doc),
            _ => new EscudoGlossario(),
            new FakeManipuladorMidia());

        var logs = new List<string>();
        var finalizou = false;
        orq.DefinirPortaInteracao(new FakeInteracao(logs, () => finalizou = true));

        await orq.ProcessarArquivosAsync(["a.srt", "b.srt", "c.srt"], "en", "pt", false, null);
        Assert.Equal(1, chamadas);
        Assert.False(orq.IsRunning);
        Assert.True(finalizou);
        Assert.Contains(logs, l => l.Contains("Disjuntor aberto", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task TranscritorResiliente_FazFallbackGpuParaCpu()
    {
        var gpu = new FakeTranscritor(true, () => throw new ExcecaoErroRuntimeGpu("OOM VRAM"));
        var cpu = new FakeTranscritor(true, () => new ResultadoTranscricao("out.srt", "ja", 1.2));
        var res = new TranscritorResiliente(gpu, cpu);

        var r = await res.TranscreverAsync("audio.wav", "jpn");
        Assert.Equal("out.srt", r.CaminhoSrt);
    }

    [Fact]
    public async Task ProcessadorVideo_RecusaWhisperRetornaFalseSemErroCritico()
    {
        var midiaSemLegenda = new FakeManipuladorMidiaSemLegenda();
        var proc = new ProcessadorVideo(
            _ => { }, (_, _) => { }, _ => true, () => true,
            new FakeTradutor(), new FakeCacheTraducao(), new FakeLeitorLegendas(new DocumentoLegenda()),
            _ => new EscudoGlossario(), midiaSemLegenda,
            askWhisperCb: _ => false);

        var ok = await proc.ProcessAsync("sem_legenda.mkv", "auto", "pt", false);
        Assert.False(ok);
    }

    private sealed class FakeManipuladorMidiaSemLegenda : IManipuladorMidiaPort
    {
        public bool DependenciasDisponiveis() => true;
        public string? ObterCaminhoMkvToolNix() => "C:/MKVToolNix";
        public string? ObterCaminhoFfmpeg() => "C:/ffmpeg/ffmpeg.exe";
        public IReadOnlyList<TrilhaMidia> ListarTrilhas(string arquivo) => [];
        public IReadOnlyList<string> ListarIdiomasLegendas(IReadOnlyList<string> arquivos) => [];
        public HashSet<string> IdentificarVideosSemLegenda(IReadOnlyList<string> arquivos) => arquivos.ToHashSet();
        public (string CaminhoLegenda, string IdiomaReal) ExtrairLegenda(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger) =>
            throw new InvalidOperationException("Nenhuma legenda (.ass ou .srt) encontrada neste MKV.");
        public (string CaminhoAudio, string IdiomaReal) ExtrairAudio(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger) =>
            throw new NotSupportedException();
        public string EmbutirLegenda(string video, string legenda, string saida, string idiomaDestino, Action<string> logger) =>
            throw new NotSupportedException();
    }

    private sealed class FakeTranscritor(bool disponivel, Func<ResultadoTranscricao> acao) : ITranscritor
    {
        public bool EstaDisponivel() => disponivel;
        public Task<ResultadoTranscricao> TranscreverAsync(string caminhoAudio, string idioma = "auto", CancellationToken ct = default) =>
            Task.FromResult(acao());
    }

    private sealed class FakeInteracao(List<string> logs, Action aoConcluir) : IInteracaoUsuarioPort
    {
        public void Log(string mensagem) => logs.Add(mensagem);
        public void Progresso(int atual, int total) { }
        public bool ConfirmarSobrescrita(string nomesArquivos) => true;
        public string EscolherFormatoSaida(string nomeArquivo, string extensao) => "converter_mkv";
        public bool SolicitarDependencias() => true;
        public bool AutorizarWhisper(string nomeArquivo) => true;
        public void AoConcluir() => aoConcluir();
    }
}
