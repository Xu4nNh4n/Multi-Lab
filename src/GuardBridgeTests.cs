namespace RobloxMultiLab;

internal static class GuardBridgeTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Guard handoff transfers ownership across own threads without starting or stopping a client", Transfer),
        ("Guard handoff rejects malformed identity before opening a named object", Identity)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static void Identity()
    {
        Check(GuardBridge.Run("invalid", "unused") == 2, "invalid bridge identity accepted");
        bool refused = false; try { GuardBridge.Take("invalid"); } catch (ArgumentException) { refused = true; }
        Check(refused, "invalid takeover identity accepted");
    }
    static void Transfer()
    {
        string token = Guid.NewGuid().ToString("N"), mutex = "Local\\MultiLabBridgeTest-" + token;
        string path = Path.Combine(Path.GetTempPath(), "MultiLabBridge-" + token + ".json");
        using var original = new Mutex(true, mutex);
        int result = -1;
        var thread = new Thread(() => result = GuardBridge.Run(token, path, mutex)) { IsBackground = true };
        thread.Start();
        try
        {
            var watch = System.Diagnostics.Stopwatch.StartNew();
            while (!File.Exists(path) && watch.ElapsedMilliseconds < 2000) Thread.Sleep(10);
            Check(File.Exists(path), "bridge did not queue for ownership");
            original.ReleaseMutex();
            // Take waits on the held event. Polling ReadAllText here could open
            // the report without write sharing while the bridge writes Held,
            // causing the reporter itself to fail and dispose both events.
            using var taken = GuardBridge.Take(token, mutex);
            Check(thread.Join(3000) && result == 0, "bridge did not terminate after handoff");
            bool acquired = true;
            var observer = new Thread(() => { using var other = Mutex.OpenExisting(mutex); acquired = other.WaitOne(0); if (acquired) other.ReleaseMutex(); });
            observer.Start(); Check(observer.Join(1000) && !acquired, "new manager did not hold ownership");
        }
        finally
        {
            if (File.Exists(path)) File.Delete(path);
        }
    }
}
