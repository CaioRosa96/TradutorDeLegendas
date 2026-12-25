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
/// Adaptador de tradução consumindo a API REST do Google Gemini (generativelanguage).
/// </summary>
public sealed class MotorTraducaoGemini : ITradutor
{
    public const string ModeloPadrao = "gemini-2.5-flash";

    private readonly string _apiKey;
    private readonly string _modelo;
    private readonly int _maxRetries;
    private readonly HttpClient _http;
    private readonly DisjuntorRede _disjuntor;
    private readonly Func<int, Task> _delay;
    private readonly Action<string>? _logger;

    public MotorTraducaoGemini(
        string? apiKey = null,
        string modelo = "",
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
            : ConfiguracaoAmbienteSegura.ObterVariavelAmbiente("TDL_GEMINI_API_KEY", "", caminhoEnv);
        var modeloCfg = !string.IsNullOrWhiteSpace(modelo)
            ? modelo
            : ConfiguracaoAmbienteSegura.ObterVariavelAmbiente("TDL_GEMINI_MODEL", ModeloPadrao, caminhoEnv);
        _modelo = string.IsNullOrWhiteSpace(modeloCfg) ? ModeloPadrao : modeloCfg.Trim();
        _maxRetries = Math.Max(1, maxRetries);
        _http = httpClient ?? MotorTraducaoGoogle.CriarHttpClientPadrao(TimeSpan.FromSeconds(30));
        _disjuntor = new DisjuntorRede(failureThreshold, recoveryTimeout, logger: logger);
        _delay = delayFunc ?? (t => Task.Delay(DisjuntorRede.CalcularAtrasoBackoff(t)));
        _logger = logger;
    }

    public string IdentificadorCache => $"gemini:{_modelo}";

    internal static string ConstruirInstrucao(string srcLang, string destLang)
    {
        var origem = !string.IsNullOrEmpty(srcLang) && srcLang != "auto" ? srcLang : "detected source language";
        return $"Translate subtitle lines from {origem} to '{destLang}'. "
            + "Preserve the EXACT same number of lines separated by '\\n'. "
            + "Keep tokens like TKGLOSS0T, HTML/ASS tags, and '\\N' or '\\n' escape markers intact. "
            + "Output ONLY the translated lines with no markdown, numbering, or commentary.";
    }

    public async Task<string> TraduzirAsync(string texto, string srcLang, string destLang, CancellationToken ct = default)
    {
        if (string.IsNullOrEmpty(_apiKey))
            throw new ExcecaoAutenticacaoProvedor("Variável TDL_GEMINI_API_KEY ausente para o provedor Gemini.");

        var destNorm = Idiomas.NormalizarDestino(destLang) ?? Idiomas.ParaGoogle(destLang);
        if (string.IsNullOrEmpty(destNorm) || destNorm == "auto")
            throw new ArgumentException($"Idioma de destino inválido para Gemini: '{destLang}'", nameof(destLang));

        var endpoint = $"https://generativelanguage.googleapis.com/v1beta/models/{Uri.EscapeDataString(_modelo)}:generateContent";
        var body = new GeminiRequest(
            new GeminiContent([new GeminiPart(ConstruirInstrucao(srcLang, destNorm))]),
            [new GeminiContent([new GeminiPart(texto)], "user")],
            new GeminiGenerationConfig(0.1));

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
                        Content = JsonContent.Create(body, TranslationJsonContext.Default.GeminiRequest),
                    };
                    req.Headers.TryAddWithoutValidation("x-goog-api-key", _apiKey);

                    using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
                    var status = (int)resp.StatusCode;
                    if (status is 401 or 403)
                    {
                        concluido = true;
                        throw new ExcecaoAutenticacaoProvedor($"Credencial Gemini rejeitada (HTTP {status}).");
                    }
                    if (status == 400)
                    {
                        concluido = true;
                        throw new InvalidOperationException("Requisição inválida rejeitada pela API Gemini (HTTP 400).");
                    }
                    if (status == 429 || status >= 500)
                        throw new HttpRequestException($"HTTP {status} na API Gemini.");

                    resp.EnsureSuccessStatusCode();
                    var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
                    var parsed = JsonSerializer.Deserialize(json, TranslationJsonContext.Default.GeminiResponse);
                    var parts = parsed?.Candidates?.FirstOrDefault()?.Content?.Parts;
                    if (parts is null || parts.Count == 0)
                        throw new InvalidOperationException("Resposta vazia retornada pela API Gemini.");

                    var result = string.Concat(parts.Select(static p => p.Text ?? string.Empty)).TrimEnd('\n');
                    if (string.IsNullOrEmpty(result))
                        throw new InvalidOperationException("Conteúdo de texto ausente na resposta da API Gemini.");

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
                    if (concluido)
                        throw;
                    var msg = ConfiguracaoAmbienteSegura.SanitizarErroHttp(ex.Message, [_apiKey]);
                    if (tentativa == _maxRetries - 1)
                    {
                        _disjuntor.RegistrarFalha();
                        concluido = true;
                        throw new InvalidOperationException($"Falha no Gemini após {_maxRetries} tentativas: {msg}", ex);
                    }
                    _logger?.Invoke($"Gemini falhou. Retentando... Erro: {msg}");
                    await _delay(tentativa).ConfigureAwait(false);
                }
            }
        }
        finally
        {
            if (sondaAdquirida && !concluido)
                _disjuntor.LiberarSondaInterrompida();
        }

        throw new InvalidOperationException("Falha inesperada no fluxo de tradução do Gemini.");
    }
}
