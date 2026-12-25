using System.Collections.Frozen;
using System.Diagnostics;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using Tdl.Domain.Exceptions;

namespace Tdl.Presentation.Updates;

/// <summary>
/// Descreve o pacote de atualização baixado, verificado por SHA-256 e pronto para aplicação.
/// </summary>
public sealed record PlanoAtualizacaoDiretorio(
    string VersaoDestino,
    string DiretorioApp,
    string DiretorioStaging,
    string DiretorioExtraido,
    string CaminhoZip,
    string Sha256Validado,
    string NomeExecutavel = "TradutorLegendas.exe");

/// <summary>
/// Staging validado por SHA-256, ZipSlip guard e aplicação in-place com backup .bak e rollback.
/// Compatível com pacotes .NET 9 (sem exigir _internal/) e remove _internal legado da v2.14.0.
/// </summary>
public sealed class AplicadorAtualizacaoDiretorio
{
    public const int ChunkSize = 65536;
    private static readonly TimeSpan TimeoutPadrao = TimeSpan.FromMinutes(5);

    public static readonly FrozenSet<string> HostsGithubPermitidos = new[]
    {
        "github.com",
        "api.github.com",
        "objects.githubusercontent.com",
        "release-assets.githubusercontent.com",
    }.ToFrozenSet(StringComparer.OrdinalIgnoreCase);

    private readonly HttpClient _http;
    private readonly bool _ownsHttp;

    public AplicadorAtualizacaoDiretorio(HttpClient? httpClient = null)
    {
        if (httpClient is not null)
        {
            _http = httpClient;
            _ownsHttp = false;
        }
        else
        {
            _http = new HttpClient { Timeout = TimeoutPadrao };
            _ownsHttp = true;
        }
    }

    public static void ValidarUrlGithubHttps(string? url)
    {
        var bruta = (url ?? string.Empty).Trim();
        if (!Uri.TryCreate(bruta, UriKind.Absolute, out var uri)
            || !string.Equals(uri.Scheme, Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase)
            || !HostsGithubPermitidos.Contains(uri.Host))
        {
            throw new ErroAtualizacaoException($"URL de atualizacao nao confiavel bloqueada: {bruta}");
        }
    }

    public static string CalcularSha256Arquivo(string caminho)
    {
        using var fs = File.OpenRead(caminho);
        var hash = SHA256.HashData(fs);
        return Convert.ToHexStringLower(hash);
    }

    public static bool VerificarSha256(string caminho, string? sha256Esperado)
    {
        var esperado = NormalizarHash(sha256Esperado);
        if (esperado is null)
            return false;

        var esperadoBytes = Convert.FromHexString(esperado);
        using var fs = File.OpenRead(caminho);
        var realBytes = SHA256.HashData(fs);
        return CryptographicOperations.FixedTimeEquals(realBytes, esperadoBytes);
    }

