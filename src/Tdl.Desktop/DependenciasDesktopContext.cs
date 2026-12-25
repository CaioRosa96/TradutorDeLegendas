using System.Diagnostics;
using Tdl.Adapters.Media.Containers;
using Tdl.Adapters.Media.Dependencies;
using Tdl.Adapters.Media.Hardware;
using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Subtitles;
using Tdl.Adapters.Media.Whisper;
using Tdl.Adapters.Persistence.Glossary;
using Tdl.Adapters.Persistence.Preferences;
using Tdl.Adapters.Persistence.Sqlite;
using Tdl.Adapters.Translation;
using Tdl.Adapters.Translation.AniList;
using Tdl.Application.Orchestration;
using Tdl.Application.Transcription;
using Tdl.Domain.Config;
using Tdl.Domain.Ports;
using Tdl.Presentation.Logging;
using Tdl.Presentation.Updates;

namespace Tdl.Desktop;

/// <summary>
/// Contexto de dependências injetável para composição da UI Desktop e isolamento em testes Headless.
/// </summary>
public sealed class DependenciasDesktopContext
{
    public string DiretorioBase { get; }
    public PreferenciasUsuarioRepository PreferenciasRepo { get; }
    public ICacheTraducaoPort CacheRepo { get; }
    public CarregadorGlossarioDisco CarregadorGlossario { get; }
    public LocalizadorFerramentasMidia LocalizadorMidia { get; }
    public IManipuladorMidiaPort ManipuladorMidia { get; }
    public InstaladorDependenciasWinget InstaladorDependencias { get; }
    public IDetectorHardwareGpuPort DetectorGpu { get; }
    public RepositorioModelosWhisper RepoModelosWhisper { get; }
    public RepositorioRuntimeGpu RepoRuntimeGpu { get; }
    public AnalisadorMidiaWhisper AnalisadorWhisper { get; }
    public VerificadorAtualizacao VerificadorAtualizacao { get; }
    public AplicadorAtualizacaoDiretorio AplicadorAtualizacao { get; }
    public LoggerRotativo Logger { get; }
    public bool VerificarAtualizacoesAoIniciarPermitido { get; }

    public DependenciasDesktopContext(
        string? diretorioBase = null,
        ICacheTraducaoPort? cacheOverride = null,
        IManipuladorMidiaPort? midiaOverride = null,
        IDetectorHardwareGpuPort? gpuOverride = null,
        VerificadorAtualizacao? verificadorOverride = null,
        bool verificarAtualizacoesAoIniciarPermitido = true)
    {
        DiretorioBase = string.IsNullOrWhiteSpace(diretorioBase)
            ? AppContext.BaseDirectory
            : Path.GetFullPath(diretorioBase);

        PreferenciasRepo = new PreferenciasUsuarioRepository(diretorioBase: DiretorioBase);
        CacheRepo = cacheOverride ?? new RepositorioCacheSqlite(diretorioExecucao: DiretorioBase);
        CarregadorGlossario = new CarregadorGlossarioDisco(diretorioBase: DiretorioBase);
        LocalizadorMidia = new LocalizadorFerramentasMidia(
            DiretorioBase,
            () => PreferenciasRepo.Carregar().MkvtoolnixCustom,
            () => PreferenciasRepo.Carregar().FfmpegCustom);
        ManipuladorMidia = midiaOverride ?? new AdaptadorMkvToolNixFfmpeg(LocalizadorMidia);
        InstaladorDependencias = new InstaladorDependenciasWinget(LocalizadorMidia, (mkv, ffmpeg) =>
            PreferenciasRepo.Atualizar(p =>
            {
                p.MkvtoolnixCustom = mkv;
                if (!string.IsNullOrWhiteSpace(ffmpeg))
                    p.FfmpegCustom = ffmpeg;
            }));
        DetectorGpu = gpuOverride ?? new DetectorHardwareGpu();
        RepoModelosWhisper = new RepositorioModelosWhisper(DiretorioBase);
        RepoRuntimeGpu = new RepositorioRuntimeGpu(DiretorioBase);
        var midiaAdaptador = new AdaptadorMkvToolNixFfmpeg(LocalizadorMidia);
        AnalisadorWhisper = new AnalisadorMidiaWhisper(LocalizadorMidia, midiaAdaptador, DetectorGpu);
        VerificadorAtualizacao = verificadorOverride ?? new VerificadorAtualizacao();
        AplicadorAtualizacao = new AplicadorAtualizacaoDiretorio();
        Logger = new LoggerRotativo();
        VerificarAtualizacoesAoIniciarPermitido = verificarAtualizacoesAoIniciarPermitido;
    }

    public OrquestradorTraducoes CriarOrquestrador()
    {
        var leitor = new LeitorLegendasArquivo();
        return new OrquestradorTraducoes(
            criarTradutor: (provedor, modelo) => FabricaTradutores.Criar(
                provedor,
                modelo,
                ConstantesPipeline.MaxRetentativas,
                logger: msg => Logger.Info(msg)),
            cache: CacheRepo,
            leitorLegendas: leitor,
            criarEscudo: nomeVideo =>
            {
                var prefs = PreferenciasRepo.Carregar();
                IBuscadorEntidadesPort? buscador = prefs.AutoAlimentarAnilist
                    ? new AdaptadorAniListGraphQl(CarregadorGlossario.DiretorioGlossarios, persistirArquivo: true)
                    : null;
                return CarregadorGlossario.Carregar(nomeVideo, prefs.AutoAlimentarAnilist, buscador);
            },
            midia: ManipuladorMidia,
            criarTranscritor: (modelo, aceleracao, baixarRt, logCb) =>
            {
                var prefs = PreferenciasRepo.Carregar();
                var fabrica = new FabricaTranscritores(
                    DetectorGpu,
                    RepoRuntimeGpu,
                    RepoModelosWhisper,
                    (gpu, cpu, cb) => new TranscritorResiliente(gpu, cpu, cb),
                    DiretorioBase);
                return fabrica.Criar(modelo, aceleracao, prefs.BackendGpuWhisper, baixarRt, logCb);
            },
            gravarLogArquivo: msg => Logger.Info(msg));
    }

    public static void AbrirPastaNoSistema(string? pasta)
    {
        if (string.IsNullOrWhiteSpace(pasta) || !Directory.Exists(pasta))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = pasta,
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
        }
    }

    public static void AbrirUrlNoNavegador(string? url)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;

        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = url,
                UseShellExecute = true,
            });
        }
        catch (Exception)
        {
        }
    }
}
