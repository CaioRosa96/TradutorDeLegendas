using System.Diagnostics;
using System.Runtime.InteropServices;

namespace Tdl.Adapters.Media.Processes;

/// <summary>
/// Protege subprocessos externos com Windows Job Object (JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE),
/// garantindo zero processos órfãos mesmo em encerramento abrupto do processo pai.
/// </summary>
public sealed partial class WindowsJobObjectGuard : IDisposable
{
    private const int JobObjectExtendedLimitInformation = 9;
    private const uint JobObjectLimitKillOnJobClose = 0x00002000;

    private nint _jobHandle;
    private bool _disposed;

    public bool Ativo => _jobHandle != 0;

    public WindowsJobObjectGuard()
    {
        if (!OperatingSystem.IsWindows())
            return;

        var handle = CreateJobObjectW(0, null);
        if (handle == 0)
            return;

        var info = new JobObjectExtendedLimitInfo
        {
            BasicLimitInformation = new JobObjectBasicLimitInfo
            {
                LimitFlags = JobObjectLimitKillOnJobClose,
            },
        };

        var length = Marshal.SizeOf<JobObjectExtendedLimitInfo>();
        unsafe
        {
            if (SetInformationJobObject(handle, JobObjectExtendedLimitInformation, &info, (uint)length))
                _jobHandle = handle;
            else
                CloseHandle(handle);
        }
    }

    public bool AssociarProcesso(Process process)
    {
        if (_disposed || _jobHandle == 0 || !OperatingSystem.IsWindows())
            return false;

        try
        {
            return AssignProcessToJobObject(_jobHandle, process.Handle);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            return false;
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_jobHandle != 0 && OperatingSystem.IsWindows())
        {
            CloseHandle(_jobHandle);
            _jobHandle = 0;
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectBasicLimitInfo
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public nuint MinimumWorkingSetSize;
        public nuint MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public nuint Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IoCounters
    {
        public ulong ReadOperationCount;
        public ulong WriteOperationCount;
        public ulong OtherOperationCount;
        public ulong ReadTransferCount;
        public ulong WriteTransferCount;
        public ulong OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JobObjectExtendedLimitInfo
    {
        public JobObjectBasicLimitInfo BasicLimitInformation;
        public IoCounters IoInfo;
        public nuint ProcessMemoryLimit;
        public nuint JobMemoryLimit;
        public nuint PeakProcessMemoryUsed;
        public nuint PeakJobMemoryUsed;
    }

    [LibraryImport("kernel32.dll", EntryPoint = "CreateJobObjectW", SetLastError = true, StringMarshalling = StringMarshalling.Utf16)]
    private static partial nint CreateJobObjectW(nint lpJobAttributes, string? lpName);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static unsafe partial bool SetInformationJobObject(
        nint hJob,
        int jobObjectInfoClass,
        void* lpJobObjectInfo,
        uint cbJobObjectInfoLength);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool AssignProcessToJobObject(nint hJob, nint hProcess);

    [LibraryImport("kernel32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static partial bool CloseHandle(nint hObject);
}
