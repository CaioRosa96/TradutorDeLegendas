using System.Text.Json;
using System.Text.RegularExpressions;
using Tdl.Domain.Exceptions;
using Tdl.Domain.Versioning;

namespace Tdl.Presentation.Updates;

/// <summary>
/// Value Object imutável com o diagnóstico de versão e metadados SHA-256 da release.
/// </summary>
public sealed record ResultadoAtualizacao(
    bool Sucesso,
    bool AtualizacaoDisponivel,
    string VersaoAtual,
    string VersaoRemota,
    string UrlDownload,
    string Erro = "",
    string NomeAsset = "",
    string UrlAsset = "",
    string Sha256Esperado = "",
    bool PodeAutoAtualizar = false);

/// <summary>
/// Consulta a última release no GitHub Releases (AOT-safe via JsonDocument), resolve SHA-256 e aplica atualização.
/// </summary>
public sealed partial class VerificadorAtualizacao
{
    public const string UrlRepositorio = "https://github.com/CaioRosa96/TradutorDeLegendas";
    public const string UrlPerfilAutor = "https://github.com/CaioRosa96";
    public const string UrlApiUltimaRelease = "https://api.github.com/repos/CaioRosa96/TradutorDeLegendas/releases/latest";
    private static readonly TimeSpan TimeoutPadrao = TimeSpan.FromSeconds(8);

    private readonly HttpClient? _httpCustom;

    public VerificadorAtualizacao(HttpClient? httpClient = null) => _httpCustom = httpClient;

    [GeneratedRegex(@"\d+")]
    private static partial Regex NumerosRegex();

    public static (int Major, int Minor, int Patch) NormalizarVersao(string? tag)
    {
        var limpa = (tag ?? string.Empty).Trim().TrimStart('v', 'V').Split('-')[0];
        var matches = NumerosRegex().Matches(limpa);
        if (matches.Count == 0)
            return (0, 0, 0);

        var major = int.TryParse(matches[0].Value, out var m) ? m : 0;
        var minor = matches.Count > 1 && int.TryParse(matches[1].Value, out var n) ? n : 0;
        var patch = matches.Count > 2 && int.TryParse(matches[2].Value, out var p) ? p : 0;
        return (major, minor, patch);
    }

    public static bool ExecutandoInstalado(string? diretorioApp = null)
    {
        var baseDir = string.IsNullOrWhiteSpace(diretorioApp) ? AppContext.BaseDirectory : diretorioApp;
        return File.Exists(Path.Combine(baseDir, "TradutorLegendas.exe"));
    }

