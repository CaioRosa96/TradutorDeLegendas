using System.IO.Compression;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Tdl.Domain.Exceptions;

namespace Tdl.Adapters.Media.Whisper;

public sealed record GitHubReleaseAssetDto(
    [property: JsonPropertyName("name")] string? Name,
    [property: JsonPropertyName("browser_download_url")] string? BrowserDownloadUrl,
    [property: JsonPropertyName("digest")] string? Digest);

public sealed record GitHubReleaseDto(
    [property: JsonPropertyName("assets")] List<GitHubReleaseAssetDto>? Assets);

[JsonSerializable(typeof(List<GitHubReleaseDto>))]
public sealed partial class RuntimeGpuJsonContext : JsonSerializerContext;

/// <summary>
/// Gerencia download verificado por SHA-256, proteção ZipSlip e resolução de runtimes GPU (Vulkan/CUDA).
/// </summary>
public sealed partial class RepositorioRuntimeGpu
{
    public const string RepoOficial = "CaioRosa96/TradutorDeLegendas";
    public const string UrlApiReleases = $"https://api.github.com/repos/{RepoOficial}/releases";
    public const string NomeAssetVulkan = "whisper-vulkan-win-x64.zip";

    private static readonly string[] PrefixosPermitidos =
    [
        $"https://github.com/{RepoOficial}/releases/download/",
        "https://objects.githubusercontent.com/",
    ];

    private readonly string _pastaBin;
    private readonly HttpClient _http;

    public RepositorioRuntimeGpu(string? diretorioExecucao = null, HttpClient? httpClient = null)
    {
        _pastaBin = Path.Combine(diretorioExecucao ?? AppContext.BaseDirectory, "bin");
        _http = httpClient ?? new HttpClient { Timeout = TimeSpan.FromSeconds(60) };
    }

    public string ObterPastaRuntime(string backend) => Path.Combine(_pastaBin, $"gpu-{backend}");

    public static string? ValidarPastaRuntime(string pasta, string backend)
    {
        if (!Directory.Exists(pasta))
            return null;

        var exe = Path.Combine(pasta, "whisper-cli.exe");
        if (!File.Exists(exe))
            return null;

        var arquivos = Directory.EnumerateFiles(pasta)
            .Select(static f => Path.GetFileName(f).ToLowerInvariant())
            .ToHashSet(StringComparer.Ordinal);

        if (backend == "vulkan")
            return arquivos.Contains("ggml-vulkan.dll") ? Path.GetFullPath(exe) : null;

        if (backend == "cuda")
        {
            var temCuda = arquivos.Any(static n =>
                n == "ggml-cuda.dll" || (n.StartsWith("cublas64_", StringComparison.Ordinal) && n.EndsWith(".dll", StringComparison.Ordinal)));
            return temCuda ? Path.GetFullPath(exe) : null;
        }

        return null;
    }

    public (string Executavel, string Backend)? ResolverExecutavelGpu(string backendPreferido = "auto")
    {
        var ordem = string.IsNullOrEmpty(backendPreferido) || backendPreferido == "auto"
            ? new[] { "vulkan", "cuda" }
            : [backendPreferido];

        foreach (var backend in ordem)
        {
            if (backend is not ("vulkan" or "cuda"))
                continue;
            var exe = ValidarPastaRuntime(ObterPastaRuntime(backend), backend);
            if (exe is not null)
                return (exe, backend);
        }

        return null;
    }

    public bool EstaRuntimeInstalado(string backend = "auto") => ResolverExecutavelGpu(backend) is not null;

    public static string? ExtrairSha256Valido(string? valor)
    {
        var limpo = (valor ?? string.Empty).Trim().ToLowerInvariant();
        if (limpo.StartsWith("sha256:", StringComparison.Ordinal))
            limpo = limpo[7..].Trim();
        return PadraoSha256().IsMatch(limpo) ? limpo : null;
    }

