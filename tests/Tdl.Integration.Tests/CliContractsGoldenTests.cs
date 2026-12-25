using System.Text.Json;
using Tdl.Cli;
using Tdl.Domain.Contracts;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Ports;
using Tdl.Domain.Subtitles;
using Tdl.Presentation.Logging;

namespace Tdl.Integration.Tests;

public sealed class CliContractsGoldenTests : IDisposable
{
    private readonly string _tmpDir;
    private readonly JsonDocument _golden;

    public CliContractsGoldenTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_cli_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
        var path = Path.Combine(AppContext.BaseDirectory, "GoldenData", "cli_contracts_golden", "contracts_golden.json");
        _golden = JsonDocument.Parse(File.ReadAllText(path));
    }

    public void Dispose()
    {
        _golden.Dispose();
        if (Directory.Exists(_tmpDir))
        {
            try { Directory.Delete(_tmpDir, recursive: true); } catch (IOException) { }
        }
    }

    private void AssertChavesIguaisGolden(string cenario, string jsonObtido)
    {
        using var obtDoc = JsonDocument.Parse(jsonObtido.Trim());
        var espProps = _golden.RootElement.GetProperty(cenario).GetProperty("payload")
            .EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToList();
        var obtProps = obtDoc.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n).ToList();

        Assert.Equal(espProps, obtProps);
    }

    [Fact]
    public async Task Cli_CheckJson_AtendeContratoGolden()
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var runner = new CliRunner(
            stdout, stderr, new StringReader(string.Empty),
            new LoggerRotativo(), _tmpDir,
            new StubMidia(true, [], []),
            new StubGpu(),
            cacheOverride: new StubCache());

        var prevLog = Environment.GetEnvironmentVariable("TRADUTOR_LOG_DIR");
        Environment.SetEnvironmentVariable("TRADUTOR_LOG_DIR", Path.Combine(_tmpDir, "logs"));
        try
        {
            var code = await runner.ExecutarAsync(["--check", "--json"]);
            Assert.Equal(0, code);
            Assert.Equal(string.Empty, stderr.ToString());
            AssertChavesIguaisGolden("check_ok", stdout.ToString());

            using var doc = JsonDocument.Parse(stdout.ToString().Trim());
            Assert.Equal(1, doc.RootElement.GetProperty("cache_sqlite").GetProperty("schema_version").GetInt32());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TRADUTOR_LOG_DIR", prevLog);
        }
    }

    [Fact]
    public async Task Cli_CodigosSaida_0_A_6_AtendemContratosGolden()
    {
        var srt = Path.Combine(_tmpDir, "legenda.srt");
        File.WriteAllText(srt, "1\n00:00:01,000 --> 00:00:02,000\nHello\n");
        var mkv = Path.Combine(_tmpDir, "video.mkv");
        File.WriteAllBytes(mkv, [1, 2, 3]);

        // Exit 0
        await VerificarCenarioAsync("exit_0_sucesso", 0,
            ["--headless", "-i", srt, "-d", "pt-br", "--json-output"],
            new StubMidia(true, [], []), (_, _) => new StubTradutor(_ => "Olá"));

        // Limpa saída do cenário anterior para não cair na política de conflito ("pular")
        var srtSaida = Path.Combine(_tmpDir, "legenda_PT.srt");
        if (File.Exists(srtSaida)) File.Delete(srtSaida);

        // Exit 1
        await VerificarCenarioAsync("exit_1_erro_fatal", 1,
            ["--headless", "-i", Path.Combine(_tmpDir, "inexistente.mkv"), "--json-output"],
            new StubMidia(true, [], []), (_, _) => new StubTradutor(_ => "Olá"));

        // Exit 2
        await VerificarCenarioAsync("exit_2_ignorado", 2,
            ["--headless", "-i", mkv, "-d", "pt-br", "--skip-if-target-exists", "--json-output"],
            new StubMidia(true, ["por", "eng"], []), (_, _) => new StubTradutor(_ => "Olá"));

        // Exit 3
        await VerificarCenarioAsync("exit_3_disjuntor", 3,
            ["--headless", "-i", srt, "-d", "pt", "--json-output"],
            new StubMidia(true, [], []), (_, _) => new StubTradutor(_ => throw new ExcecaoDisjuntorAberto("aberto")));

        // Exit 4
        await VerificarCenarioAsync("exit_4_sem_legenda", 4,
            ["--headless", "-i", mkv, "-d", "pt", "--json-output"],
            new StubMidia(true, [], [mkv]), (_, _) => new StubTradutor(_ => "Olá"));

        // Exit 5
        await VerificarCenarioAsync("exit_5_dependencia_ausente", 5,
            ["--headless", "-i", mkv, "-d", "pt", "--json-output"],
            new StubMidia(false, [], []), (_, _) => new StubTradutor(_ => "Olá"));

        // Exit 6
        await VerificarCenarioAsync("exit_6_autenticacao", 6,
            ["--headless", "-i", srt, "-d", "pt", "--provider", "deepl", "--json-output"],
            new StubMidia(true, [], []), (_, _) => new StubTradutor(_ => throw new ExcecaoAutenticacaoProvedor("Credencial invalida")));
    }

    private async Task VerificarCenarioAsync(
        string cenario,
        int exitEsperado,
        string[] args,
        IManipuladorMidiaPort midia,
        Func<string, string, ITradutor> tradutorFactory)
    {
        var stdout = new StringWriter();
        var stderr = new StringWriter();
        var logDir = Path.Combine(_tmpDir, "logs");
        var prevLog = Environment.GetEnvironmentVariable("TRADUTOR_LOG_DIR");
        Environment.SetEnvironmentVariable("TRADUTOR_LOG_DIR", logDir);
        try
        {
            var runner = new CliRunner(
                stdout, stderr, new StringReader(string.Empty),
                new LoggerRotativo(), _tmpDir,
                midiaOverride: midia,
                gpuOverride: new StubGpu(),
                tradutorFactoryOverride: tradutorFactory,
                cacheOverride: new StubCache(),
                leitorOverride: new StubLeitor());

            var code = await runner.ExecutarAsync(args);
            Assert.Equal(exitEsperado, code);
            AssertChavesIguaisGolden(cenario, stdout.ToString());
        }
        finally
        {
            Environment.SetEnvironmentVariable("TRADUTOR_LOG_DIR", prevLog);
        }
    }

    private sealed class StubTradutor(Func<string, string> fn) : ITradutor
    {
        public string IdentificadorCache => "google";
        public Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default) =>
            Task.FromResult(fn(texto));
    }

    private sealed class StubCache : ICacheTraducaoPort
    {
        public string? Get(string texto, string srcLang, string destLang, string provedor = "google") => null;
        public void Put(string texto, string srcLang, string destLang, string textoTraduzido, string provedor = "google") { }
        public Dictionary<string, string> GetMany(IReadOnlyList<string> textos, string srcLang, string destLang, string provedor = "google") => [];
        public void PutMany(IReadOnlyDictionary<string, string> itens, string srcLang = "auto", string destLang = "pt", string provedor = "google") { }
        public long ContarTraducoes() => 0;
        public long ObterTamanhoBytes() => 0;
        public void LimparTudo() { }
        public int ObterVersaoSchema() => 1;
    }

    private sealed class StubLeitor : ILeitorLegendasPort
    {
        public DocumentoLegenda Carregar(string caminho)
        {
            var d = new DocumentoLegenda();
            d.Eventos.Add(new EventoLegenda { InicioMs = 1000, FimMs = 2000, Texto = "Hello" });
            return d;
        }
        public void SalvarAtomico(DocumentoLegenda documento, string caminhoDestino) =>
            File.WriteAllText(caminhoDestino, "OK");
    }

    private sealed class StubGpu : IDetectorHardwareGpuPort
    {
        public InfoGpu Detectar() => new(true, "nvidia", "RTX 4060", 8192, 6500, false, true, true);
        public (bool Cabe, string Motivo) CabeNaVram(string modeloId, InfoGpu infoGpu) => (true, "diag_gpu_offload_ok");
    }

    private sealed class StubMidia(bool disponivel, string[] idiomas, string[] semLegenda) : IManipuladorMidiaPort
    {
        public bool DependenciasDisponiveis() => disponivel;
        public string? ObterCaminhoMkvToolNix() => disponivel ? "C:/MKVToolNix" : null;
        public string? ObterCaminhoFfmpeg() => "C:/ffmpeg/ffmpeg.exe";
        public IReadOnlyList<TrilhaMidia> ListarTrilhas(string arquivo) => [];
        public IReadOnlyList<string> ListarIdiomasLegendas(IReadOnlyList<string> arquivos) => idiomas;
        public HashSet<string> IdentificarVideosSemLegenda(IReadOnlyList<string> arquivos) => semLegenda.ToHashSet(StringComparer.OrdinalIgnoreCase);
        public (string CaminhoLegenda, string IdiomaReal) ExtrairLegenda(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger) =>
            throw new NotSupportedException();
        public (string CaminhoAudio, string IdiomaReal) ExtrairAudio(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger) =>
            throw new NotSupportedException();
        public string EmbutirLegenda(string video, string legenda, string saida, string idiomaDestino, Action<string> logger) => saida;
    }
}