    public async Task<ResultadoAtualizacao> VerificarAsync(
        string? versaoAtual = null,
        string? diretorioApp = null,
        CancellationToken ct = default)
    {
        var versaoBase = (string.IsNullOrWhiteSpace(versaoAtual) ? InfoVersao.Numero : versaoAtual).Trim().TrimStart('v', 'V');
        var ownsHttp = _httpCustom is null;
        var http = _httpCustom ?? new HttpClient { Timeout = TimeoutPadrao };

        try
        {
            using var req = new HttpRequestMessage(HttpMethod.Get, UrlApiUltimaRelease);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            req.Headers.UserAgent.ParseAdd($"TradutorDeLegendas/{versaoBase}");

            using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
            if (!resp.IsSuccessStatusCode)
            {
                return new ResultadoAtualizacao(
                    Sucesso: false, AtualizacaoDisponivel: false,
                    VersaoAtual: $"v{versaoBase}", VersaoRemota: string.Empty,
                    UrlDownload: $"{UrlRepositorio}/releases",
                    Erro: $"HTTP {(int)resp.StatusCode}");
            }

            var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            var tagRemota = root.TryGetProperty("tag_name", out var tagEl) ? (tagEl.GetString() ?? string.Empty).Trim() : string.Empty;
            var urlHtml = root.TryGetProperty("html_url", out var htmlEl)
                ? (htmlEl.GetString() ?? $"{UrlRepositorio}/releases").Trim()
                : $"{UrlRepositorio}/releases";

            if (tagRemota.Length == 0)
            {
                return new ResultadoAtualizacao(
                    Sucesso: false, AtualizacaoDisponivel: false,
                    VersaoAtual: $"v{versaoBase}", VersaoRemota: string.Empty,
                    UrlDownload: urlHtml, Erro: "Tag ausente na resposta");
            }

            var disponivel = CompareVersoes(NormalizarVersao(tagRemota), NormalizarVersao(versaoBase)) > 0;
            var tagFmt = tagRemota.StartsWith('v') || tagRemota.StartsWith('V') ? tagRemota : $"v{tagRemota}";

            var (nomeAsset, urlAsset) = disponivel ? SelecionarAssetZip(root) : (string.Empty, string.Empty);
            var sha256 = (disponivel && nomeAsset.Length > 0)
                ? await ResolverSha256AssetAsync(http, root, nomeAsset, versaoBase, ct).ConfigureAwait(false)
                : string.Empty;

            var pastaAlvo = string.IsNullOrWhiteSpace(diretorioApp) ? AppContext.BaseDirectory : diretorioApp;
            var podeAuto = disponivel
                && urlAsset.Length > 0
                && sha256.Length == 64
                && ExecutandoInstalado(pastaAlvo)
                && AplicadorAtualizacaoDiretorio.VerificarPermissaoEscrita(pastaAlvo);

            return new ResultadoAtualizacao(
                Sucesso: true,
                AtualizacaoDisponivel: disponivel,
                VersaoAtual: $"v{versaoBase}",
                VersaoRemota: tagFmt,
                UrlDownload: urlHtml,
                NomeAsset: nomeAsset,
                UrlAsset: urlAsset,
                Sha256Esperado: sha256,
                PodeAutoAtualizar: podeAuto);
        }
        catch (Exception ex)
        {
            return new ResultadoAtualizacao(
                Sucesso: false, AtualizacaoDisponivel: false,
                VersaoAtual: $"v{versaoBase}", VersaoRemota: string.Empty,
                UrlDownload: $"{UrlRepositorio}/releases", Erro: ex.Message);
        }
        finally
        {
            if (ownsHttp)
                http.Dispose();
        }
    }

    public static async Task<PlanoAtualizacaoDiretorio> AplicarAtualizacaoAsync(
        ResultadoAtualizacao resultado,
        string diretorioApp,
        AplicadorAtualizacaoDiretorio? aplicador = null,
        bool usarScriptExterno = false,
        Action<double>? aoProgredir = null,
        Func<bool>? cancelado = null,
        CancellationToken ct = default)
    {
        if (!resultado.AtualizacaoDisponivel || string.IsNullOrWhiteSpace(resultado.UrlAsset))
            throw new ErroAtualizacaoException("Nenhuma atualizacao valida disponivel.");

        var inst = aplicador ?? new AplicadorAtualizacaoDiretorio();
        var plano = await inst.PrepararAtualizacaoAsync(
            resultado.UrlAsset,
            resultado.Sha256Esperado,
            resultado.VersaoRemota,
            diretorioApp,
            aoProgredir: aoProgredir,
            cancelado: cancelado,
            ct: ct).ConfigureAwait(false);

        if (usarScriptExterno)
        {
            var script = AplicadorAtualizacaoDiretorio.GerarScriptSubstituicao(plano, Environment.ProcessId);
            AplicadorAtualizacaoDiretorio.DispararScriptSubstituicao(script);
        }
        else
        {
            AplicadorAtualizacaoDiretorio.AplicarEmDiretorio(plano);
        }

        return plano;
    }

    /// <summary>
    /// Executa a atualização automática in-place quando suportada, fazendo fallback para o navegador somente
    /// quando não há suporte local ou em caso de falha registrada.
    /// </summary>
    public static async Task<bool> ExecutarOuAbrirNavegadorAsync(
        ResultadoAtualizacao resultado,
        string diretorioApp,
        Action<string> abrirNavegador,
        Action aoProntoParaReiniciar,
        AplicadorAtualizacaoDiretorio? aplicador = null,
        bool usarScriptExterno = true,
        Action<double>? aoProgredir = null,
        Action<Exception>? aoFalhar = null,
        CancellationToken ct = default)
    {
        if (!resultado.PodeAutoAtualizar)
        {
            abrirNavegador(resultado.UrlDownload);
            return false;
        }

        try
        {
            await AplicarAtualizacaoAsync(
                resultado,
                diretorioApp,
                aplicador: aplicador,
                usarScriptExterno: usarScriptExterno,
                aoProgredir: aoProgredir,
                ct: ct).ConfigureAwait(false);
            aoProntoParaReiniciar();
            return true;
        }
        catch (Exception ex)
        {
            aoFalhar?.Invoke(ex);
            abrirNavegador(resultado.UrlDownload);
            return false;
        }
    }

