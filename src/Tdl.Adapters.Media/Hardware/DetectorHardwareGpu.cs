using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32;
using Tdl.Adapters.Media.Locator;
using Tdl.Adapters.Media.Processes;
using Tdl.Domain.Contracts;
using Tdl.Domain.Ports;
using Tdl.Domain.Whisper;

namespace Tdl.Adapters.Media.Hardware;

/// <summary>
/// Detector de hardware GPU compatível com Native AOT (Zero WMI):
/// Vulkan DLL -> nvidia-smi -> DXGI 1.4 VTable -> Registro Windows 64-bit.
/// </summary>
public sealed class DetectorHardwareGpu : IDetectorHardwareGpuPort
{
    public static readonly string[] AdaptadoresIgnorados =
    [
        "microsoft basic render",
        "parsec",
        "rdpudd",
        "citrix",
        "vmware",
        "virtualbox",
        "hyper-v",
    ];

    private const string ChaveVideoWin = @"SYSTEM\CurrentControlSet\Control\Class\{4d36e968-e325-11ce-bfc1-08002be10318}";

    public static bool VerificarDriverVulkan()
    {
        if (OperatingSystem.IsWindows())
        {
            if (NativeLibrary.TryLoad("vulkan-1.dll", out var handle))
            {
                NativeLibrary.Free(handle);
                return true;
            }
            return false;
        }
        return LocalizadorFerramentasMidia.LocalizarNoPath("vulkaninfo") is not null;
    }

    public static string InferirFabricante(string? nome)
    {
        var texto = (nome ?? string.Empty).ToLowerInvariant();
        if (texto.Contains("nvidia") || texto.Contains("geforce") || texto.Contains("quadro") || texto.Contains("rtx") || texto.Contains("gtx"))
            return "nvidia";
        if (texto.Contains("amd") || texto.Contains("radeon") || texto.Contains("rx "))
            return "amd";
        if (texto.Contains("intel") || texto.Contains("arc") || texto.Contains("iris") || texto.Contains("uhd") || texto.Contains("hd graphics"))
            return "intel";
        return "desconhecido";
    }

    public InfoGpu Detectar()
    {
        var suportaVk = VerificarDriverVulkan();

        var gpuNvidia = ConsultarNvidiaSmi(suportaVk);
        if (gpuNvidia is not null)
            return gpuNvidia;

        var gpuDxgi = DxgiGpuProbe.Detectar(suportaVk, AdaptadoresIgnorados);
        if (gpuDxgi is not null)
            return gpuDxgi;

        var gpuReg = ConsultarRegistroWindows(suportaVk);
        if (gpuReg is not null)
            return gpuReg;

        return new InfoGpu(
            Disponivel: false,
            Fabricante: "desconhecido",
            Nome: string.Empty,
            VramTotalMb: 0,
            VramLivreMb: 0,
            VramEstimada: false,
            SuportaVulkan: suportaVk,
            SuportaCuda: false);
    }

    public (bool Cabe, string Motivo) CabeNaVram(string modeloId, InfoGpu infoGpu) =>
        ArvoreRecomendacaoWhisper.CabeNaVram(modeloId, infoGpu);

