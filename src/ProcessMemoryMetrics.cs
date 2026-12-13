using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RobloxMultiLab;

internal sealed record ProcessMemoryReading(double ResidentMiB, double? PrivateResidentMiB, double CommitMiB, uint PageFaults = 0);

internal static class ProcessMemoryMetrics
{
    [StructLayout(LayoutKind.Sequential)] struct Counters
    {
        public uint Size, PageFaults;
        public nuint PeakWorkingSet, WorkingSet, PeakPagedPool, PagedPool, PeakNonPagedPool, NonPagedPool;
        public nuint Pagefile, PeakPagefile, PrivateUsage, PrivateWorkingSet;
        public ulong SharedCommit;
    }
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool K32GetProcessMemoryInfo(SafeProcessHandle process, ref Counters counters, uint size);

    public static ProcessMemoryReading? Read(int pid, long startTicks)
    {
        // Query only. No trimming, process write rights, or limits.
        using var process = OpenProcess(0x1000, false, pid);
        if (process.IsInvalid || !GetProcessTimes(process, out long created, out _, out _, out _) ||
            DateTime.FromFileTimeUtc(created).Ticks != startTicks) return null;
        uint extendedSize = (uint)Marshal.SizeOf<Counters>();
        var counters = new Counters { Size = extendedSize };
        bool extended = K32GetProcessMemoryInfo(process, ref counters, extendedSize);
        if (!extended)
        {
            uint basicSize = (uint)(8 + 9 * IntPtr.Size); // PROCESS_MEMORY_COUNTERS_EX
            counters = new Counters { Size = basicSize };
            if (!K32GetProcessMemoryInfo(process, ref counters, basicSize)) return null;
        }
        return new((double)counters.WorkingSet / 1048576d,
            extended ? (double)counters.PrivateWorkingSet / 1048576d : null,
            (double)counters.PrivateUsage / 1048576d, counters.PageFaults);
    }
}
