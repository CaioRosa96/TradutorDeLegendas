using System.Globalization;

namespace Tdl.Cli;

/// <summary>
/// Parser de argumentos CLI fortemente tipado e zero-reflexão com paridade 1:1 ao argparse da v2.14.0.
/// </summary>
public static class CliArgParser
{
    private static readonly HashSet<string> WhisperDevicesValidos = new(StringComparer.OrdinalIgnoreCase)
        { "auto", "gpu", "cpu" };

    private static readonly HashSet<string> ProvedoresValidos = new(StringComparer.OrdinalIgnoreCase)
        { "google", "deepl", "gemini", "openai_compat" };

    public static (CliOptions? Options, string? Error) Parse(IReadOnlyList<string> args)
    {
        var opts = new CliOptions();

        for (var i = 0; i < args.Count; i++)
        {
            var arg = args[i];
            switch (arg)
            {
                case "-h":
                case "--help":
                    opts.ShowHelp = true;
                    break;
                case "--headless":
                    opts.Headless = true;
                    break;
                case "--check":
                    opts.Check = true;
                    break;
                case "--feed-glossary":
                    opts.FeedGlossary = true;
                    break;
                case "-i":
                case "--input":
                    if (!TryLerValor(args, ref i, arg, out var input, out var errIn)) return (null, errIn);
                    opts.Input = input;
                    break;
                case "-o":
                case "--output-dir":
                    if (!TryLerValor(args, ref i, arg, out var outDir, out var errOut)) return (null, errOut);
                    opts.OutputDir = outDir;
                    break;
                case "-s":
                case "--src":
                    if (!TryLerValor(args, ref i, arg, out var src, out var errSrc)) return (null, errSrc);
                    opts.Src = src;
                    break;
                case "-d":
                case "--dest":
                    if (!TryLerValor(args, ref i, arg, out var dest, out var errDest)) return (null, errDest);
                    opts.Dest = dest;
                    break;
                case "--anime-title":
                    if (!TryLerValor(args, ref i, arg, out var animeTitle, out var errAt)) return (null, errAt);
                    opts.AnimeTitle = animeTitle;
                    break;
                case "--anilist-id":
                    if (!TryLerValor(args, ref i, arg, out var idStr, out var errId)) return (null, errId);
                    if (!int.TryParse(idStr, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idVal))
                        return (null, $"Valor invalido para --anilist-id: '{idStr}'. Esperado inteiro.");
                    opts.AnilistId = idVal;
                    break;
                case "--skip-if-target-exists":
                    opts.SkipIfTargetExists = true;
                    break;
                case "--keep-external-sub":
                    opts.KeepExternalSub = true;
                    break;
                case "--enable-whisper":
                    opts.EnableWhisper = true;
                    break;
                case "--force-whisper":
                    opts.ForceWhisper = true;
                    break;
                case "--whisper-device":
                    if (!TryLerValor(args, ref i, arg, out var dev, out var errDev)) return (null, errDev);
                    if (!WhisperDevicesValidos.Contains(dev))
                        return (null, $"Valor invalido para --whisper-device: '{dev}'. Permitidos: auto, gpu, cpu.");
                    opts.WhisperDevice = dev.ToLowerInvariant();
                    break;
                case "--download-gpu-runtime":
                    opts.DownloadGpuRuntime = true;
                    break;
                case "--provider":
                    if (!TryLerValor(args, ref i, arg, out var prov, out var errProv)) return (null, errProv);
                    if (!ProvedoresValidos.Contains(prov))
                        return (null, $"Valor invalido para --provider: '{prov}'. Permitidos: google, deepl, gemini, openai_compat.");
                    opts.Provider = prov.ToLowerInvariant();
                    break;
                case "--model":
                    if (!TryLerValor(args, ref i, arg, out var model, out var errMod)) return (null, errMod);
                    opts.Model = model;
                    break;
                case "-y":
                case "--overwrite":
                    opts.Overwrite = true;
                    break;
                case "--json-output":
                case "--json":
                    opts.JsonOutput = true;
                    break;
                default:
                    if (arg.StartsWith('-'))
                        return (null, $"Argumento desconhecido: '{arg}'. Use --help para ver as opcoes.");
                    break;
            }
        }

        return (opts, null);
    }

    public static string TextoAjuda => """
        TradutorLegendas.Cli — Interface de Linha de Comando Headless (Native AOT)

        Uso:
          TradutorLegendas.Cli [opcoes]

        Opcoes:
          --headless                Executa sem interface grafica
          --check                   Valida MKVToolNix, FFmpeg, GPU/VRAM, cache SQLite e permissoes
          --feed-glossary           Modo interativo para extrair personagens do AniList
          -i, --input <caminho>     Arquivo de video (.mkv/.mp4/.webm/.avi/.wmv) ou legenda (.srt/.ass/.txt)
          -o, --output-dir <dir>    Diretorio de saida customizado
          -s, --src <idioma>        Idioma de origem (padrao: auto)
          -d, --dest <idioma>       Idioma de destino (padrao: pt)
          --anime-title <titulo>    Titulo canonico do anime para glossario
          --anilist-id <id>         ID do anime no AniList
          --skip-if-target-exists   Retorna codigo 2 se o video ja possuir legenda no destino
          --keep-external-sub       Mantem legenda externa traduzida
          --enable-whisper          Ativa transcricao Whisper quando video nao possui legenda
          --force-whisper           Forca transcricao via Whisper ignorando legendas embutidas
          --whisper-device <modo>   auto | gpu | cpu (padrao: auto)
          --download-gpu-runtime    Autoriza download verificado do runtime GPU Vulkan
          --provider <nome>         google | deepl | gemini | openai_compat (padrao: google)
          --model <nome>            Modelo especifico do provedor
          -y, --overwrite           Sobrescreve arquivos de saida sem perguntar
          --json-output, --json     Emite resultado JSON em linha unica no stdout
          -h, --help                Exibe esta ajuda
        """;

    private static bool TryLerValor(
        IReadOnlyList<string> args,
        ref int index,
        string flag,
        out string valor,
        out string? erro)
    {
        if (index + 1 >= args.Count)
        {
            valor = string.Empty;
            erro = $"O argumento {flag} requer um valor.";
            return false;
        }
        index++;
        valor = args[index];
        erro = null;
        return true;
    }
}
