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
/// Adaptador de tradução para endpoints compatíveis com OpenAI (Ollama, LM Studio, OpenAI).
/// </summary>
public sealed class MotorTraducaoOpenAiCompat : ITradutor
{
    public const string UrlPadrao = "http://localhost:11434/v1";

    private readonly string _baseUrl;
    private readonly string _modelo;
    private readonly string _apiKey;
    private readonly int _maxRetries;
    private readonly HttpClient _http;
    private readonly DisjuntorRede _disjuntor;
    private readonly Func<int, Task> _delay;
    private readonly Action<string>? _logger;

    public MotorTraducaoOpenAiCompat(
        string baseUrl = "",
        string modelo = "",
        string? apiKey = null,
        int maxRetries = 3,
        int failureThreshold = 5,
        TimeSpan? recoveryTimeout = null,
        HttpClient? httpClient = null,
        string? caminhoEnv = null,
        Func<int, Task>? delayFunc = null,
        Action<string>? logger = null)
    {
        var urlCfg = !string.IsNullOrWhiteSpace(baseUrl)
            ? baseUrl
            : ConfiguracaoAmbienteSegura.ObterVariavelAmbiente("TDL_LLM_BASE_URL", UrlPadrao, caminhoEnv);
        _baseUrl = string.IsNullOrWhiteSpace(urlCfg) ? UrlPadrao : urlCfg.Trim().TrimEnd('/');
        _modelo = (!string.IsNullOrWhiteSpace(modelo)
            ? modelo
            : ConfiguracaoAmbienteSegura.ObterVariavelAmbiente("TDL_LLM_MODEL", "", caminhoEnv)).Trim();
        _apiKey = apiKey is not null
            ? apiKey.Trim()
            : ConfiguracaoAmbienteSegura.ObterVariavelAmbiente("TDL_LLM_API_KEY", "", caminhoEnv);
        _maxRetries = Math.Max(1, maxRetries);
        _http = httpClient ?? MotorTraducaoGoogle.CriarHttpClientPadrao(TimeSpan.FromSeconds(45));
        _disjuntor = new DisjuntorRede(failureThreshold, recoveryTimeout, logger: logger);
        _delay = delayFunc ?? (t => Task.Delay(DisjuntorRede.CalcularAtrasoBackoff(t)));
        _logger = logger;
    }

    public string IdentificadorCache => $"openai_compat:{_modelo}";

    public async Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_modelo))
            throw new ArgumentException("Modelo LLM não configurado (defina TDL_LLM_MODEL ou --model).");
        if (!ConfiguracaoAmbienteSegura.EhHostLocal(_baseUrl) && string.IsNullOrEmpty(_apiKey))
            throw new ExcecaoAutenticacaoProvedor("Variável TDL_LLM_API_KEY obrigatória para endpoints remotos compatíveis com OpenAI.");

        var destNorm = Idiomas.NormalizarDestino(destLang) ?? Idiomas.ParaGoogle(destLang);
        if (string.IsNullOrEmpty(destNorm) || destNorm == "auto")
            throw new ArgumentException($"Idioma de destino inválido para OpenAI-compat: '{destLang}'", nameof(destLang));

        var endpoint = $"{_baseUrl}/chat/completions";
        var body = new OpenAiRequest(
            _modelo,
            0.1,
            [
                new OpenAiMessage("system", MotorTraducaoGemini.ConstruirInstrucao(srcLang, destNorm)),
                new OpenAiMessage("user", texto),
            ]);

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
                        Content = JsonContent.Create(body, TranslationJsonContext.Default.OpenAiRequest),
                    };
                    if (!string.IsNullOrEmpty(_apiKey))
                        req.Headers.TryAddWithoutValidation("Authorization", $"Bearer {_apiKey}");

                    using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                    var status = (int)resp.StatusCode;
                    if (status is 401 or 403)
                    {
                        concluido = true;
                        throw new ExcecaoAutenticacaoProvedor($"Credencial rejeitada pelo endpoint LLM (HTTP {status}).");
                    }
                    if (status == 400)
                    {
                        concluido = true;
                        throw new InvalidOperationException("Requisição inválida rejeitada pelo endpoint LLM (HTTP 400).");
                    }
                    if (status == 429 || status >= 500)
                        throw new HttpRequestException($"HTTP {status} no endpoint LLM.");

                    resp.EnsureSuccessStatusCode();
                    var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var parsed = JsonSerializer.Deserialize(json, TranslationJsonContext.Default.OpenAiResponse);
                    var content = parsed?.Choices?.FirstOrDefault()?.Message?.Content;
                    if (string.IsNullOrEmpty(content))
                        throw new InvalidOperationException("Resposta vazia retornada pelo endpoint LLM.");

                    _disjuntor.RegistrarSucesso();
                    concluido = true;
                    return content.TrimEnd('\n');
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
                    if (concluido || ex.Message.Contains("HTTP 400", StringComparison.Ordinal))
                    {
                        concluido = true;
                        throw;
                    }
                    var msg = ConfiguracaoAmbienteSegura.SanitizarErroHttp(ex.Message, [_apiKey]);
                    if (tentativa == _maxRetries - 1)
                    {
                        _disjuntor.RegistrarFalha();
                        concluido = true;
                        throw new InvalidOperationException($"Falha no endpoint LLM após {_maxRetries} tentativas: {msg}", ex);
                    }
                    _logger?.Invoke($"Endpoint LLM falhou. Retentando... Erro: {msg}");
                    await _delay(tentativa).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (sondaAdquirida && !concluido)
                _disjuntor.LiberarSondaInterrompida();
        }

        throw new InvalidOperationException("Falha inesperada no fluxo de tradução OpenAI-compat.");
    }
}
