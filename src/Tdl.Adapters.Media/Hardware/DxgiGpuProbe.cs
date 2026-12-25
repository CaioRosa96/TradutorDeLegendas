using System.Runtime.InteropServices;
using Tdl.Domain.Contracts;

namespace Tdl.Adapters.Media.Hardware;

/// <summary>
/// Sonda nativa DXGI 1.4 via [LibraryImport] e VTable COM direta (zero WMI, zero reflexão, 100% Native AOT).
/// </summary>
internal static partial class DxgiGpuProbe
{
    private const uint DxgiAdapterFlagSoftware = 2;
    private const uint DxgiMemorySegmentGroupLocal = 0;
    private const int DxgiErrorNotFound = unchecked((int)0x887A0002);

    private static readonly Guid IidFactory1 = new("770aae78-f26f-4dba-a829-253c83d1b387");
    private static readonly Guid IidAdapter3 = new("645967a4-1392-4310-a798-8053ce3e93fd");

    public static unsafe InfoGpu? Detectar(bool suportaVulkan, IReadOnlyList<string> adaptadoresIgnorados)
    {
        if (!OperatingSystem.IsWindows())
            return null;

        nint factory = 0;
        try
        {
            var iid = IidFactory1;
            if (CreateDXGIFactory1(in iid, out factory) < 0 || factory == 0)
                return null;

            var factoryVtbl = *(void***)factory;
            var enumAdapters1 = (delegate* unmanaged[Stdcall]<nint, uint, nint*, int>)factoryVtbl[12];
            InfoGpu? melhor = null;

            for (uint idx = 0; idx < 16; idx++)
            {
                nint adapter = 0;
                var hr = enumAdapters1(factory, idx, &adapter);
                if (hr == DxgiErrorNotFound || hr < 0 || adapter == 0)
                    break;

                try
                {
                    var adapterVtbl = *(void***)adapter;
                    var getDesc1 = (delegate* unmanaged[Stdcall]<nint, DxgiAdapterDesc1*, int>)adapterVtbl[10];
                    DxgiAdapterDesc1 desc;
                    if (getDesc1(adapter, &desc) < 0)
                        continue;

                    if ((desc.Flags & DxgiAdapterFlagSoftware) != 0)
                        continue;

                    var nome = new string(desc.Description).Trim();
                    if (string.IsNullOrEmpty(nome))
                        continue;

                    var nomeLower = nome.ToLowerInvariant();
                    if (adaptadoresIgnorados.Any(termo => nomeLower.Contains(termo, StringComparison.Ordinal)))
                        continue;

                    var totalMb = (int)(desc.DedicatedVideoMemory / (1024 * 1024));
                    if (totalMb <= 0)
                        continue;

                    var livreMb = totalMb < 1536
                        ? Math.Max(0, totalMb - 256)
                        : Math.Max(0, totalMb - Math.Min(700, (int)(totalMb * 0.25)));
                    var estimada = true;

                    var queryInterface = (delegate* unmanaged[Stdcall]<nint, Guid*, nint*, int>)adapterVtbl[0];
                    var iidA3 = IidAdapter3;
                    nint adapter3 = 0;
                    if (queryInterface(adapter, &iidA3, &adapter3) >= 0 && adapter3 != 0)
                    {
                        try
                        {
                            var a3Vtbl = *(void***)adapter3;
                            var queryMem = (delegate* unmanaged[Stdcall]<nint, uint, uint, DxgiQueryVideoMemoryInfo*, int>)a3Vtbl[14];
                            DxgiQueryVideoMemoryInfo memInfo;
                            if (queryMem(adapter3, 0, DxgiMemorySegmentGroupLocal, &memInfo) >= 0 && memInfo.Budget > 0)
                            {
                                var disponivel = memInfo.Budget > memInfo.CurrentUsage
                                    ? memInfo.Budget - memInfo.CurrentUsage
                                    : 0UL;
                                livreMb = (int)Math.Min(disponivel / (1024UL * 1024UL), (ulong)totalMb);
                                estimada = false;
                            }
                        }
                        finally
                        {
                            ReleaseCom(adapter3);
                        }
                    }

                    var fabricante = DetectorHardwareGpu.InferirFabricante(nome);
                    var candidato = new InfoGpu(
                        Disponivel: true,
                        Fabricante: fabricante,
                        Nome: nome,
                        VramTotalMb: totalMb,
                        VramLivreMb: livreMb,
                        VramEstimada: estimada,
                        SuportaVulkan: suportaVulkan,
                        SuportaCuda: fabricante == "nvidia" && totalMb >= 1024);

                    if (melhor is null || candidato.VramLivreMb > melhor.VramLivreMb)
                        melhor = candidato;
                }
                finally
                {
                    ReleaseCom(adapter);
                }
            }

            return melhor;
        }
        catch (DllNotFoundException)
        {
            return null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
        finally
        {
            if (factory != 0)
                ReleaseCom(factory);
        }
    }

    private static unsafe void ReleaseCom(nint comPtr)
    {
        if (comPtr == 0)
            return;
        var vtbl = *(void***)comPtr;
        var release = (delegate* unmanaged[Stdcall]<nint, uint>)vtbl[2];
        release(comPtr);
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private unsafe struct DxgiAdapterDesc1
    {
        public fixed char Description[128];
        public uint VendorId;
        public uint DeviceId;
        public uint SubSysId;
        public uint Revision;
        public nuint DedicatedVideoMemory;
        public nuint DedicatedSystemMemory;
        public nuint SharedSystemMemory;
        public long AdapterLuid;
        public uint Flags;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct DxgiQueryVideoMemoryInfo
    {
        public ulong Budget;
        public ulong CurrentUsage;
        public ulong AvailableForReservation;
        public ulong CurrentReservation;
    }

    [LibraryImport("dxgi.dll")]
    private static partial int CreateDXGIFactory1(in Guid riid, out nint ppFactory);
}
