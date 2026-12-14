using System.Diagnostics;

namespace RobloxMultiLab;

internal static class ClientClosingTests
{
    internal static (string Name, Action Run)[] All =>
    [
        ("Force close rejects a stale identity, non-Roblox image and the manager itself without terminating anything", Identity),
        ("Force close terminates exactly its own windowless worker and preserves another worker", OneWorker),
        ("Force close of a captured group terminates those workers and leaves an unselected worker alive", Group),
        ("Force close honours cancellation before termination and exposes its menu without a window", CancelAndCard)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    sealed class Worker : IDisposable
    {
        readonly EventWaitHandle ready;
        readonly EventWaitHandle stop;
        internal readonly Process Process;
        internal ClientProcessTarget Target => new(Process.Id, Process.StartTime.ToUniversalTime().Ticks);
        internal Worker()
        {
            string readyName = "Local\\MultiLab-Close-Ready-" + Guid.NewGuid().ToString("N");
            string stopName = "Local\\MultiLab-Close-Stop-" + Guid.NewGuid().ToString("N");
            ready = new(false, EventResetMode.ManualReset, readyName);
            stop = new(false, EventResetMode.ManualReset, stopName);
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            info.ArgumentList.Add("--limit-fixture"); info.ArgumentList.Add(readyName); info.ArgumentList.Add(stopName);
            Process = System.Diagnostics.Process.Start(info) ?? throw new Exception("Could not start own fixture");
            if (!ready.WaitOne(5000)) { Dispose(); throw new Exception("Own close worker did not become ready"); }
        }
        public void Dispose()
        {
            stop.Set(); Process.WaitForExit(5000); Process.Dispose(); ready.Dispose(); stop.Dispose();
        }
    }
    static bool OwnWorker(string path) => string.Equals(Path.GetFullPath(path), Path.GetFullPath(Environment.ProcessPath!), StringComparison.OrdinalIgnoreCase);
    static ClientCloseResult Terminate(ClientProcessTarget target, CancellationToken token = default) =>
        Task.Run(() => ClientClosing.CloseChecked(target, OwnWorker, token)).GetAwaiter().GetResult();
    static void Refused(Action action)
    { bool refused = false; try { action(); } catch (InvalidOperationException) { refused = true; } Check(refused, "Expected a refusal before termination"); }
    static void Identity()
    {
        using var worker = new Worker();
        Refused(() => Terminate(worker.Target with { StartTicks = worker.Target.StartTicks + 1 }));
        Refused(() => Task.Run(() => ClientClosing.Close(worker.Target)).GetAwaiter().GetResult());
        using var own = Process.GetCurrentProcess();
        Refused(() => Terminate(new(own.Id, own.StartTime.ToUniversalTime().Ticks)));
        Check(!worker.Process.HasExited, "identity checks terminated an unapproved worker");
    }
    static void OneWorker()
    {
        using var first = new Worker(); using var other = new Worker();
        Check(first.Process.MainWindowHandle == IntPtr.Zero, "fixture must not depend on a window");
        var result = Terminate(first.Target);
        Check(result.ProcessExited && first.Process.WaitForExit(1000) && !other.Process.HasExited, "terminate only selected process, preserve the other process");
    }
    static void Group()
    {
        using var first = new Worker(); using var second = new Worker(); using var other = new Worker();
        var snapshot = new[] { first.Target, second.Target };
        foreach (var target in snapshot) Check(Terminate(target).ProcessExited, "captured process did not exit");
        Check(first.Process.HasExited && second.Process.HasExited && !other.Process.HasExited, "no process-name sweep or unselected termination");
    }
    static void CancelAndCard()
    {
        using var worker = new Worker(); using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        try { Terminate(worker.Target, cancellation.Token); throw new Exception("Expected cancellation"); }
        catch (OperationCanceledException) { }
        Check(!worker.Process.HasExited, "cancelled action killed its target");
        using var card = new ClientCard(new(worker.Process.Id, "synthetic", false, "synthetic"), false);
        var target = worker.Target;
        card.UpdateRow(card.Row, new PerformanceRow(target.Pid, target.StartTicks, 0, 0, 0, 0, 0));
        Check(card.Target == null && card.ProcessTarget == target, "process identity retained without a window");
        Check(card.Controls.OfType<Button>().Single(b => b.AccessibleName == "Thao tác client").Enabled, "close menu remains accessible for a windowless client");
    }
}
