using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class CpuUsageTracker
{
    readonly Dictionary<(int Pid, long Start), (long Time, double Cpu)> samples = [];
    [DllImport("kernel32.dll")] static extern uint GetActiveProcessorCount(ushort group);
    public double? Read(PerformanceRow row)
    {
        try
        {
            using var process = Process.GetProcessById(row.Pid);
            if (process.StartTime.ToUniversalTime().Ticks != row.StartTicks) return null;
            long now = Stopwatch.GetTimestamp(); double cpu = process.TotalProcessorTime.TotalSeconds;
            var key = (row.Pid, row.StartTicks);
            bool known = samples.TryGetValue(key, out var previous); samples[key] = (now, cpu);
            if (!known || now <= previous.Time) return null;
            double elapsed = (double)(now - previous.Time) / Stopwatch.Frequency;
            return Math.Clamp((cpu - previous.Cpu) / elapsed / Math.Max(1u, GetActiveProcessorCount(0xffff)) * 100, 0, 100);
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { return null; }
    }
    public void Keep(IEnumerable<PerformanceRow> rows)
    {
        var live = rows.Select(r => (r.Pid, r.StartTicks)).ToHashSet();
        foreach (var key in samples.Keys.Where(k => !live.Contains(k)).ToArray()) samples.Remove(key);
    }
}
