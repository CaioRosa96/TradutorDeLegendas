using System.Collections.Frozen;
using System.Net.Http.Json;
using System.Text.Json;
using Tdl.Adapters.Translation.Configuration;
using Tdl.Adapters.Translation.Resilience;
using Tdl.Adapters.Translation.Serialization;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Translation.Providers;

/// <summary>
/// Adaptador de tradução para a API REST v2 da DeepL (Free ou Pro).
/// </summary>
public sealed class MotorTraducaoDeepL : ITradutor
{
    private static readonly FrozenDictionary<string, string> MapaDestinoDeepL =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt"] = "PT-BR",
            ["pt-br"] = "PT-BR",
            ["en"] = "EN-US",
            ["zh-cn"] = "ZH-HANS",
            ["zh-tw"] = "ZH-HANT",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    private readonly string _apiKey;
    private readonly int _maxRetries;
    private readonly HttpClient _http;
    private readonly DisjuntorRede _disjuntor;
    private readonly Func<int, Task> _delay;
    private readonly Action<string>? _logger;

    public MotorTraducaoDeepL(
        string? apiKey = null,
        int maxRetries = 3,
        int failureThreshold = 5,
        TimeSpan? recoveryTimeout = null,
        HttpClient? httpClient = null,
        string? caminhoEnv = null,
        Func<int, Task>? delayFunc = null,
        Action<string>? logger = null)
    {
        _apiKey = apiKey is not null
            ? apiKey.Trim()
            : ConfiguracaoAmbienteSegura.ObterVariavelAmbiente("TDL_DEEPL_API_KEY", "", caminhoEnv);
        _maxRetries = Math.Max(1, maxRetries);
        _http = httpClient ?? MotorTraducaoGoogle.CriarHttpClientPadrao(TimeSpan.FromSeconds(20));
        _disjuntor = new DisjuntorRede(failureThreshold, recoveryTimeout, logger: logger);
        _delay = delayFunc ?? (t => Task.Delay(DisjuntorRede.CalcularAtrasoBackoff(t)));
        _logger = logger;
    }

    public string IdentificadorCache => "deepl";

    public static string ResolverEndpoint(string apiKey)
    {
        var dominio = apiKey.EndsWith(":fx", StringComparison.Ordinal) ? "api-free.deepl.com" : "api.deepl.com";
        return $"https://{dominio}/v2/translate";
    }

    public static string MapearDestino(string destLang)
    {
        var norm = Idiomas.NormalizarDestino(destLang) ?? Idiomas.ParaGoogle(destLang);
        if (string.IsNullOrEmpty(norm) || norm == "auto")
            throw new ArgumentException($"Idioma de destino inválido para DeepL: '{destLang}'", nameof(destLang));
        return MapaDestinoDeepL.TryGetValue(norm, out var mapeado) ? mapeado : norm.ToUpperInvariant();
    }

    public async Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
            throw new ExcecaoAutenticacaoProvedor("Variável TDL_DEEPL_API_KEY ausente para o provedor DeepL.");

        var targetLang = MapearDestino(destLang);
        var sourceNorm = string.IsNullOrEmpty(srcLang) ? "auto" : Idiomas.ParaGoogle(srcLang);
        var endpoint = ResolverEndpoint(_apiKey);
        var sourceDeepL = sourceNorm != "auto" ? sourceNorm.Split('-')[0].ToUpperInvariant() : null;
        var payload = new DeepLRequest([texto], targetLang, sourceDeepL);

        var sondaAdquirida = _disjuntor.Verificar();
        var concluido = false;
        try
        {
            for (var tentativa = 0; tentativa < _maxRetries; tentativa++)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, endpoint)
                    {
                        Content = JsonContent.Create(payload, TranslationJsonContext.Default.DeepLRequest),
                    };
                    req.Headers.TryAddWithoutValidation("Authorization", $"DeepL-Auth-Key {_apiKey}");

                    using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                    var status = (int)resp.StatusCode;
                    if (status is 401 or 403)
                    {
                        concluido = true;
                        throw new ExcecaoAutenticacaoProvedor($"Credencial DeepL rejeitada (HTTP {status}).");
                    }
                    if (status is 400 or 456)
                    {
                        concluido = true;
                        throw new InvalidOperationException($"Erro permanente na API DeepL (HTTP {status}).");
                    }
                    if (status == 429 || status >= 500)
                        throw new HttpRequestException($"HTTP {status} na API DeepL.");

                    resp.EnsureSuccessStatusCode();
                    var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var parsed = JsonSerializer.Deserialize(body, TranslationJsonContext.Default.DeepLResponse);
                    var result = parsed?.Translations?.FirstOrDefault()?.Text;
                    if (string.IsNullOrEmpty(result))
                        throw new InvalidOperationException("Resposta inválida retornada pela API DeepL.");

                    _disjuntor.RegistrarSucesso();
                    concluido = true;
                    return result;
                }
                catch (ExcecaoAutenticacaoProvedor)
                {
                    throw;
                }
                catch (Exception ex) when (ex is ArgumentException)
                {
                    throw;
                }
                catch (Exception ex)
                {
                    if (concluido || ex.Message.Contains("Erro permanente na API DeepL", StringComparison.Ordinal))
                    {
                        concluido = true;
                        throw;
                    }
                    var msg = ConfiguracaoAmbienteSegura.SanitizarErroHttp(ex.Message, [_apiKey]);
                    if (tentativa == _maxRetries - 1)
                    {
                        _disjuntor.RegistrarFalha();
                        concluido = true;
                        throw new InvalidOperationException($"Falha no DeepL após {_maxRetries} tentativas: {msg}", ex);
                    }
                    _logger?.Invoke($"DeepL falhou. Retentando... Erro: {msg}");
                    await _delay(tentativa).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (sondaAdquirida && !concluido)
                _disjuntor.LiberarSondaInterrompida();
        }

        throw new InvalidOperationException("Falha inesperada no fluxo de tradução do DeepL.");
    }
}
