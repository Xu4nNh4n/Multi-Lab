using System.Diagnostics;

namespace RobloxMultiLab;

internal enum AppPage { Main, Afk, BackgroundAfk, Resources, Accounts, Settings, AutoClick }

// Local signals only navigate the app. They never start input, authenticate,
// or change the Roblox guard. Only a checkbox + explicit Start can enable AFK.
internal sealed class AppActivation : IDisposable
{
    internal static string InstanceName => "Local\\MultiLabMain-" + Process.GetCurrentProcess().SessionId;
    readonly List<EventWaitHandle> signals = [];
    readonly List<RegisteredWaitHandle> waits = [];
    volatile bool disposed;
    public AppActivation(Form form, Action<AppPage> activate, string? name = null)
    {
        try
        {
            foreach (var page in Enum.GetValues<AppPage>())
            {
                var signal = new EventWaitHandle(false, EventResetMode.AutoReset, (name ?? InstanceName) + "-" + page);
                signals.Add(signal);
                form.Shown += (_, _) =>
                {
                    if (disposed) return;
                    waits.Add(ThreadPool.RegisterWaitForSingleObject(signal, (_, _) =>
                    {
                        try
                        {
                            if (!disposed && !form.IsDisposed && form.IsHandleCreated)
                                form.BeginInvoke(() => { if (!disposed && !form.IsDisposed) activate(page); });
                        }
                        catch (InvalidOperationException) { }
                    }, null, Timeout.Infinite, false));
                };
            }
        }
        catch { Dispose(); throw; }
    }
    internal static bool Signal(AppPage page, string? name = null, int attempts = 40)
    {
        for (int i = 0; i < attempts; i++)
        {
            try
            {
                if (EventWaitHandle.TryOpenExisting((name ?? InstanceName) + "-" + page, out var handle))
                { using (handle) return handle.Set(); }
            }
            catch (UnauthorizedAccessException) { return false; }
            if (i + 1 < attempts) Thread.Sleep(50);
        }
        return false;
    }
    public void Dispose()
    {
        disposed = true;
        foreach (var wait in waits) wait.Unregister(null);
        foreach (var signal in signals) signal.Dispose();
        waits.Clear(); signals.Clear();
    }
}
