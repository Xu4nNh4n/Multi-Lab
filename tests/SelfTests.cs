using System.Diagnostics;

namespace RobloxMultiLab;

internal static class SelfTests
{
    sealed class Counter : IDisposable { public int Disposals; public void Dispose() { Disposals++; } }
    static void Check(bool ok, string reason) { if (!ok) throw new Exception(reason); }
    static string Name() => "MultiLab-CSharp-Test-" + Guid.NewGuid().ToString("N");

    public static int Run(string report)
    {
        var results = new List<string>();
        var tests = new (string Name, Action Run)[]
        {
            ("Wait for all clients, acquire once, cancel without touching client", Gate),
            ("Acquisition failure is visible and is not retried automatically", Failure),
            ("Mutex owned by the acquiring thread, collision refused, release clean", MutexOwnership),
            ("Event is manual-reset and starts nonsignaled", Pair),
            ("Rollback Event when Mutex already exists", Rollback),
            ("Mutex-only never touches Event name, including wrong-type collision", MutexOnly),
            ("Reject wrong Event object type without leaking handles", WrongType),
            ("Track two self-authored workers and observe both exiting", Workers),
            ("Live guard owns an available existing mutex and releases only its ownership", LiveAvailable),
            ("Live guard refuses another owner immediately and never retries automatically", LiveBusy)
        };
        int failures = 0;
        var all = tests.Concat(GameInputTests.All).Concat(PerformanceTests.All).Concat(GameLibraryTests.All).Concat(NativeClientTests.All).Concat(GuestSessionTests.All).Concat(WindowUiTests.All).Concat(AntiAfkTests.All).Concat(BackgroundAfkTests.All).Concat(AfkIntegrationTests.All).Concat(ResourceLimitTests.All).Concat(NetworkTests.All).Concat(MemoryLimitTests.All).Concat(GuardLifetimeTests.All).Concat(NativeVaultTests.All).Concat(AppearanceTests.All).Concat(RenderingTests.All).ToArray();
        all = all.Concat(EscAfkTests.All).Concat(AutoClickTests.All).Concat(CookieImportTests.All).Concat(CookieVaultTests.All).Concat(AccountWorkflowTests.All).Concat(ClientStartupTests.All).Concat(ClientClosingTests.All).ToArray();
        foreach (var test in all)
        {
            try { test.Run(); results.Add("PASS " + test.Name); }
            catch (Exception ex) { failures++; results.Add("FAIL " + test.Name + " " + ex); }
        }
        results.Add($"Total {all.Length}, passed {all.Length - failures}, failed {failures}");
        results.Add("Simulation only. No Roblox launched, stopped, modified or authenticated.");
        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
        File.WriteAllLines(report, results);
        return failures == 0 ? 0 : 1;
    }

