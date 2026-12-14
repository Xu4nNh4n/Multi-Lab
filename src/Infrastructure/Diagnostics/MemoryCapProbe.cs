using System.Diagnostics;
using System.Text.Json;

namespace RobloxMultiLab;

internal static class MemoryCapProbe
{
    internal static int Run(int pid, int mib, int seconds, string path)
    {
        ClientMemoryLimits.Validate(mib);
        if (mib == 0 || seconds is < 5 or > 120) return 2;
        var row = WindowSizing.Scan().SingleOrDefault(row => row.Pid == pid) ?? throw new InvalidOperationException("Client thử đã đóng hoặc thay đổi.");
        var samples = new List<object>(); var errors = new List<string>();
        var limits = new ClientMemoryLimits(errors.Add); var original = limits.Inspect(row);
        var before = ProcessMemoryMetrics.Read(row.Pid, row.StartTicks);
        string result = "Running"; int hung = 0; var watch = Stopwatch.StartNew();
        bool restored = false; bool capVerified = false; string? apply = null;
        void Save() => File.WriteAllText(path, JsonSerializer.Serialize(new
        { Pid = pid, TargetMiB = mib, State = result, CapVerified = capVerified, Restored = restored,
            OriginalPolicy = new { MinimumBytes = (ulong)original.Minimum, MaximumBytes = (ulong)original.Maximum, original.Flags },
            Before = before, Apply = apply, Samples = samples, Errors = errors }, new JsonSerializerOptions { WriteIndented = true }));
        try
        {
            apply = limits.Apply(row, mib); var range = limits.Inspect(row);
            capVerified = (range.Flags & 4) != 0 && range.Maximum == checked((nuint)mib * 1048576);
            while (watch.Elapsed.TotalSeconds < seconds)
            {
                using var process = Process.GetProcessById(pid);
                if (process.HasExited) { result = "ClientExited"; break; }
                var reading = ProcessMemoryMetrics.Read(row.Pid, row.StartTicks);
                if (reading == null) { result = "IdentityChanged"; break; }
                bool responds = process.MainWindowHandle == IntPtr.Zero || process.Responding;
                hung = responds ? 0 : hung + 1;
                samples.Add(new { Seconds = Math.Round(watch.Elapsed.TotalSeconds, 1), reading.ResidentMiB, reading.PrivateResidentMiB, reading.CommitMiB, reading.PageFaults, Responding = responds });
                Save(); if (hung >= 3) { result = "UnresponsiveRestoring"; break; }
                Thread.Sleep(1000);
            }
            if (result == "Running") result = "Completed";
        }
        catch (Exception ex) { errors.Add(ex.GetType().Name + ": " + ex.Message); result = "Failed"; }
        finally
        {
            limits.Dispose();
            try { restored = limits.Inspect(row).Same(original); } catch (Exception ex) { errors.Add(ex.GetType().Name); }
            Save();
        }
        return result == "Completed" && capVerified && restored && errors.Count == 0 ? 0 : 1;
    }
}
