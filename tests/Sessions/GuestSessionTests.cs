namespace RobloxMultiLab;

internal static class GuestSessionTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Event-name guard blocks Event creation without acquiring the legacy mutex", EventName),
        ("Event-name guard refuses an existing real Event without signalling or closing it", ExistingEvent),
        ("Shared login protection denies read, write and truncation and preserves both existing files", Preserve),
        ("Partial login locking rolls back; missing placeholders disappear without deleting existing files", Rollback),
        ("Guest launch requires the guard, rolls back failure, and retains protection while clients exist", Lifecycle)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static string Name() => "Local\\MultiLab-Guest-Test-" + Guid.NewGuid().ToString("N");
    static void EventName()
    {
        string mutex = Name(), name = Name();
        using (var guard = InstanceGuard.Acquire(GuardMode.EventNameMutex, mutex, name))
        {
            Check(!Mutex.TryOpenExisting(mutex, out _), "Legacy mutex name was touched.");
            bool refused = false;
            try { using var wrong = new EventWaitHandle(false, EventResetMode.AutoReset, name); }
            catch (WaitHandleCannotBeOpenedException) { refused = true; }
            Check(refused, "Event could be created over the guard.");
        }
        using var restored = new EventWaitHandle(false, EventResetMode.AutoReset, name, out bool created);
        Check(created, "Guard leaked its Event-name reservation.");
    }
    static void ExistingEvent()
    {
        string name = Name(); using var original = new EventWaitHandle(false, EventResetMode.ManualReset, name);
        bool refused = false;
        try { using var guard = InstanceGuard.Acquire(GuardMode.EventNameMutex, Name(), name); }
        catch (WaitHandleCannotBeOpenedException) { refused = true; }
        Check(refused && !original.WaitOne(0), "Existing Event was changed.");
        original.Set(); Check(original.WaitOne(0), "Existing Event was closed.");
    }
    static void WithRoot(Action<string> run)
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-Guest-Test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { run(root); } finally { Directory.Delete(root, true); }
    }
    static void ExpectLocked(string path, FileMode mode, FileAccess access)
    {
        bool denied = false;
        try { using var attempt = new FileStream(path, mode, access, FileShare.ReadWrite); }
        catch (IOException) { denied = true; }
        Check(denied, "Another opener reached protected storage.");
    }
    static void Preserve() => WithRoot(root =>
    {
        string[] paths = [Path.Combine(root, "RobloxCookies.dat"), Path.Combine(root, "appStorage.json")];
        byte[] original = [7, 11, 19, 23, 37];
        foreach (string path in paths) File.WriteAllBytes(path, original);
        using (SharedLoginProtection.Acquire(root))
            foreach (string path in paths)
            {
                ExpectLocked(path, FileMode.Open, FileAccess.Read);
                ExpectLocked(path, FileMode.Open, FileAccess.Write);
                ExpectLocked(path, FileMode.Create, FileAccess.Write);
            }
        Check(paths.All(p => File.ReadAllBytes(p).SequenceEqual(original)), "Existing storage changed.");
    });
    static void Rollback() => WithRoot(root =>
    {
        string first = Path.Combine(root, "RobloxCookies.dat"), second = Path.Combine(root, "appStorage.json");
        File.WriteAllText(first, "synthetic-session"); File.WriteAllText(second, "synthetic-settings");
        using (var busy = new FileStream(second, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            bool refused = false;
            try { using var protection = SharedLoginProtection.Acquire(root); } catch (IOException) { refused = true; }
            Check(refused && File.ReadAllText(first) == "synthetic-session", "Partial lock leaked or changed the first file.");
        }
        File.Delete(second);
        using (SharedLoginProtection.Acquire(root)) { Check(File.Exists(second), "Missing placeholder was not created."); }
        Check(!File.Exists(second) && File.ReadAllText(first) == "synthetic-session", "Placeholder cleanup removed existing storage.");
    });
    static void Lifecycle() => WithRoot(root =>
    {
        using var session = new GuestClientSession(emptyGraceMilliseconds: 0); int starts = 0, acquisitions = 0;
        SharedLoginProtection Acquire() { acquisitions++; return SharedLoginProtection.Acquire(root); }
        bool refused = false;
        try { session.Open(() => RunState.Off, Acquire, _ => ++starts); } catch (AccountException) { refused = true; }
        Check(refused && acquisitions == 0 && starts == 0, "Guest launch touched storage before guard check.");
        try { session.Open(() => RunState.Holding, Acquire, _ => throw new IOException("synthetic failure")); } catch (IOException) { }
        Check(!session.Active && !Directory.EnumerateFiles(root).Any(), "Failed launch leaked fresh locks.");
        Check(session.Open(() => RunState.Holding, Acquire, _ => ++starts) == 1, "Synthetic launch failed.");
        session.ReleaseWhenEmpty(2); session.ReleaseWhenEmpty(1); Check(session.Active, "Locks released while another client remained.");
        session.Open(() => RunState.Holding, Acquire, _ => ++starts);
        Check(acquisitions == 2 && starts == 2, "Second guest reacquired rather than retaining protection.");
        session.ReleaseWhenEmpty(0); Check(!session.Active && !Directory.EnumerateFiles(root).Any(), "Empty session retained placeholders.");
    });
}
