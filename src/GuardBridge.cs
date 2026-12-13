using System.Diagnostics;
using System.Text.Json;

namespace RobloxMultiLab;

// Temporary handoff only: keeps the existing singleton mutex owned while the
// manager is replaced. It never opens, closes or starts a Roblox process.
internal static class GuardBridge
{
    static string Prefix(string token)
    {
        if (!Guid.TryParseExact(token, "N", out _)) throw new ArgumentException("Invalid guard handoff identity.");
        return "Local\\MultiLabGuardBridge-" + Process.GetCurrentProcess().SessionId + "-" + token;
    }
    internal static InstanceGuard Take(string token, string mutexName = "ROBLOX_singletonMutex")
    {
        string prefix = Prefix(token);
        using var held = EventWaitHandle.OpenExisting(prefix + "-held");
        using var release = EventWaitHandle.OpenExisting(prefix + "-release");
        if (!held.WaitOne(1000)) throw new InvalidOperationException("Chưa nhận được khóa phiên từ bản cũ.");
        release.Set();
        return InstanceGuard.AcquireAvailableMutex(mutexName, 3000);
    }
    internal static int Run(string token, string report, string mutexName = "ROBLOX_singletonMutex")
    {
        if (!Guid.TryParseExact(token, "N", out _)) return 2;
        string prefix = Prefix(token);
        using var held = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "-held");
        using var release = new EventWaitHandle(false, EventResetMode.ManualReset, prefix + "-release");
        void Save(string state) => File.WriteAllText(report, JsonSerializer.Serialize(new { State = state }));
        try
        {
            Save("Waiting");
            using (var guard = InstanceGuard.AcquireAvailableMutex(mutexName, 30000))
            {
                Save("Held"); held.Set();
                if (!release.WaitOne(60000)) { Save("TimedOut"); return 1; }
                // Let the new owning UI thread enter its mutex wait first.
                Thread.Sleep(200);
            }
            Save("Transferred"); return 0;
        }
        catch (Exception ex) { Save("Failed:" + ex.GetType().Name); return 1; }
    }
}
