using System.Diagnostics;

namespace RobloxMultiLab;

internal static class GuardLifetimeTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Active clients prevent releasing a held guard; the last client exit permits release", KeepOwnership),
        ("Waiting for clients can still be cancelled without acquiring or releasing a guard", CancelWaiting),
        ("Manager exit hides in tray and retains its guard until all synthetic clients have exited", DeferExit),
        ("Retired guard handoff commands refuse before UI, report creation or named-object acquisition", RefuseHandoff)
    ];
    sealed class Counter : IDisposable { public int Disposals; public void Dispose() => Disposals++; }
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static void KeepOwnership()
    {
        var lease = new Counter();
        using var controller = new SessionController(_ => lease);
        controller.Arm(GuardMode.MutexOnly); controller.Tick(0);
        Check(controller.MustKeepRunning(2) && !controller.TryStop(2) && !controller.TryStop(1), "Active game permitted a guard release.");
        Check(controller.State == RunState.Holding && lease.Disposals == 0, "Refused stop changed ownership.");
        Check(controller.TryStop(0) && controller.State == RunState.Off && lease.Disposals == 1, "Last client exit did not allow a clean stop.");
    }
    static void CancelWaiting()
    {
        int acquisitions = 0;
        using var controller = new SessionController(_ => { acquisitions++; return new Counter(); });
        controller.Arm(GuardMode.MutexOnly); controller.Tick(2);
        Check(!controller.MustKeepRunning(2) && controller.TryStop(2) && controller.State == RunState.Off && acquisitions == 0, "Cancelling a pending guard affected a client.");
    }
    static void RefuseHandoff()
    {
        string report = Path.Combine(Path.GetTempPath(), "MultiLab-RetiredHandoff-" + Guid.NewGuid().ToString("N") + ".json");
        foreach (string command in new[] { "--guard-bridge", "--resume-guard" })
        {
            var info = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
            info.ArgumentList.Add(command); info.ArgumentList.Add(Guid.NewGuid().ToString("N"));
            if (command == "--guard-bridge") info.ArgumentList.Add(report);
            using var child = Process.Start(info)!;
            Check(child.WaitForExit(5000) && child.ExitCode == 2 && !File.Exists(report), "Retired helper was not refused immediately.");
        }
    }
    static void DeferExit()
    {
        int clients = 2; var lease = new Counter();
        using var controller = new SessionController(_ => lease);
        controller.Arm(GuardMode.MutexOnly); controller.Tick(0);
        using var form = new MainForm(session: controller, guardClientCount: () => clients);
        form.Show(); Application.DoEvents(); form.RequestExit(); Application.DoEvents();
        Check(!form.IsDisposed && !form.Visible && controller.State == RunState.Holding && lease.Disposals == 0, "Closing a guarded manager released ownership while clients existed.");
        clients = 0; form.RequestExit(); Application.DoEvents();
        Check(form.IsDisposed && controller.State == RunState.Off && lease.Disposals == 1, "Manager did not exit after the last client ended.");
    }
}
