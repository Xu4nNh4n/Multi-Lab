using System.Diagnostics;

namespace RobloxMultiLab;

internal static class MemoryLimitTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Resident RAM cap is applied, read back and restored on an owned 256 MiB worker without termination", Native),
        ("RAM target rejects invalid limits and preserves original three-argument CPU behavior", Validation)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static void Validation()
    {
        foreach (int mib in new[] { -1, 1, 63, 4097 })
        {
            bool failed = false; try { new ResourceLimitOptions(10, true, 0, mib).Validate(); } catch (ArgumentOutOfRangeException) { failed = true; }
            Check(failed, "invalid RAM limit accepted");
        }
        Check(new ResourceLimitOptions(20, true, 0).WorkingSetMiB == 0 && PerformancePresets.All[0].Limits.WorkingSetMiB == 200, "default or one-click RAM profile changed incorrectly");
    }
    static void Native()
    {
        string name = "Local\\MultiLabRamTest-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-ready");
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-stop");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string arg in new[] { "--memory-fixture", name + "-ready", name + "-stop" }) start.ArgumentList.Add(arg);
        using var worker = Process.Start(start)!;
        try
        {
            Check(ready.WaitOne(10000), "RAM worker did not become ready");
            var row = new PerformanceRow(worker.Id, worker.StartTime.ToUniversalTime().Ticks, 0, 0, 0, 0);
            var memory = new ClientMemoryLimits(); var before = memory.Inspect(row, true);
            try
            {
                Check(ProcessMemoryMetrics.Read(row.Pid, row.StartTicks)?.ResidentMiB > 200, "worker did not populate enough RAM");
                memory.Apply(row, 64, true); var limited = memory.Inspect(row, true);
                Check(limited.Maximum == 64 * 1048576 && (limited.Flags & 4) != 0, "hard RAM maximum was not read back");
                Thread.Sleep(200);
                Check(ProcessMemoryMetrics.Read(row.Pid, row.StartTicks)?.ResidentMiB < 72 && !worker.HasExited, "worker did not reduce its resident RAM or was terminated");
                bool stale = false; try { memory.Apply(row with { StartTicks = row.StartTicks + 1 }, 64, true); } catch (InvalidOperationException) { stale = true; }
                Check(stale, "reused process identity accepted");
                memory.Apply(row, 0, true); Check(memory.Inspect(row, true).Same(before), "RAM undo did not restore the original policy");
                memory.Apply(row, 64, true);
                var written = memory.Inspect(row, true);
                ClientMemoryLimits.WriteFixture(row, written with { Minimum = 1024 * 1024 });
                memory.Apply(row, 0, true);
                Check(memory.Inspect(row, true).Same(before), "automatic minimum drift blocked releasing the owned RAM ceiling");
                memory.Apply(row, 64, true);
                ClientMemoryLimits.WriteFixture(row, new(1024 * 1024, 80 * 1048576, 4));
                memory.Apply(row, 0, true);
                var released = memory.Inspect(row, true);
                Check((released.Flags & 4) == 0 && released.Maximum == 80 * 1048576, "explicit unlimited request failed to release a changed ceiling or overwrote the latest range");
                ClientMemoryLimits.WriteFixture(row, before);
                ClientMemoryLimits.WriteFixture(row, new(1024 * 1024, 80 * 1048576, 4));
                using (var restartedManager = new ClientMemoryLimits())
                {
                    restartedManager.Apply(row, 0, true);
                    Check((restartedManager.Inspect(row, true).Flags & 4) == 0, "unlimited after manager restart left an existing hard cap active");
                }
                ClientMemoryLimits.WriteFixture(row, before);
                memory.Apply(row, 96, true);
            }
            finally { memory.Dispose(); }
            Check(memory.Inspect(row, true).Same(before) && !worker.HasExited, "normal disposal left the RAM maximum active or killed worker");
        }
        finally { stop.Set(); worker.WaitForExit(5000); }
    }
}
