using System.Runtime.InteropServices;

namespace Tdl.Adapters.Media.Hardware;

/// <summary>
/// Consulta nativa de memória física disponível via kernel32!GlobalMemoryStatusEx (zero WMI).
/// </summary>
public static partial class ConsultaMemoriaWin32
{
    public static (double RamLivreGb, int NucleosCpu) ObterRecursosSistema()
    {
        var nucleos = Math.Max(1, Environment.ProcessorCount);
        var ramLivreGb = 8.0;

        if (OperatingSystem.IsWindows())
        {
            var stat = new MemoryStatusEx { DwLength = (uint)Marshal.SizeOf<MemoryStatusEx>() };
            if (GlobalMemoryStatusEx(ref stat))
                ramLivreGb = Math.Round(stat.UllAvailPhys / (1024.0 * 1024.0 * 1024.0), 1);
        }

        return (ramLivreGb, nucleos);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct MemoryStatusEx
    {
        public uint DwLength;
        public uint DwMemoryLoad;
        public ulong UllTotalPhys;
        public ulong UllAvailPhys;
        public ulong UllTotalPageFile;
        public ulong UllAvailPageFile;
        public ulong UllTotalVirtual;
        public ulong UllAvailVirtual;
        public ulong UllAvailExtendedVirtual;
    }

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool GlobalMemoryStatusEx(ref MemoryStatusEx lpBuffer);
}