    public static Dictionary<string, string> ParsearSha256Sums(string? conteudo)
    {
        var mapa = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        if (string.IsNullOrWhiteSpace(conteudo))
            return mapa;

        foreach (var linhaBruta in conteudo.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries))
        {
            var limpa = linhaBruta.Trim();
            if (limpa.Length == 0 || limpa.StartsWith('#'))
                continue;

            var idxEspaco = limpa.IndexOfAny([' ', '\t']);
            if (idxEspaco <= 0)
                continue;

            var digest = NormalizarHash(limpa[..idxEspaco]);
            var nome = limpa[(idxEspaco + 1)..].Trim().TrimStart('*').Trim();
            var nomeBase = Path.GetFileName(nome);
            if (digest is not null && nomeBase.Length > 0)
                mapa[nomeBase.ToLowerInvariant()] = digest;
        }
        return mapa;
    }

    public static void ExtrairZipSeguro(string caminhoZip, string pastaDestino)
    {
        var destinoResolvido = Path.GetFullPath(pastaDestino);
        Directory.CreateDirectory(destinoResolvido);
        var prefixo = destinoResolvido.EndsWith(Path.DirectorySeparatorChar)
            ? destinoResolvido
            : destinoResolvido + Path.DirectorySeparatorChar;

        using var archive = ZipFile.OpenRead(caminhoZip);
        foreach (var entry in archive.Entries)
        {
            var alvo = Path.GetFullPath(Path.Combine(destinoResolvido, entry.FullName));
            if (!alvo.StartsWith(prefixo, StringComparison.OrdinalIgnoreCase)
                && !string.Equals(alvo, destinoResolvido, StringComparison.OrdinalIgnoreCase))
            {
                throw new ErroAtualizacaoException($"Entrada zip maliciosa detectada (ZipSlip): {entry.FullName}");
            }

            if (string.IsNullOrEmpty(entry.Name))
            {
                Directory.CreateDirectory(alvo);
                continue;
            }

            var pastaPai = Path.GetDirectoryName(alvo);
            if (!string.IsNullOrEmpty(pastaPai))
                Directory.CreateDirectory(pastaPai);
            entry.ExtractToFile(alvo, overwrite: true);
        }
    }

    public static bool VerificarPermissaoEscrita(string? diretorio)
    {
        if (string.IsNullOrWhiteSpace(diretorio) || !Directory.Exists(diretorio))
            return false;

        var sonda = Path.Combine(diretorio, $".tdl_write_test_{Environment.ProcessId}.tmp");
        try
        {
            File.WriteAllText(sonda, "ok", Encoding.UTF8);
            File.Delete(sonda);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return false;
        }
    }

    public async Task<PlanoAtualizacaoDiretorio> PrepararAtualizacaoAsync(
        string urlAsset,
        string sha256Esperado,
        string versaoDestino,
        string diretorioApp,
        string nomeExecutavel = "TradutorLegendas.exe",
        Action<double>? aoProgredir = null,
        Func<bool>? cancelado = null,
        CancellationToken ct = default)
    {
        var shaLimpo = NormalizarHash(sha256Esperado)
            ?? throw new ErroAtualizacaoException("Atualizacao abortada: hash SHA-256 ausente ou invalido.");

        if (!VerificarPermissaoEscrita(diretorioApp))
            throw new ErroAtualizacaoException("Permissao de escrita insuficiente na pasta da aplicacao.");

        var verLimpa = versaoDestino.Trim().TrimStart('v', 'V');
        var staging = Path.Combine(Path.GetTempPath(), $"tdl_update_{verLimpa}_{Guid.NewGuid():N}"[..36]);
        Directory.CreateDirectory(staging);
        var caminhoZip = Path.Combine(staging, $"update-{verLimpa}.zip");

        try
        {
            await BaixarZipAsync(urlAsset, caminhoZip, aoProgredir, cancelado, ct).ConfigureAwait(false);
            if (!VerificarSha256(caminhoZip, shaLimpo))
                throw new ErroAtualizacaoException("Falha na verificacao de integridade SHA-256 do download.");

            var pastaBruta = Path.Combine(staging, "extraido");
            ExtrairZipSeguro(caminhoZip, pastaBruta);
            var pastaExtraida = AchatarPastaUnica(pastaBruta, nomeExecutavel);
            var exeNovo = Path.Combine(pastaExtraida, nomeExecutavel);
            if (!File.Exists(exeNovo))
                throw new ErroAtualizacaoException($"Pacote invalido: {nomeExecutavel} ausente.");

            aoProgredir?.Invoke(1.0);
            return new PlanoAtualizacaoDiretorio(
                VersaoDestino: versaoDestino,
                DiretorioApp: Path.GetFullPath(diretorioApp),
                DiretorioStaging: staging,
                DiretorioExtraido: pastaExtraida,
                CaminhoZip: caminhoZip,
                Sha256Validado: shaLimpo,
                NomeExecutavel: nomeExecutavel);
        }
        catch
        {
            RemoverCaminho(staging);
            throw;
        }
    }

    public static void AplicarEmDiretorio(
        PlanoAtualizacaoDiretorio plano,
        Action<string, string>? copiarArquivoOverride = null)
    {
        var app = plano.DiretorioApp;
        var src = plano.DiretorioExtraido;
        var alvosGerenciados = ColetarAlvosGerenciados(src, app, plano.NomeExecutavel);
        var backupsCriados = new List<(string Atual, string Backup)>();

        foreach (var nome in alvosGerenciados)
            RemoverCaminho(Path.Combine(app, $"{nome}.bak"));

        try
        {
            foreach (var nome in alvosGerenciados)
            {
                var atual = Path.Combine(app, nome);
                if (File.Exists(atual) || Directory.Exists(atual))
                {
                    var bak = Path.Combine(app, $"{nome}.bak");
                    MoverCaminho(atual, bak);
                    backupsCriados.Add((atual, bak));
                }
            }

            CopiarNovosArtefatos(src, app, plano.NomeExecutavel, copiarArquivoOverride);
        }
        catch (Exception ex)
        {
            foreach (var nome in alvosGerenciados)
                RemoverCaminho(Path.Combine(app, nome));

            for (var i = backupsCriados.Count - 1; i >= 0; i--)
            {
                var (atual, bak) = backupsCriados[i];
                if (File.Exists(bak) || Directory.Exists(bak))
                    MoverCaminho(bak, atual);
            }

            throw new ErroAtualizacaoException($"Falha ao aplicar atualizacao; rollback executado: {ex.Message}", ex);
        }

        foreach (var (_, bak) in backupsCriados)
            RemoverCaminho(bak);
        RemoverCaminho(plano.DiretorioStaging);
    }

    public static string GerarScriptSubstituicao(PlanoAtualizacaoDiretorio plano, int pidAtual)
    {
        var appDir = Path.GetFullPath(plano.DiretorioApp);
        var srcDir = Path.GetFullPath(plano.DiretorioExtraido);
        var staging = Path.GetFullPath(plano.DiretorioStaging);
        var exe = plano.NomeExecutavel;
        var caminhoCmd = Path.Combine(staging, "aplicar_atualizacao.cmd");

        var linhas = new[]
        {
            "@echo off",
            "setlocal",
            $"set \"APP_DIR={appDir}\"",
            $"set \"SRC_DIR={srcDir}\"",
            $"set \"STAGING_DIR={staging}\"",
            $"set \"EXE_NAME={exe}\"",
            $"set \"TARGET_PID={pidAtual}\"",
            "set /a TRIES=0",
            ":wait_pid",
            "tasklist /FI \"PID eq %TARGET_PID%\" 2>nul | find \"%TARGET_PID%\" >nul",
            "if errorlevel 1 goto :apply_update",
            "set /a TRIES+=1",
            "if %TRIES% GEQ 30 exit /b 1",
            "timeout /t 1 /nobreak >nul",
            "goto :wait_pid",
            "",
            ":apply_update",
            "if exist \"%APP_DIR%\\%EXE_NAME%.bak\" del /f /q \"%APP_DIR%\\%EXE_NAME%.bak\" >nul 2>&1",
            "if exist \"%APP_DIR%\\TradutorLegendas.Cli.exe.bak\" del /f /q \"%APP_DIR%\\TradutorLegendas.Cli.exe.bak\" >nul 2>&1",
            "if exist \"%APP_DIR%\\e_sqlite3.dll.bak\" del /f /q \"%APP_DIR%\\e_sqlite3.dll.bak\" >nul 2>&1",
            "if exist \"%APP_DIR%\\locales.bak\" rmdir /s /q \"%APP_DIR%\\locales.bak\" >nul 2>&1",
            "if exist \"%APP_DIR%\\LICENSES.bak\" rmdir /s /q \"%APP_DIR%\\LICENSES.bak\" >nul 2>&1",
            "if exist \"%APP_DIR%\\_internal.bak\" rmdir /s /q \"%APP_DIR%\\_internal.bak\" >nul 2>&1",
            "if exist \"%APP_DIR%\\%EXE_NAME%\" move /y \"%APP_DIR%\\%EXE_NAME%\" \"%APP_DIR%\\%EXE_NAME%.bak\" >nul || goto :rollback",
            "if exist \"%APP_DIR%\\TradutorLegendas.Cli.exe\" move /y \"%APP_DIR%\\TradutorLegendas.Cli.exe\" \"%APP_DIR%\\TradutorLegendas.Cli.exe.bak\" >nul || goto :rollback",
            "if exist \"%APP_DIR%\\e_sqlite3.dll\" move /y \"%APP_DIR%\\e_sqlite3.dll\" \"%APP_DIR%\\e_sqlite3.dll.bak\" >nul || goto :rollback",
            "if exist \"%APP_DIR%\\locales\" move /y \"%APP_DIR%\\locales\" \"%APP_DIR%\\locales.bak\" >nul || goto :rollback",
            "if exist \"%APP_DIR%\\LICENSES\" move /y \"%APP_DIR%\\LICENSES\" \"%APP_DIR%\\LICENSES.bak\" >nul || goto :rollback",
            "if exist \"%APP_DIR%\\_internal\" move /y \"%APP_DIR%\\_internal\" \"%APP_DIR%\\_internal.bak\" >nul || goto :rollback",
            "copy /y \"%SRC_DIR%\\%EXE_NAME%\" \"%APP_DIR%\\%EXE_NAME%\" >nul || goto :rollback",
            "if exist \"%SRC_DIR%\\TradutorLegendas.Cli.exe\" copy /y \"%SRC_DIR%\\TradutorLegendas.Cli.exe\" \"%APP_DIR%\\TradutorLegendas.Cli.exe\" >nul || goto :rollback",
            "for %%F in (\"%SRC_DIR%\\*.dll\") do copy /y \"%%~fF\" \"%APP_DIR%\\%%~nxF\" >nul || goto :rollback",
            "if exist \"%SRC_DIR%\\locales\" xcopy /e /i /y /q \"%SRC_DIR%\\locales\" \"%APP_DIR%\\locales\" >nul",
            "if exist \"%SRC_DIR%\\LICENSES\" xcopy /e /i /y /q \"%SRC_DIR%\\LICENSES\" \"%APP_DIR%\\LICENSES\" >nul",
            "if exist \"%SRC_DIR%\\.env.example\" copy /y \"%SRC_DIR%\\.env.example\" \"%APP_DIR%\\.env.example\" >nul",
            "if not exist \"%APP_DIR%\\glossario.txt\" if exist \"%SRC_DIR%\\glossario.txt\" copy /y \"%SRC_DIR%\\glossario.txt\" \"%APP_DIR%\\glossario.txt\" >nul",
            "if not exist \"%APP_DIR%\\glossarios\" mkdir \"%APP_DIR%\\glossarios\" >nul 2>&1",
            "if not exist \"%APP_DIR%\\bin\" mkdir \"%APP_DIR%\\bin\" >nul 2>&1",
            "del /f /q \"%APP_DIR%\\%EXE_NAME%.bak\" >nul 2>&1",
            "del /f /q \"%APP_DIR%\\TradutorLegendas.Cli.exe.bak\" >nul 2>&1",
            "del /f /q \"%APP_DIR%\\e_sqlite3.dll.bak\" >nul 2>&1",
            "rmdir /s /q \"%APP_DIR%\\locales.bak\" >nul 2>&1",
            "rmdir /s /q \"%APP_DIR%\\LICENSES.bak\" >nul 2>&1",
            "rmdir /s /q \"%APP_DIR%\\_internal.bak\" >nul 2>&1",
            "start \"\" \"%APP_DIR%\\%EXE_NAME%\"",
            "rmdir /s /q \"%STAGING_DIR%\" >nul 2>&1",
            "exit /b 0",
            "",
            ":rollback",
            "if exist \"%APP_DIR%\\%EXE_NAME%.bak\" move /y \"%APP_DIR%\\%EXE_NAME%.bak\" \"%APP_DIR%\\%EXE_NAME%\" >nul 2>&1",
            "if exist \"%APP_DIR%\\TradutorLegendas.Cli.exe.bak\" move /y \"%APP_DIR%\\TradutorLegendas.Cli.exe.bak\" \"%APP_DIR%\\TradutorLegendas.Cli.exe\" >nul 2>&1",
            "if exist \"%APP_DIR%\\e_sqlite3.dll.bak\" move /y \"%APP_DIR%\\e_sqlite3.dll.bak\" \"%APP_DIR%\\e_sqlite3.dll\" >nul 2>&1",
            "if exist \"%APP_DIR%\\locales.bak\" move /y \"%APP_DIR%\\locales.bak\" \"%APP_DIR%\\locales\" >nul 2>&1",
            "if exist \"%APP_DIR%\\LICENSES.bak\" move /y \"%APP_DIR%\\LICENSES.bak\" \"%APP_DIR%\\LICENSES\" >nul 2>&1",
            "if exist \"%APP_DIR%\\_internal.bak\" move /y \"%APP_DIR%\\_internal.bak\" \"%APP_DIR%\\_internal\" >nul 2>&1",
            "exit /b 1",
        };

        File.WriteAllText(caminhoCmd, string.Join("\r\n", linhas) + "\r\n", new UTF8Encoding(false));
        return caminhoCmd;
    }

    public static bool DispararScriptSubstituicao(string caminhoScript)
    {
        var psi = new ProcessStartInfo("cmd.exe", ["/c", caminhoScript])
        {
            CreateNoWindow = true,
            UseShellExecute = false,
            WorkingDirectory = Path.GetTempPath(),
        };
        using var proc = Process.Start(psi);
        return proc is not null;
    }

    public void Dispose()
    {
        if (_ownsHttp)
            _http.Dispose();
    }

    private async Task BaixarZipAsync(
        string url,
        string destino,
        Action<double>? aoProgredir,
        Func<bool>? cancelado,
        CancellationToken ct)
    {
        ValidarUrlGithubHttps(url);
        var caminhoPart = $"{destino}.part";
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        req.Headers.UserAgent.ParseAdd("TradutorDeLegendas-Updater/3.0");

        using var resp = await _http.SendAsync(req, HttpCompletionOption.ResponseHeadersRead, ct).ConfigureAwait(false);
        if ((int)resp.StatusCode >= 400)
            throw new ErroAtualizacaoException($"HTTP {(int)resp.StatusCode} ao baixar pacote de atualizacao.");

        var total = resp.Content.Headers.ContentLength ?? 0L;
        var baixado = 0L;
        var buffer = new byte[ChunkSize];

        await using (var input = await resp.Content.ReadAsStreamAsync(ct).ConfigureAwait(false))
        await using (var output = File.Create(caminhoPart))
        {
            int lidos;
            while ((lidos = await input.ReadAsync(buffer, ct).ConfigureAwait(false)) > 0)
            {
                if (cancelado?.Invoke() == true)
                    throw new OperationCanceledException("Atualizacao cancelada pelo usuario.");
                await output.WriteAsync(buffer.AsMemory(0, lidos), ct).ConfigureAwait(false);
                baixado += lidos;
                if (total > 0)
                    aoProgredir?.Invoke(Math.Min(0.8, ((double)baixado / total) * 0.8));
            }
        }

        File.Move(caminhoPart, destino, overwrite: true);
    }

    private static List<string> ColetarAlvosGerenciados(string src, string app, string nomeExe)
    {
        var alvos = new HashSet<string>(StringComparer.OrdinalIgnoreCase)
        {
            nomeExe,
            "TradutorLegendas.Cli.exe",
            "locales",
            "LICENSES",
            "_internal",
        };

        foreach (var pasta in new[] { src, app })
        {
            if (!Directory.Exists(pasta))
                continue;
            foreach (var dll in Directory.EnumerateFiles(pasta, "*.dll", SearchOption.TopDirectoryOnly))
                alvos.Add(Path.GetFileName(dll));
        }

        return [.. alvos];
    }

    private static void CopiarNovosArtefatos(
        string src,
        string app,
        string nomeExe,
        Action<string, string>? copiarArquivoOverride)
    {
        var copiar = copiarArquivoOverride ?? ((origem, destino) => File.Copy(origem, destino, overwrite: true));

        copiar(Path.Combine(src, nomeExe), Path.Combine(app, nomeExe));

        var cliSrc = Path.Combine(src, "TradutorLegendas.Cli.exe");
        if (File.Exists(cliSrc))
            copiar(cliSrc, Path.Combine(app, "TradutorLegendas.Cli.exe"));

        foreach (var dll in Directory.EnumerateFiles(src, "*.dll", SearchOption.TopDirectoryOnly))
            copiar(dll, Path.Combine(app, Path.GetFileName(dll)));

        foreach (var sub in new[] { "locales", "LICENSES" })
        {
            var subSrc = Path.Combine(src, sub);
            if (Directory.Exists(subSrc))
                CopiarDiretorio(subSrc, Path.Combine(app, sub), sobrescrever: true, copiar);
        }

        var envEx = Path.Combine(src, ".env.example");
        if (File.Exists(envEx))
            copiar(envEx, Path.Combine(app, ".env.example"));

        var glossSrc = Path.Combine(src, "glossario.txt");
        var glossDst = Path.Combine(app, "glossario.txt");
        if (File.Exists(glossSrc) && !File.Exists(glossDst))
            copiar(glossSrc, glossDst);

        CopiarDiretorio(Path.Combine(src, "glossarios"), Path.Combine(app, "glossarios"), sobrescrever: false, copiar);
        CopiarDiretorio(Path.Combine(src, "bin"), Path.Combine(app, "bin"), sobrescrever: false, copiar);
    }

    private static void CopiarDiretorio(
        string origemDir,
        string destinoDir,
        bool sobrescrever,
        Action<string, string> copiar)
    {
        if (!Directory.Exists(origemDir))
            return;

        Directory.CreateDirectory(destinoDir);
        foreach (var arq in Directory.EnumerateFiles(origemDir, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(origemDir, arq);
            var alvo = Path.Combine(destinoDir, rel);
            var pai = Path.GetDirectoryName(alvo);
            if (!string.IsNullOrEmpty(pai))
                Directory.CreateDirectory(pai);
            if (sobrescrever || !File.Exists(alvo))
                copiar(arq, alvo);
        }
    }

    private static string AchatarPastaUnica(string pastaRaiz, string nomeExe)
    {
        if (File.Exists(Path.Combine(pastaRaiz, nomeExe)))
            return pastaRaiz;

        var subdirs = Directory.GetDirectories(pastaRaiz);
        if (subdirs.Length == 1 && File.Exists(Path.Combine(subdirs[0], nomeExe)))
            return subdirs[0];

        return pastaRaiz;
    }

    private static string? NormalizarHash(string? bruto)
    {
        var limpo = (bruto ?? string.Empty).Trim().ToLowerInvariant();
        if (limpo.StartsWith("sha256:", StringComparison.Ordinal))
            limpo = limpo[7..].Trim();
        if (limpo.Length != 64)
            return null;
        foreach (var c in limpo)
        {
            if (!Uri.IsHexDigit(c))
                return null;
        }
        return limpo;
    }

    private static void MoverCaminho(string origem, string destino)
    {
        if (Directory.Exists(origem))
            Directory.Move(origem, destino);
        else if (File.Exists(origem))
            File.Move(origem, destino, overwrite: true);
    }

    private static void RemoverCaminho(string caminho)
    {
        try
        {
            if (Directory.Exists(caminho))
                Directory.Delete(caminho, recursive: true);
            else if (File.Exists(caminho))
                File.Delete(caminho);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
    }
}
