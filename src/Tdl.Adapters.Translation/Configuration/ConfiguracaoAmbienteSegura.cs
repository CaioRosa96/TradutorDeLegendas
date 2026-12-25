using System.Text;
using System.Text.RegularExpressions;

namespace Tdl.Adapters.Translation.Configuration;

/// <summary>
/// Leitura segura de variáveis de ambiente/.env e sanitização de credenciais em mensagens de erro/log.
/// </summary>
public static partial class ConfiguracaoAmbienteSegura
{
    public static Dictionary<string, string> CarregarEnvLocal(string? caminhoEnv = null, string? diretorioBase = null)
    {
        var baseDir = diretorioBase ?? AppContext.BaseDirectory;
        var caminho = string.IsNullOrWhiteSpace(caminhoEnv) ? Path.Combine(baseDir, ".env") : caminhoEnv;
        var variaveis = new Dictionary<string, string>(StringComparer.Ordinal);

        if (!File.Exists(caminho))
            return variaveis;

        try
        {
            foreach (var rawLine in File.ReadLines(caminho, Encoding.UTF8))
            {
                var bruta = rawLine.Trim();
                if (bruta.Length == 0 || bruta.StartsWith('#'))
                    continue;

                var idx = bruta.IndexOf('=');
                if (idx <= 0)
                    continue;

                var chave = bruta[..idx].Trim();
                var valor = bruta[(idx + 1)..].Trim();
                if (valor.Length >= 2 && valor[0] == valor[^1] && (valor[0] == '"' || valor[0] == '\''))
                    valor = valor[1..^1];

                if (chave.Length > 0)
                    variaveis[chave] = valor;
            }
        }
        catch (IOException)
        {
            return [];
        }

        return variaveis;
    }

    public static string ObterVariavelAmbiente(
        string nome,
        string padrao = "",
        string? caminhoEnv = null,
        string? diretorioBase = null)
    {
        var valorSo = Environment.GetEnvironmentVariable(nome);
        if (!string.IsNullOrWhiteSpace(valorSo))
            return valorSo.Trim();

        var envLocal = CarregarEnvLocal(caminhoEnv, diretorioBase);
        if (envLocal.TryGetValue(nome, out var valorArquivo) && !string.IsNullOrWhiteSpace(valorArquivo))
            return valorArquivo.Trim();

        return padrao;
    }

    public static string SanitizarErroHttp(string? texto, IEnumerable<string>? segredos = null)
    {
        var resultado = texto ?? string.Empty;
        if (segredos is not null)
        {
            foreach (var segredo in segredos)
            {
                if (!string.IsNullOrEmpty(segredo) && segredo.Length >= 4)
                    resultado = resultado.Replace(segredo, "[REDACTED]", StringComparison.Ordinal);
            }
        }

        resultado = PadraoBearer().Replace(resultado, "$1[REDACTED]");
        resultado = PadraoDeepL().Replace(resultado, "$1[REDACTED]");
        resultado = PadraoGoogleKeyHeader().Replace(resultado, "$1[REDACTED]");
        resultado = PadraoQueryKey().Replace(resultado, "$1[REDACTED]");
        return resultado;
    }

    public static bool EhHostLocal(string? url)
    {
        if (!Uri.TryCreate((url ?? string.Empty).Trim(), UriKind.Absolute, out var uri))
            return false;

        var host = uri.Host.Trim('[', ']').ToLowerInvariant();
        return host is "localhost" or "127.0.0.1" or "::1";
    }

    public static (bool Disponivel, string VariavelOuEscopo) StatusCredenciaisProvedor(
        string? provedor,
        string? caminhoEnv = null,
        string? diretorioBase = null)
    {
        var prov = (provedor ?? "google").Trim().ToLowerInvariant();
        return prov switch
        {
            "google" => (true, "google"),
            "deepl" => (!string.IsNullOrEmpty(ObterVariavelAmbiente("TDL_DEEPL_API_KEY", "", caminhoEnv, diretorioBase)), "TDL_DEEPL_API_KEY"),
            "gemini" => (!string.IsNullOrEmpty(ObterVariavelAmbiente("TDL_GEMINI_API_KEY", "", caminhoEnv, diretorioBase)), "TDL_GEMINI_API_KEY"),
            "openai_compat" => AvaliarOpenAiCompat(caminhoEnv, diretorioBase),
            _ => (false, prov),
        };
    }

    private static (bool, string) AvaliarOpenAiCompat(string? caminhoEnv, string? diretorioBase)
    {
        var baseUrl = ObterVariavelAmbiente("TDL_LLM_BASE_URL", "http://localhost:11434/v1", caminhoEnv, diretorioBase);
        var modelo = ObterVariavelAmbiente("TDL_LLM_MODEL", "", caminhoEnv, diretorioBase);
        var chave = ObterVariavelAmbiente("TDL_LLM_API_KEY", "", caminhoEnv, diretorioBase);

        if (string.IsNullOrEmpty(modelo))
            return (false, "TDL_LLM_MODEL");
        if (!EhHostLocal(baseUrl) && string.IsNullOrEmpty(chave))
            return (false, "TDL_LLM_API_KEY");
        return (true, "TDL_LLM_BASE_URL");
    }

    [GeneratedRegex(@"(Bearer\s+)[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoBearer();

    [GeneratedRegex(@"(DeepL-Auth-Key\s+)[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoDeepL();

    [GeneratedRegex(@"(x-goog-api-key:\s*)[^\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoGoogleKeyHeader();

    [GeneratedRegex(@"([?&]key=)[^&\s""']+", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PadraoQueryKey();
}