    private static InfoGpu? ConsultarNvidiaSmi(bool suportaVulkan)
    {
        try
        {
            var res = ExecutorProcessoExterno.Executar(
                "nvidia-smi",
                ["--query-gpu=name,memory.total,memory.free,compute_cap", "--format=csv,noheader,nounits"],
                TimeSpan.FromSeconds(4));

            if (res.ExitCode != 0 || string.IsNullOrWhiteSpace(res.StdOut))
                return null;

            InfoGpu? melhor = null;
            foreach (var linha in res.StdOut.Split('\n', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
            {
                var partes = linha.Split(',');
                if (partes.Length < 3)
                    continue;

                var nome = partes[0].Trim();
                if (string.IsNullOrEmpty(nome)
                    || !TryParseIntSeguro(partes[1], out var totalMb)
                    || !TryParseIntSeguro(partes[2], out var livreMb)
                    || totalMb <= 0)
                {
                    continue;
                }

                var capStr = partes.Length >= 4 ? partes[3].Trim() : string.Empty;
                var suportaCuda = !string.IsNullOrEmpty(capStr)
                    && TryParseIntSeguro(capStr.Split('.')[0], out var major)
                    && major >= 5;

                var candidato = new InfoGpu(
                    Disponivel: true,
                    Fabricante: "nvidia",
                    Nome: nome,
                    VramTotalMb: totalMb,
                    VramLivreMb: Math.Max(0, livreMb),
                    VramEstimada: false,
                    SuportaVulkan: suportaVulkan,
                    SuportaCuda: suportaCuda,
                    ComputeCap: capStr);

                if (melhor is null || candidato.VramLivreMb > melhor.VramLivreMb)
                    melhor = candidato;
            }

            return melhor;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static InfoGpu? ConsultarRegistroWindows(bool suportaVulkan)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        try
        {
            using var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var chavePai = hklm.OpenSubKey(ChaveVideoWin);
            if (chavePai is null)
                return null;

            InfoGpu? melhor = null;
            for (var idx = 0; idx < 16; idx++)
            {
                try
                {
                    using var sub = chavePai.OpenSubKey($"{idx:D4}");
                    if (sub is null)
                        continue;

                    var nome = (sub.GetValue("DriverDesc") as string) ?? (sub.GetValue("AdapterString") as string);
                    if (string.IsNullOrWhiteSpace(nome))
                        continue;

                    var nomeLimpo = nome.Trim();
                    var nomeLower = nomeLimpo.ToLowerInvariant();
                    if (AdaptadoresIgnorados.Any(t => nomeLower.Contains(t, StringComparison.Ordinal)))
                        continue;

                    var rawMem = sub.GetValue("HardwareInformation.qwMemorySize")
                        ?? sub.GetValue("HardwareInformation.MemorySize");
                    var totalBytes = ConverterMemoriaRegistro(rawMem);
                    var totalMb = (int)(totalBytes / (1024UL * 1024UL));
                    if (totalMb <= 0)
                        continue;

                    var livreMb = totalMb < 1536
                        ? Math.Max(0, totalMb - 256)
                        : Math.Max(0, totalMb - Math.Min(700, (int)(totalMb * 0.25)));

                    var fabricante = InferirFabricante(nomeLimpo);
                    var candidato = new InfoGpu(
                        Disponivel: true,
                        Fabricante: fabricante,
                        Nome: nomeLimpo,
                        VramTotalMb: totalMb,
                        VramLivreMb: livreMb,
                        VramEstimada: true,
                        SuportaVulkan: suportaVulkan,
                        SuportaCuda: fabricante == "nvidia" && totalMb >= 1024);

                    if (melhor is null || candidato.VramTotalMb > melhor.VramTotalMb)
                        melhor = candidato;
                }
                catch (Exception)
                {
                }
            }

            return melhor;
        }
        catch (Exception)
        {
            return null;
        }
    }

    private static ulong ConverterMemoriaRegistro(object? raw) => raw switch
    {
        long l when l > 0 => (ulong)l,
        int i when i > 0 => (ulong)i,
        byte[] bytes when bytes.Length >= 8 => BitConverter.ToUInt64(bytes, 0),
        byte[] bytes when bytes.Length >= 4 => BitConverter.ToUInt32(bytes, 0),
        _ => 0UL,
    };

    private static bool TryParseIntSeguro(string? valor, out int resultado)
    {
        resultado = 0;
        if (string.IsNullOrWhiteSpace(valor))
            return false;
        if (double.TryParse(valor.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d))
        {
            resultado = (int)d;
            return true;
        }
        return false;
    }
}
