using System.Text.Json;
using Tdl.Adapters.Translation.Configuration;
using Tdl.Adapters.Translation.Resilience;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Localization;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Translation.Providers;

/// <summary>
/// Motor padrão de tradução via Google Translate GTX sobre HttpClient moderno (thread-safe).
/// </summary>
public sealed class MotorTraducaoGoogle : ITradutor
{
    private const string UrlGoogleGtx = "https://translate.googleapis.com/translate_a/single";

    private readonly HttpClient _http;
    private readonly int _maxRetries;
    private readonly DisjuntorRede _disjuntor;
    private readonly Func<int, Task> _delay;
    private readonly Action<string>? _logger;

    public MotorTraducaoGoogle(
        int maxRetries = 3,
        int failureThreshold = 5,
        TimeSpan? recoveryTimeout = null,
        HttpClient? httpClient = null,
        Func<int, Task>? delayFunc = null,
        Action<string>? logger = null)
    {
        _maxRetries = Math.Max(1, maxRetries);
        _http = httpClient ?? CriarHttpClientPadrao(TimeSpan.FromSeconds(15));
        _disjuntor = new DisjuntorRede(failureThreshold, recoveryTimeout, logger: logger);
        _delay = delayFunc ?? (t => Task.Delay(DisjuntorRede.CalcularAtrasoBackoff(t)));
        _logger = logger;
    }

    public string IdentificadorCache => "google";

    public DisjuntorRede Disjuntor => _disjuntor;

    internal static HttpClient CriarHttpClientPadrao(TimeSpan timeout)
    {
        var handler = new SocketsHttpHandler
        {
            ConnectTimeout = TimeSpan.FromSeconds(5),
            PooledConnectionLifetime = TimeSpan.FromMinutes(5),
            AllowAutoRedirect = true,
        };
        return new HttpClient(handler) { Timeout = timeout };
    }

    public static string ExtrairTextoResposta(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array || doc.RootElement.GetArrayLength() == 0)
            throw new InvalidOperationException("Resposta inválida retornada pela API do Google.");

        var primeiro = doc.RootElement[0];
        if (primeiro.ValueKind != JsonValueKind.Array)
            throw new InvalidOperationException("Resposta inválida retornada pela API do Google.");

        var sb = new System.Text.StringBuilder();
        foreach (var parte in primeiro.EnumerateArray())
        {
            if (parte.ValueKind == JsonValueKind.Array && parte.GetArrayLength() > 0 && parte[0].ValueKind == JsonValueKind.String)
                sb.Append(parte[0].GetString());
        }

        var texto = sb.ToString();
        if (string.IsNullOrEmpty(texto))
            throw new InvalidOperationException("Resposta vazia retornada pela API do Google.");

        return texto;
    }

    public async Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default)
    {
        var destEfetivo = Idiomas.NormalizarDestino(destLang) ?? Idiomas.ParaGoogle(destLang);
        if (string.IsNullOrEmpty(destEfetivo) || destEfetivo == "auto")
            throw new ArgumentException($"Idioma de destino invalido para o Google Translate: '{destLang}'", nameof(destLang));

        var sondaAdquirida = _disjuntor.Verificar();
        var concluido = false;
        try
        {
            var url = $"{UrlGoogleGtx}?client=gtx&sl={Uri.EscapeDataString(srcLang)}&tl={Uri.EscapeDataString(destEfetivo)}&dt=t";

            for (var tentativa = 0; tentativa < _maxRetries; tentativa++)
            {
                try
                {
                    using var req = new HttpRequestMessage(HttpMethod.Post, url)
                    {
                        Content = new FormUrlEncodedContent([new KeyValuePair<string, string>("q", texto)]),
                    };
                    req.Headers.TryAddWithoutValidation("User-Agent", "Mozilla/5.0");

                    using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                    var status = (int)resp.StatusCode;
                    if (status is 401 or 403)
                    {
                        concluido = true;
                        throw new ExcecaoAutenticacaoProvedor($"Acesso negado pela API do Google (HTTP {status}).");
                    }
                    if (status == 400)
                    {
                        _disjuntor.RegistrarFalha();
                        concluido = true;
                        throw new InvalidOperationException("Requisição inválida rejeitada pela API do Google (HTTP 400).");
                    }
                    if (status == 429 || status >= 500)
                        throw new HttpRequestException($"HTTP {status} na API do Google.");

                    resp.EnsureSuccessStatusCode();
                    var body = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var traduzido = ExtrairTextoResposta(body);
                    _disjuntor.RegistrarSucesso();
                    concluido = true;
                    return traduzido;
                }
                catch (ExcecaoAutenticacaoProvedor)
                {
                    throw;
                }
                catch (Exception ex) when (ex is JsonException or FormatException)
                {
                    _disjuntor.RegistrarFalha();
                    concluido = true;
                    var msg = ConfiguracaoAmbienteSegura.SanitizarErroHttp(ex.Message);
                    _logger?.Invoke($"Erro permanente na API do Google: {msg}");
                    throw new InvalidOperationException($"Erro permanente na API do Google: {msg}", ex);
                }
                catch (Exception ex)
                {
                    if (concluido)
                        throw;
                    var msg = ConfiguracaoAmbienteSegura.SanitizarErroHttp(ex.Message);
                    if (tentativa == _maxRetries - 1)
                    {
                        _disjuntor.RegistrarFalha();
                        concluido = true;
                        throw new InvalidOperationException($"Falha no Google após {_maxRetries} tentativas: {msg}", ex);
                    }
                    _logger?.Invoke($"Google API falhou. Retentando em breve... Erro: {msg}");
                    await _delay(tentativa).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (sondaAdquirida && !concluido)
                _disjuntor.LiberarSondaInterrompida();
        }

        throw new InvalidOperationException("Falha inesperada no fluxo de tradução do Google.");
    }
}
