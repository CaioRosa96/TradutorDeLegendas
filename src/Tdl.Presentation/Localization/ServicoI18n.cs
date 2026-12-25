using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Tdl.Presentation.Localization;

/// <summary>
/// Motor leve de internacionalização (i18n) AOT-safe com carregamento em disco e fallback embutido.
/// Suporta placeholders posicionais e especificadores float do Python (ex.: {1:.1f}, {2:.0f}).
/// </summary>
public static partial class ServicoI18n
{
    private static readonly object LockEstado = new();
    private static readonly Dictionary<string, Dictionary<string, string>> CacheLocales = new(StringComparer.OrdinalIgnoreCase);
    private static string _idiomaAtivo = "pt-br";
    private static string _diretorioLocales = Path.Combine(AppContext.BaseDirectory, "locales");

    public static readonly FrozenDictionary<string, string> IdiomasSuportados =
        new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["pt-br"] = "Português (Brasil)",
            ["en"] = "English (US)",
            ["es"] = "Español",
            ["ja"] = "日本語",
            ["zh-cn"] = "中文 (简体)",
        }.ToFrozenDictionary(StringComparer.OrdinalIgnoreCase);

    public static readonly string[] OrdemIdiomas = ["pt-br", "en", "es", "ja", "zh-cn"];

    [GeneratedRegex(@"\{(\d+)(?::\.(\d+)f)?\}")]
    private static partial Regex PlaceholderRegex();

    public static void Inicializar(string idiomaSalvo = "pt-br", string? diretorioLocales = null)
    {
        lock (LockEstado)
        {
            if (!string.IsNullOrWhiteSpace(diretorioLocales))
                _diretorioLocales = Path.GetFullPath(diretorioLocales);
            else
                _diretorioLocales = Path.Combine(AppContext.BaseDirectory, "locales");

            _idiomaAtivo = IdiomasSuportados.ContainsKey(idiomaSalvo) ? idiomaSalvo.ToLowerInvariant() : "pt-br";
            CacheLocales.Clear();
            CarregarCatalogoSemLock("pt-br");
            if (_idiomaAtivo != "pt-br")
                CarregarCatalogoSemLock(_idiomaAtivo);
        }
    }

    public static string ObterIdioma()
    {
        lock (LockEstado)
            return _idiomaAtivo;
    }

    public static bool DefinirIdioma(string codigo, Action<string>? persistirPreferencia = null)
    {
        if (string.IsNullOrWhiteSpace(codigo))
            return false;

        var norm = codigo.Trim().ToLowerInvariant();
        if (!IdiomasSuportados.ContainsKey(norm))
            return false;

        lock (LockEstado)
        {
            _idiomaAtivo = norm;
            CarregarCatalogoSemLock(norm);
        }

        persistirPreferencia?.Invoke(norm);
        return true;
    }

    public static void LimparCache()
    {
        lock (LockEstado)
            CacheLocales.Clear();
    }

    public static string T(string chave, string padrao = "")
    {
        if (string.IsNullOrEmpty(chave))
            return padrao;

        lock (LockEstado)
        {
            var catalogoAtivo = CarregarCatalogoSemLock(_idiomaAtivo);
            if (catalogoAtivo.TryGetValue(chave, out var valor))
                return valor;

            var fallback = CarregarCatalogoSemLock("pt-br");
            if (fallback.TryGetValue(chave, out var valorFallback))
                return valorFallback;
        }

        return string.IsNullOrEmpty(padrao) ? chave : padrao;
    }

    public static string Formatar(string chave, params object?[] args) =>
        FormatarTemplate(T(chave), args);

    public static string FormatarTemplate(string template, params object?[] args)
    {
        if (string.IsNullOrEmpty(template) || args.Length == 0)
            return template;

        return PlaceholderRegex().Replace(template, match =>
        {
            if (!int.TryParse(match.Groups[1].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var idx))
                return match.Value;
            if (idx < 0 || idx >= args.Length)
                return match.Value;

            var val = args[idx];
            if (val is null)
                return string.Empty;

            if (match.Groups[2].Success && int.TryParse(match.Groups[2].Value, NumberStyles.Integer, CultureInfo.InvariantCulture, out var casas))
            {
                var formato = "F" + casas;
                if (val is IFormattable formattable)
                    return formattable.ToString(formato, CultureInfo.InvariantCulture);
                if (double.TryParse(Convert.ToString(val, CultureInfo.InvariantCulture), NumberStyles.Any, CultureInfo.InvariantCulture, out var num))
                    return num.ToString(formato, CultureInfo.InvariantCulture);
            }

            return Convert.ToString(val, CultureInfo.InvariantCulture) ?? string.Empty;
        });
    }

    public static IReadOnlyDictionary<string, string> CarregarCatalogoParaAuditoria(string codigo)
    {
        lock (LockEstado)
            return new Dictionary<string, string>(CarregarCatalogoSemLock(codigo.Trim().ToLowerInvariant()), StringComparer.Ordinal);
    }

    private static Dictionary<string, string> CarregarCatalogoSemLock(string codigo)
    {
        if (CacheLocales.TryGetValue(codigo, out var existente))
            return existente;

        var mapa = TentarLerDisco(Path.Combine(_diretorioLocales, $"{codigo}.json"))
            ?? TentarLerRecursoEmbutido($"Tdl.Presentation.Locales.{codigo}.json");

        if (mapa is not null)
        {
            CacheLocales[codigo] = mapa;
            return mapa;
        }

        return CacheLocales.TryGetValue("pt-br", out var fallback) ? fallback : [];
    }

    private static Dictionary<string, string>? TentarLerDisco(string caminho)
    {
        if (!File.Exists(caminho))
            return null;

        try
        {
            using var stream = File.OpenRead(caminho);
            return ParsearCatalogoJson(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Dictionary<string, string>? TentarLerRecursoEmbutido(string resourceName)
    {
        try
        {
            var asm = Assembly.GetExecutingAssembly();
            using var stream = asm.GetManifestResourceStream(resourceName);
            return stream is null ? null : ParsearCatalogoJson(stream);
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static Dictionary<string, string> ParsearCatalogoJson(Stream stream)
    {
        var resultado = new Dictionary<string, string>(StringComparer.Ordinal);
        using var doc = JsonDocument.Parse(stream);
        if (doc.RootElement.ValueKind != JsonValueKind.Object)
            return resultado;

        foreach (var prop in doc.RootElement.EnumerateObject())
        {
            if (prop.Value.ValueKind == JsonValueKind.String)
                resultado[prop.Name] = prop.Value.GetString() ?? string.Empty;
        }
        return resultado;
    }
}
