using System.IO.Compression;
using System.Text;
using Tdl.Adapters.Media.Hardware;
using Tdl.Adapters.Media.Processes;
using Tdl.Adapters.Media.Whisper;
using Tdl.Presentation.Logging;

namespace Tdl.Integration.Tests;

public sealed class MediaAndProcessIntegrationTests : IDisposable
{
    private readonly string _tmpDir;

    public MediaAndProcessIntegrationTests()
    {
        _tmpDir = Path.Combine(Path.GetTempPath(), $"tdl_media_{Guid.NewGuid():N}");
        Directory.CreateDirectory(_tmpDir);
    }

    public void Dispose()
    {
        if (Directory.Exists(_tmpDir))
        {
            try { Directory.Delete(_tmpDir, recursive: true); } catch (IOException) { }
        }
    }

    [Fact]
    public void RepositorioModelosWhisper_ExtraiGgmlDePacoteHibridoPeZip()
    {
        var zipPuro = Path.Combine(_tmpDir, "inner.zip");
        var conteudoEsperado = Encoding.UTF8.GetBytes("GGML_TINY_FAKE_WEIGHTS_" + new string('X', 2048));
        using (var zf = ZipFile.Open(zipPuro, ZipArchiveMode.Create))
        {
            var entry = zf.CreateEntry("ggml-tiny.bin");
            using var s = entry.Open();
            s.Write(conteudoEsperado);
        }

        // Simula prefixo PE/APE de .llamafile concatenado antes do ZIP
        var llamafileHibrido = Path.Combine(_tmpDir, "whisper-tiny.exe");
        var prefixoPe = new byte[4096];
        prefixoPe[0] = (byte)'M';
        prefixoPe[1] = (byte)'Z';
        using (var fs = new FileStream(llamafileHibrido, FileMode.Create, FileAccess.Write))
        {
            fs.Write(prefixoPe);
            fs.Write(File.ReadAllBytes(zipPuro));
        }

        var saidaDir = Path.Combine(_tmpDir, "out_bin");
        var extraido = RepositorioModelosWhisper.ExtrairPesoGgmlDePacote(llamafileHibrido, "ggml-tiny.bin", saidaDir);
        Assert.True(File.Exists(extraido));
        Assert.Equal(conteudoEsperado, File.ReadAllBytes(extraido));
    }

    [Fact]
    public void RepositorioRuntimeGpu_BloqueiaZipSlip()
    {
        var zipMalicioso = Path.Combine(_tmpDir, "evil.zip");
        using (var zf = ZipFile.Open(zipMalicioso, ZipArchiveMode.Create))
        {
            var entry = zf.CreateEntry("../../escape.dll");
            using var s = entry.Open();
            s.Write(Encoding.UTF8.GetBytes("bad"));
        }

        var destino = Path.Combine(_tmpDir, "gpu-vulkan");
        Assert.Throws<InvalidOperationException>(() => RepositorioRuntimeGpu.ExtrairZipSeguro(zipMalicioso, destino));
    }

    [Fact]
    public async Task ExecutorProcessoExterno_SaidaExtensaSemDeadlockECancelamento()
    {
        if (!OperatingSystem.IsWindows())
            return;

        // Gera > 128 KB em stdout sem deadlock
        var res = await ExecutorProcessoExterno.ExecutarAsync(
            "pwsh",
            ["-NoProfile", "-Command", "[Console]::Out.Write('A' * 150000)"],
            TimeSpan.FromSeconds(15));
        Assert.Equal(0, res.ExitCode);
        Assert.True(res.StdOut.Length >= 150000);

        using var job = new WindowsJobObjectGuard();
        Assert.True(job.Ativo);

        using var cts = new CancellationTokenSource(TimeSpan.FromMilliseconds(350));
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            ExecutorProcessoExterno.ExecutarAsync(
                "pwsh",
                ["-NoProfile", "-Command", "Start-Sleep -Seconds 30"],
                TimeSpan.FromSeconds(15),
                ct: cts.Token));
    }

    [Fact]
    public void DetectorHardwareGpu_ExecutaSemWmiESemExcecao()
    {
        var detector = new DetectorHardwareGpu();
        var info = detector.Detectar();
        Assert.NotNull(info);
        Assert.NotNull(info.Fabricante);
    }

    [Fact]
    public void LoggerRotativo_LazyExpurgaAntigosEImpõeTeto()
    {
        var logDir = Path.Combine(_tmpDir, "logs");
        var logger = new LoggerRotativo(limiteBytes: 300, diasRetencao: 7);
        Assert.False(Directory.Exists(logDir));

        Directory.CreateDirectory(logDir);
        var antigo = Path.Combine(logDir, $"tradutor_{DateTime.Now.AddDays(-15):yyyyMMdd}.log");
        File.WriteAllText(antigo, "old");

        logger.Inicializar(logDir, instalarHooks: false);
        Assert.False(File.Exists(antigo));

        for (var i = 0; i < 10; i++)
            logger.Info("Authorization: Bearer segredo123456 " + new string('Z', 60));

        var logHoje = Path.Combine(logDir, $"tradutor_{DateTime.Now:yyyyMMdd}.log");
        var texto = File.ReadAllText(logHoje);
        Assert.DoesNotContain("segredo123456", texto);
        Assert.Contains("[REDACTED]", texto);
        Assert.Contains("Limite diario de log atingido", texto);
    }
}
