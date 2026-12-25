using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace Tdl.Adapters.Persistence.Preferences;

/// <summary>
/// Modelo tipado das 18 chaves de preferencias.json com preservação de propriedades desconhecidas.
/// </summary>
public sealed class PreferenciasUsuarioModel
{
    public string IdiomaApp { get; set; } = "pt-br";
    public string Tema { get; set; } = "escuro";
    public bool TocarSom { get; set; } = true;
    public bool AbrirPastaAoConcluir { get; set; }
    public string PoliticaSobrescrita { get; set; } = "perguntar";
    public string FormatoSaidaVideo { get; set; } = "perguntar";
    public bool VerificarAtualizacoesAoIniciar { get; set; } = true;
    public string MkvtoolnixCustom { get; set; } = string.Empty;
    public string FfmpegCustom { get; set; } = string.Empty;
    public bool AutoAlimentarAnilist { get; set; } = true;
    public bool TranscricaoHabilitada { get; set; }
    public string ModeloWhisper { get; set; } = "small";
    public string CaminhoWhisperfile { get; set; } = string.Empty;
    public bool ForcarTranscricao { get; set; }
    public string AceleracaoWhisper { get; set; } = "auto";
    public string BackendGpuWhisper { get; set; } = "auto";
    public string ProvedorTraducao { get; set; } = "google";
    public string ModeloTraducao { get; set; } = string.Empty;

    [JsonExtensionData]
    public Dictionary<string, JsonElement>? Extras { get; set; }
}

[JsonSourceGenerationOptions(
    PropertyNamingPolicy = JsonKnownNamingPolicy.SnakeCaseLower,
    WriteIndented = true,
    DefaultIgnoreCondition = JsonIgnoreCondition.Never)]
[JsonSerializable(typeof(PreferenciasUsuarioModel))]
internal sealed partial class PreferenciasJsonContext : JsonSerializerContext;

/// <summary>
/// Repositório thread-safe e atômico de preferências do usuário em preferencias.json.
/// </summary>
public sealed class PreferenciasUsuarioRepository
{
    private readonly object _lock = new();
    private static readonly PreferenciasJsonContext JsonContext = new(new JsonSerializerOptions
    {
        WriteIndented = true,
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    });

    private PreferenciasUsuarioModel? _cache;

    public string ArquivoPreferencias { get; }

    public PreferenciasUsuarioRepository(string? caminhoArquivo = null, string? diretorioBase = null)
    {
        var baseDir = diretorioBase ?? AppContext.BaseDirectory;
        ArquivoPreferencias = string.IsNullOrWhiteSpace(caminhoArquivo)
            ? Path.Combine(baseDir, "preferencias.json")
            : Path.GetFullPath(caminhoArquivo);
    }

    public PreferenciasUsuarioModel Carregar()
    {
        lock (_lock)
        {
            if (_cache is not null)
                return _cache;

            if (File.Exists(ArquivoPreferencias))
            {
                try
                {
                    var json = File.ReadAllText(ArquivoPreferencias, Encoding.UTF8);
                    var carregado = JsonSerializer.Deserialize(json, PreferenciasJsonContext.Default.PreferenciasUsuarioModel);
                    if (carregado is not null)
                    {
                        _cache = carregado;
                        return _cache;
                    }
                }
                catch (Exception)
                {
                }
            }

            _cache = new PreferenciasUsuarioModel();
            return _cache;
        }
    }

    public void Atualizar(Action<PreferenciasUsuarioModel> mutacao)
    {
        lock (_lock)
        {
            var model = Carregar();
            mutacao(model);
            Salvar(model);
        }
    }

    public void Salvar(PreferenciasUsuarioModel? model = null)
    {
        lock (_lock)
        {
            var dados = model ?? Carregar();
            _cache = dados;

            var dirPai = Path.GetDirectoryName(ArquivoPreferencias);
            if (!string.IsNullOrWhiteSpace(dirPai))
                Directory.CreateDirectory(dirPai);

            var tempPath = $"{ArquivoPreferencias}.{Environment.ProcessId}_{Environment.CurrentManagedThreadId}.tmp";
            try
            {
                var json = JsonSerializer.Serialize(dados, JsonContext.PreferenciasUsuarioModel);
                using (var fs = new FileStream(tempPath, FileMode.Create, FileAccess.Write, FileShare.None))
                using (var writer = new StreamWriter(fs, new UTF8Encoding(false)))
                {
                    writer.Write(json);
                    writer.Flush();
                    fs.Flush(flushToDisk: true);
                }

                for (var tentativa = 0; tentativa < 3; tentativa++)
                {
                    try
                    {
                        File.Move(tempPath, ArquivoPreferencias, overwrite: true);
                        break;
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException && tentativa < 2)
                    {
                        Thread.Sleep(20);
                    }
                }
            }
            catch
            {
                if (File.Exists(tempPath))
                {
                    try
                    {
                        File.Delete(tempPath);
                    }
                    catch (IOException)
                    {
                    }
                }
                throw;
            }
        }
    }
}
