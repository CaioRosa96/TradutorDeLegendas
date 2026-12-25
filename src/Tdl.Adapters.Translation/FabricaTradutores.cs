using Tdl.Adapters.Translation.Providers;
using Tdl.Domain.Ports;

namespace Tdl.Adapters.Translation;

/// <summary>
/// Fábrica de instanciação de motores de tradução plugáveis sobre ITradutor.
/// </summary>
public static class FabricaTradutores
{
    public static readonly string[] ProvedoresSuportados = ["google", "deepl", "gemini", "openai_compat"];

    public static IReadOnlyList<string> ListarProvedoresDisponiveis() => ProvedoresSuportados;

    public static ITradutor Criar(
        string provedor = "google",
        string modelo = "",
        int maxRetries = 3,
        HttpClient? httpClient = null,
        string? caminhoEnv = null,
        Action<string>? logger = null)
    {
        var chave = (string.IsNullOrWhiteSpace(provedor) ? "google" : provedor).Trim().ToLowerInvariant();
        return chave switch
        {
            "google" => new MotorTraducaoGoogle(maxRetries: maxRetries, httpClient: httpClient, logger: logger),
            "deepl" => new MotorTraducaoDeepL(maxRetries: maxRetries, httpClient: httpClient, caminhoEnv: caminhoEnv, logger: logger),
            "gemini" => new MotorTraducaoGemini(modelo: modelo, maxRetries: maxRetries, httpClient: httpClient, caminhoEnv: caminhoEnv, logger: logger),
            "openai_compat" => new MotorTraducaoOpenAiCompat(modelo: modelo, maxRetries: maxRetries, httpClient: httpClient, caminhoEnv: caminhoEnv, logger: logger),
            _ => throw new ArgumentException(
                $"Provedor de tradução desconhecido: '{provedor}'. Suportados: {string.Join(", ", ProvedoresSuportados)}",
                nameof(provedor)),
        };
    }
}