    public static void ExtrairZipSeguro(string caminhoZip, string pastaDestino)
    {
        var destinoAbs = Path.GetFullPath(pastaDestino);
        var stageAbs = Path.GetFullPath($"{destinoAbs}_tmp");
        if (Directory.Exists(stageAbs))
            Directory.Delete(stageAbs, recursive: true);
        Directory.CreateDirectory(stageAbs);

        try
        {
            using (var archive = ZipFile.OpenRead(caminhoZip))
            {
                var stagePrefix = stageAbs.TrimEnd(Path.DirectorySeparatorChar) + Path.DirectorySeparatorChar;
                foreach (var entry in archive.Entries)
                {
                    var alvoAbs = Path.GetFullPath(Path.Combine(stageAbs, entry.FullName));
                    if (!alvoAbs.StartsWith(stagePrefix, StringComparison.OrdinalIgnoreCase) && !string.Equals(alvoAbs, stageAbs, StringComparison.OrdinalIgnoreCase))
                        throw new InvalidOperationException($"Entrada ZIP maliciosa detectada (Zip Slip): {entry.FullName}");

                    if (string.IsNullOrEmpty(entry.Name))
                    {
                        Directory.CreateDirectory(alvoAbs);
                        continue;
                    }

                    var dirPai = Path.GetDirectoryName(alvoAbs);
                    if (!string.IsNullOrEmpty(dirPai))
                        Directory.CreateDirectory(dirPai);

                    entry.ExtractToFile(alvoAbs, overwrite: true);
                }
            }

            var itens = Directory.GetFileSystemEntries(stageAbs);
            if (itens.Length == 1 && Directory.Exists(itens[0]) && File.Exists(Path.Combine(itens[0], "whisper-cli.exe")))
            {
                foreach (var item in Directory.GetFileSystemEntries(itens[0]))
                    Directory.Move(item, Path.Combine(stageAbs, Path.GetFileName(item)));
                Directory.Delete(itens[0]);
            }

            if (ValidarPastaRuntime(stageAbs, "vulkan") is null)
                throw new InvalidOperationException("Pacote GPU inválido: whisper-cli.exe ou ggml-vulkan.dll ausente após extração.");

            if (Directory.Exists(destinoAbs))
                Directory.Delete(destinoAbs, recursive: true);
            var paiDestino = Path.GetDirectoryName(destinoAbs);
            if (!string.IsNullOrEmpty(paiDestino))
                Directory.CreateDirectory(paiDestino);
            Directory.Move(stageAbs, destinoAbs);
        }
        catch
        {
            if (Directory.Exists(stageAbs))
            {
                try { Directory.Delete(stageAbs, recursive: true); } catch (IOException) { }
            }
            throw;
        }
    }