    static void Gate()
    {
        int calls = 0; var disposable = new Counter();
        using var session = new SessionController(_ => { calls++; return disposable; });
        session.Arm(GuardMode.MutexOnly); session.Tick(2); session.Tick(1);
        Check(calls == 0 && session.State == RunState.Waiting, "must not acquire while clients exist");
        session.Tick(0); session.Tick(0);
        Check(calls == 1 && session.State == RunState.Holding, "acquire exactly once");
        session.Stop(); Check(disposable.Disposals == 1, "must release once");
        session.Arm(GuardMode.MutexOnly); session.Stop(); session.Tick(0);
        Check(calls == 1 && session.State == RunState.Off, "cancel must persist");
    }
    static void LiveAvailable()
    {
        string name = Name(); using var existing = new Mutex(false, name);
        using (var held = InstanceGuard.AcquireAvailableMutex(name))
        {
            Check(held.Source == "ExistingAvailable", "must reuse the existing available object");
            bool otherAcquired = true;
            var thread = new Thread(() => { using var other = Mutex.OpenExisting(name); otherAcquired = other.WaitOne(0); if (otherAcquired) other.ReleaseMutex(); });
            thread.Start(); Check(thread.Join(2000) && !otherAcquired, "other thread must not acquire owned mutex");
        }
        Check(existing.WaitOne(0), "ownership must be released cleanly"); existing.ReleaseMutex();
    }
    static void LiveBusy()
    {
        string name = Name(); using var ready = new ManualResetEventSlim(); using var release = new ManualResetEventSlim();
        var thread = new Thread(() => { using var other = new Mutex(true, name); ready.Set(); release.Wait(); other.ReleaseMutex(); });
        thread.Start();
        try
        {
            Check(ready.Wait(2000), "synthetic owner must be ready");
            int attempts = 0;
            using var session = new SessionController(_ => throw new Exception("cold path must not be used"), () => { attempts++; return InstanceGuard.AcquireAvailableMutex(name); });
            session.TryHoldLive(); session.Tick(1); session.Tick(0);
            Check(attempts == 1 && session.State == RunState.Error, "busy ownership must be refused once, with no retry on snapshots");
        }
        finally { release.Set(); Check(thread.Join(2000), "synthetic owner must exit cleanly"); }
    }
    static void Failure()
    {
        int calls = 0;
        using var session = new SessionController(_ => { calls++; throw new InvalidOperationException("occupied"); });
        session.Arm(GuardMode.MutexOnly); session.Tick(0); session.Tick(0);
        Check(calls == 1 && session.State == RunState.Error && session.Error == "occupied", "failed acquire must not silently loop");
    }
    static void MutexOwnership()
    {
        string m = Name();
        using (var guard = InstanceGuard.Acquire(GuardMode.MutexOnly, m, Name()))
        {
            bool obtained = false;
            var thread = new Thread(() => { using var mutex = Mutex.OpenExisting(m); obtained = mutex.WaitOne(0); if (obtained) mutex.ReleaseMutex(); });
            thread.Start(); thread.Join(); Check(!obtained, "another thread must not acquire");
            bool refused = false;
            try { using var collision = InstanceGuard.Acquire(GuardMode.MutexOnly, m, Name()); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused, "must refuse preexisting name");
        }
        using var released = InstanceGuard.Acquire(GuardMode.MutexOnly, m, Name());
    }
    static void Pair()
    {
        string e = Name();
        using var guard = InstanceGuard.Acquire(GuardMode.MutexAndEvent, Name(), e);
        using var signal = EventWaitHandle.OpenExisting(e);
        Check(!signal.WaitOne(0), "Event must start nonsignaled");
        signal.Set(); Check(signal.WaitOne(0) && signal.WaitOne(0), "Event must be manual-reset");
        signal.Reset(); Check(!signal.WaitOne(0), "Reset must clear signal");
    }
    static void Rollback()
    {
        string m = Name(), e = Name();
        using var taken = new Mutex(false, m);
        bool failed = false;
        try { using var guard = InstanceGuard.Acquire(GuardMode.MutexAndEvent, m, e); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed, "expected collision");
        bool exists = EventWaitHandle.TryOpenExisting(e, out var signal); signal?.Dispose();
        Check(!exists, "Event must be rolled back");
    }
    static void MutexOnly()
    {
        string m = Name(), e = Name();
        using (var wrongType = new Mutex(false, e))
        using (var guard = InstanceGuard.Acquire(GuardMode.MutexOnly, m, e))
        { Check(true, "wrong type at Event name is irrelevant"); }
        bool exists = EventWaitHandle.TryOpenExisting(e, out var signal); signal?.Dispose();
        Check(!exists, "must not create Event");
    }
    static void WrongType()
    {
        string m = Name(), e = Name(); bool failed = false;
        using (var wrongType = new Mutex(false, e))
        {
            try { using var guard = InstanceGuard.Acquire(GuardMode.MutexAndEvent, m, e); }
            catch (WaitHandleCannotBeOpenedException) { failed = true; }
        }
        Check(failed, "Event creation should reject a Mutex with same name");
        using var next = InstanceGuard.Acquire(GuardMode.MutexAndEvent, m, e);
    }
    static void Workers()
    {
        string n1 = Name(), n2 = Name();
        using var ready1 = new EventWaitHandle(false, EventResetMode.ManualReset, n1);
        using var ready2 = new EventWaitHandle(false, EventResetMode.ManualReset, n2);
        ProcessStartInfo Start(string name)
        {
            var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            start.ArgumentList.Add("--fixture"); start.ArgumentList.Add(name); return start;
        }
        using var first = Process.Start(Start(n1))!;
        using var second = Process.Start(Start(n2))!;
        // Workers always exit on their own after 2.5 seconds, even if an assertion fails.
        Check(ready1.WaitOne(5000) && ready2.WaitOne(5000), "fixtures not ready");
        var log = new List<string>();
        using var monitor = new ClientMonitor(log.Add);
        var rows = monitor.Scan([first.Id, second.Id]);
        Check(rows.Count == 2 && rows.All(r => !r.WindowVisible), "two workers, no game windows");
        Check(first.WaitForExit(6000) && second.WaitForExit(6000), "fixtures must exit by themselves");
        Check(monitor.Scan([]).Count == 0, "exited workers must disappear");
        Check(log.Count(line => line.StartsWith("EXIT") && line.EndsWith("0x00000000")) == 2, "must read both exit codes");
    }
}
