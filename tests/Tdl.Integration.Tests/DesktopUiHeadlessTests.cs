using System.Buffers.Binary;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Avalonia.Headless.XUnit;
using Microsoft.Data.Sqlite;
using Tdl.Adapters.Persistence.Sqlite;
using Tdl.Desktop;
using Tdl.Desktop.Audio;
using Tdl.Desktop.Modals;
using Tdl.Desktop.Themes;
using Tdl.Desktop.Views;
using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;
using Tdl.Domain.Versioning;
using Tdl.Presentation.Localization;
using Tdl.Presentation.Themes;
using Tdl.Presentation.Updates;

namespace Tdl.Integration.Tests;

public sealed class DesktopUiHeadlessTests : IDisposable
{
    private readonly string _tmpDir;

    public DesktopUiHeadlessTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_desktop_tests_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
        ServicoI18n.Inicializar("pt-br");
        CatalogoTemas.Inicializar("escuro");
    }

    public void Dispose()
    {
        ServicoI18n.Inicializar("pt-br");
        CatalogoTemas.Inicializar("escuro");
        SqliteConnection.ClearAllPools();
        if (Directory.Exists(_tmpDir))
        {
            try { Directory.Delete(_tmpDir, recursive: true); } catch (IOException) { }
        }
    }

    private DependenciasDesktopContext CriarContextoIsolado() =>
        new(
            diretorioBase: _tmpDir,
            midiaOverride: new FakeMidia(),
            gpuOverride: new FakeGpu(),
            verificarAtualizacoesAoIniciarPermitido: false);

    [AvaloniaFact]
    public void MainWindow_GerenciaFilaTrocaTemasEIdiomasAoVivo()
    {
        var ctx = CriarContextoIsolado();
        var window = new MainWindow(ctx);
        window.Show();

        Assert.Equal(InfoVersao.TituloJanela(ServicoI18n.T("app_nome")), window.Title);
        Assert.Equal(3, window.AdicionarArquivosExternos(["ep1.mkv", "ep2.srt", "ep3.ass", "ignorar.pdf", "ep1.MKV"]));
        Assert.Equal(3, window.Fila.Count);

        foreach (var tema in new[] { "escuro", "claro", "alto_contraste", "ms_dos" })
        {
            window.AplicarTema(tema);
            var paleta = CatalogoTemas.ObterPaletaAtiva();
            Assert.Equal(tema, paleta.Chave);
            if (tema == "ms_dos")
            {
                Assert.Equal("Consolas", ThemeManager.FonteAtual.Name);
                Assert.Equal(0, ThemeManager.RaioAtual.TopLeft);
                Assert.Equal(2, ThemeManager.BordaAtual.Left);
            }
        }

        foreach (var idioma in ServicoI18n.OrdemIdiomas)
        {
            window.AplicarIdioma(idioma);
            Assert.Equal(idioma, ServicoI18n.ObterIdioma());
            Assert.Equal(InfoVersao.TituloJanela(ServicoI18n.T("app_nome")), window.Title);
            Assert.DoesNotContain("app_nome", window.Title ?? string.Empty);
        }

        window.Close();
    }

    [AvaloniaFact]
    public void Modais_InstanciamSemExcecoesComContextoIsolado()
    {
        var ctx = CriarContextoIsolado();
        ctx.CarregadorGlossario.GarantirEstrutura();

        var mTemas = new ModalTemasWindow(ctx, _ => { });
        var mGrimorio = new ModalGrimorioWindow(ctx);
        var mDep = new ModalDependenciasWindow(ctx, _ => { });
        var mWhisper = new ModalConfirmacaoWhisperWindow(ctx, "video.mkv", _ => { });
        var mConfig = new ModalConfiguracoesWindow(ctx, _ => { }, () => { });

        Assert.NotNull(mTemas.Content);
        Assert.NotNull(mGrimorio.Content);
        Assert.NotNull(mDep.Content);
        Assert.NotNull(mWhisper.Content);
        Assert.NotNull(mConfig.Content);
    }

    [Fact]
    public void SintetizadorSomWav_GeraCabecalhoRiffPcmValido()
    {
        var wav = SintetizadorSomWav.GerarWavAcordeConclusao();
        Assert.True(wav.Length > 44);
        Assert.Equal("RIFF", Encoding.ASCII.GetString(wav, 0, 4));
        Assert.Equal("WAVE", Encoding.ASCII.GetString(wav, 8, 4));
        Assert.Equal("fmt ", Encoding.ASCII.GetString(wav, 12, 4));
        Assert.Equal("data", Encoding.ASCII.GetString(wav, 36, 4));

        var canais = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(22, 2));
        var sampleRate = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(24, 4));
        var bits = BinaryPrimitives.ReadInt16LittleEndian(wav.AsSpan(34, 2));
        var dataSize = BinaryPrimitives.ReadInt32LittleEndian(wav.AsSpan(40, 4));

        Assert.Equal(1, canais);
        Assert.Equal(22050, sampleRate);
        Assert.Equal(16, bits);
        Assert.InRange(dataSize, 10000, 11200); // ~240ms @ 22050 Hz * 2 bytes
    }

    [Fact]
    public void UpgradeInPlace_V214ParaV300_PreservaDadosECacheSqlite()
    {
        var appDir = Path.Combine(_tmpDir, "instalacao_v214");
        Directory.CreateDirectory(Path.Combine(appDir, "_internal"));
        Directory.CreateDirectory(Path.Combine(appDir, "glossarios"));
        Directory.CreateDirectory(Path.Combine(appDir, "bin"));

        File.WriteAllText(Path.Combine(appDir, "TradutorLegendas.exe"), "EXE_V214");
        File.WriteAllText(Path.Combine(appDir, "_internal", "python311.dll"), "PY311");
        File.WriteAllText(Path.Combine(appDir, ".env"), "DEEPL_API_KEY=segredo_preservado");
        File.WriteAllText(Path.Combine(appDir, "preferencias.json"), "{\"tema\":\"ms_dos\",\"idioma_app\":\"ja\"}");
        File.WriteAllText(Path.Combine(appDir, "glossarios", "Bleach.txt"), "Bankai\nIchigo\n");
        File.WriteAllText(Path.Combine(appDir, "bin", "ggml-tiny.bin"), "MODELO_TINY");

        var dbPath = Path.Combine(appDir, "cache_traducoes.db");
        var cacheV2 = new RepositorioCacheSqlite(dbPath: dbPath);
        cacheV2.Put("Hello world", "en", "pt", "Olá mundo", "google");

        var staging = Path.Combine(_tmpDir, "staging_v3");
        var extraido = Path.Combine(staging, "extraido", "TradutorLegendas");
        Directory.CreateDirectory(Path.Combine(extraido, "locales"));
        File.WriteAllText(Path.Combine(extraido, "TradutorLegendas.exe"), "EXE_V300");
        File.WriteAllText(Path.Combine(extraido, "TradutorLegendas.Cli.exe"), "CLI_V300");
        File.WriteAllText(Path.Combine(extraido, "locales", "pt-br.json"), "{}");

        var plano = new PlanoAtualizacaoDiretorio(
            "v3.0.0", appDir, staging, extraido, Path.Combine(staging, "pkg.zip"),
            Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes("ok"))));

        AplicadorAtualizacaoDiretorio.AplicarEmDiretorio(plano);

        Assert.False(Directory.Exists(Path.Combine(appDir, "_internal")));
        Assert.Equal("EXE_V300", File.ReadAllText(Path.Combine(appDir, "TradutorLegendas.exe")));
        Assert.Equal("CLI_V300", File.ReadAllText(Path.Combine(appDir, "TradutorLegendas.Cli.exe")));
        Assert.Equal("DEEPL_API_KEY=segredo_preservado", File.ReadAllText(Path.Combine(appDir, ".env")));
        Assert.Contains("ms_dos", File.ReadAllText(Path.Combine(appDir, "preferencias.json")));
        Assert.Contains("Bankai", File.ReadAllText(Path.Combine(appDir, "glossarios", "Bleach.txt")));
        Assert.Equal("MODELO_TINY", File.ReadAllText(Path.Combine(appDir, "bin", "ggml-tiny.bin")));

        var cacheV3 = new RepositorioCacheSqlite(dbPath: dbPath);
        Assert.Equal("Olá mundo", cacheV3.Get("Hello world", "en", "pt", "google"));
    }

    private sealed class FakeMidia : IManipuladorMidiaPort
    {
        public bool DependenciasDisponiveis() => true;
        public string? ObterCaminhoMkvToolNix() => "C:\\MKVToolNix";
        public string? ObterCaminhoFfmpeg() => "C:\\FFmpeg";
        public IReadOnlyList<TrilhaMidia> ListarTrilhas(string arquivo) => [];
        public IReadOnlyList<string> ListarIdiomasLegendas(IReadOnlyList<string> arquivos) => [];
        public HashSet<string> IdentificarVideosSemLegenda(IReadOnlyList<string> arquivos) => [];
        public (string CaminhoLegenda, string IdiomaReal) ExtrairLegenda(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger) => (string.Empty, "und");
        public (string CaminhoAudio, string IdiomaReal) ExtrairAudio(string video, string pastaDestino, string? idiomaPreferido, Action<string> logger) => (string.Empty, "und");
        public string EmbutirLegenda(string video, string legenda, string saida, string idiomaDestino, Action<string> logger) => saida;
    }

    private sealed class FakeGpu : IDetectorHardwareGpuPort
    {
        public InfoGpu Detectar() => new(false, string.Empty, string.Empty, 0, 0);
        public (bool Cabe, string Motivo) CabeNaVram(string modeloId, InfoGpu infoGpu) => (false, "diag_gpu_nao_detectada");
    }
}