    public async Task<string> BaixarRuntimeGpuAsync(
        string backend = "vulkan",
        Action<long, long>? progressoCb = null,
        CancellationToken ct = default,
        string? urlOverride = null,
        string? sha256Esperado = null)
    {
        if (backend != "vulkan")
            throw new ArgumentException("Download automático suportado apenas para o backend 'vulkan'. Para CUDA, instale manualmente em bin/gpu-cuda/.");

        Directory.CreateDirectory(_pastaBin);
        var caminhoPart = Path.Combine(_pastaBin, $"{NomeAssetVulkan}.part");
        var pastaDestino = ObterPastaRuntime("vulkan");

        string urlDl;
        string shaAlvo;
        if (!string.IsNullOrWhiteSpace(urlOverride))
        {
            urlDl = urlOverride;
            shaAlvo = ExtrairSha256Valido(sha256Esperado)
                ?? throw new ArgumentException("Checksum SHA-256 esperado inválido ou ausente.");
        }
        else
        {
            (urlDl, shaAlvo) = await ObterMetadadosReleaseVulkanAsync(ct).ConfigureAwait(false);
        }

        try
        {
            using var resp = await _http.GetAsync(urlDl, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
            resp.EnsureSuccessStatusCode();

            var total = resp.Content.Headers.ContentLength ?? 0L;
            long baixados = 0;
            var buffer = new byte[256 * 1024];

            using var sha = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            await using (var origem = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
            await using (var destino = new FileStream(caminhoPart, FileMode.Create, FileAccess.Write, FileShare.None))
            {
                int lidos;
                while ((lidos = await origem.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
                {
                    await destino.WriteAsync(buffer.AsMemory(0, lidos), ct).ConfigureAwait(false);
                    sha.AppendData(buffer, 0, lidos);
                    baixados += lidos;
                    if (total > 0)
                        progressoCb?.Invoke(baixados, total);
                }
                await destino.FlushAsync(ct).ConfigureAwait(false);
            }

            var digestObtido = Convert.ToHexStringLower(sha.GetHashAndReset());
            var digestEsperadoBytes = Convert.FromHexString(shaAlvo);
            var digestObtidoBytes = Convert.FromHexString(digestObtido);
            if (!CryptographicOperations.FixedTimeEquals(digestObtidoBytes, digestEsperadoBytes))
                throw new InvalidOperationException($"Checksum SHA-256 divergente para {NomeAssetVulkan}: esperado {shaAlvo}, obtido {digestObtido}.");

            ExtrairZipSeguro(caminhoPart, pastaDestino);
            return Path.GetFullPath(Path.Combine(pastaDestino, "whisper-cli.exe"));
        }
        finally
        {
            if (File.Exists(caminhoPart))
            {
                try { File.Delete(caminhoPart); } catch (IOException) { }
            }
        }
    }

    private async Task<(string Url, string Sha256)> ObterMetadadosReleaseVulkanAsync(CancellationToken ct)
    {
        var urlEnv = (Environment.GetEnvironmentVariable("TDL_WHISPER_VULKAN_URL") ?? string.Empty).Trim();
        var shaEnv = ExtrairSha256Valido(Environment.GetEnvironmentVariable("TDL_WHISPER_VULKAN_SHA256"));
        if (!string.IsNullOrEmpty(urlEnv))
        {
            if (shaEnv is null)
                throw new ArgumentException("TDL_WHISPER_VULKAN_SHA256 inválido ou ausente para TDL_WHISPER_VULKAN_URL.");
            return (urlEnv, shaEnv);
        }

        using var req = new HttpRequestMessage(HttpMethod.Get, $"{UrlApiReleases}?per_page=10");
        req.Headers.TryAddWithoutValidation("Accept", "application/vnd.github+json");
        req.Headers.TryAddWithoutValidation("User-Agent", "TradutorDeLegendas");

        using var resp = await _http.SendAsync(req, ct).ConfigureAwait(false);
        resp.EnsureSuccessStatusCode();
        var json = await resp.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        var releases = JsonSerializer.Deserialize(json, RuntimeGpuJsonContext.Default.ListGitHubReleaseDto)
            ?? throw new InvalidOperationException("Resposta inesperada da API de releases do GitHub.");

        foreach (var rel in releases)
        {
            var assets = rel.Assets ?? [];
            var assetVk = assets.FirstOrDefault(a => a.Name == NomeAssetVulkan);
            if (assetVk is null)
                continue;

            var urlDl = (assetVk.BrowserDownloadUrl ?? string.Empty).Trim();
            if (!PrefixosPermitidos.Any(p => urlDl.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
                throw new InvalidOperationException($"URL de runtime fora da origem oficial permitida: {urlDl}");

            var sha = ExtrairSha256Valido(assetVk.Digest) ?? await LerSha256SumsReleaseAsync(assets, NomeAssetVulkan, ct).ConfigureAwait(false);
            if (sha is null)
                throw new InvalidOperationException($"Checksum SHA-256 ausente para '{NomeAssetVulkan}'.");
            return (urlDl, sha);
        }

        throw new ExcecaoRuntimeGpuNaoPublicado(
            $"Pacote '{NomeAssetVulkan}' ainda não publicado nas releases oficiais de {RepoOficial}.");
    }

    private async Task<string?> LerSha256SumsReleaseAsync(List<GitHubReleaseAssetDto> assets, string nomeAlvo, CancellationToken ct)
    {
        var assetSums = assets.FirstOrDefault(a => a.Name == "SHA256SUMS.txt");
        if (assetSums?.BrowserDownloadUrl is not { } urlSums)
            return null;
        if (!PrefixosPermitidos.Any(p => urlSums.StartsWith(p, StringComparison.OrdinalIgnoreCase)))
            return null;

        var texto = await _http.GetStringAsync(urlSums, ct).ConfigureAwait(false);
        foreach (var linha in texto.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var partes = linha.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (partes.Length >= 2 && partes[^1].TrimStart('*') == nomeAlvo)
                return ExtrairSha256Valido(partes[0]);
        }
        return null;
    }

    [GeneratedRegex(@"^[0-9a-fA-F]{64}$", RegexOptions.CultureInvariant)]
    private static partial Regex PadraoSha256();
}