    private static int CompareVersoes((int Major, int Minor, int Patch) a, (int Major, int Minor, int Patch) b)
    {
        var c = a.Major.CompareTo(b.Major);
        if (c != 0)
            return c;
        c = a.Minor.CompareTo(b.Minor);
        return c != 0 ? c : a.Patch.CompareTo(b.Patch);
    }

    private static (string Nome, string Url) SelecionarAssetZip(JsonElement root)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return (string.Empty, string.Empty);

        var candidatos = new List<(string Nome, string Url)>();
        foreach (var asset in assets.EnumerateArray())
        {
            var nome = asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty).Trim() : string.Empty;
            var url = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty).Trim() : string.Empty;
            if (nome.Length > 0 && url.Length > 0)
                candidatos.Add((nome, url));
        }

        foreach (var (nome, url) in candidatos)
        {
            var lower = nome.ToLowerInvariant();
            if (lower.StartsWith("tradutorlegendas-v", StringComparison.Ordinal) && lower.EndsWith("-win64.zip", StringComparison.Ordinal))
                return (nome, url);
        }

        foreach (var (nome, url) in candidatos)
        {
            var lower = nome.ToLowerInvariant();
            if (lower.StartsWith("tradutorlegendas", StringComparison.Ordinal)
                && !lower.Contains("classico", StringComparison.Ordinal)
                && lower.EndsWith(".zip", StringComparison.Ordinal))
                return (nome, url);
        }

        return (string.Empty, string.Empty);
    }

    private static async Task<string> ResolverSha256AssetAsync(
        HttpClient http,
        JsonElement root,
        string nomeAsset,
        string versaoBase,
        CancellationToken ct)
    {
        if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
            return string.Empty;

        var alvoLower = Path.GetFileName(nomeAsset).ToLowerInvariant();
        foreach (var asset in assets.EnumerateArray())
        {
            var nome = (asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty).Trim() : string.Empty).ToLowerInvariant();
            var urlSums = asset.TryGetProperty("browser_download_url", out var uEl) ? (uEl.GetString() ?? string.Empty).Trim() : string.Empty;
            if (nome is not ("sha256sums.txt" or "sha256sums") || urlSums.Length == 0)
                continue;

            try
            {
                AplicadorAtualizacaoDiretorio.ValidarUrlGithubHttps(urlSums);
                using var req = new HttpRequestMessage(HttpMethod.Get, urlSums);
                req.Headers.UserAgent.ParseAdd($"TradutorDeLegendas/{versaoBase}");
                using var resp = await http.SendAsync(req, ct).ConfigureAwait(false);
                if (resp.IsSuccessStatusCode)
                {
                    var mapa = AplicadorAtualizacaoDiretorio.ParsearSha256Sums(await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false));
                    if (mapa.TryGetValue(alvoLower, out var hash))
                        return hash;
                }
            }
            catch (Exception)
            {
                break;
            }
        }

        foreach (var asset in assets.EnumerateArray())
        {
            var nome = (asset.TryGetProperty("name", out var nEl) ? (nEl.GetString() ?? string.Empty).Trim() : string.Empty).ToLowerInvariant();
            if (nome != alvoLower)
                continue;

            var digest = (asset.TryGetProperty("digest", out var dEl) ? (dEl.GetString() ?? string.Empty).Trim() : string.Empty)
                .ToLowerInvariant();
            if (digest.StartsWith("sha256:", StringComparison.Ordinal))
                digest = digest[7..];
            if (digest.Length == 64 && digest.All(Uri.IsHexDigit))
                return digest;
        }

        return string.Empty;
    }
}
