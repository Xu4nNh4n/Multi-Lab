using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class WindowsBackgroundDesktop : IBackgroundDesktop
{
    [StructLayout(LayoutKind.Sequential)] struct Point { public int X, Y; }
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [DllImport("user32.dll")] static extern bool GetCursorPos(out Point point);
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput info);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out WindowSizing.Rect rect);
    [DllImport("user32.dll", SetLastError = true)] static extern bool PostMessageW(IntPtr window, uint message, IntPtr value, IntPtr data);
    readonly WindowsAfkDesktop query = new();
    public BackgroundState State
    {
        get
        {
            GetCursorPos(out var cursor); var info = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() }; GetLastInputInfo(ref info);
            return new(ClientWindows.GetForegroundWindow().ToInt64(), cursor.X, cursor.Y, info.Time, query.Input.Interactive);
        }
    }
    public bool Valid(ClientWindowTarget target)
    {
        try { ClientWindows.Validate(target); return true; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { return false; }
    }
    public Size ClientSize(ClientWindowTarget target) { GetClientRect(target.Window, out var rect); return new(rect.Right, rect.Bottom); }
    public bool Post(ClientWindowTarget target, uint message, long value, long data) => PostMessageW(target.Window, message, new IntPtr(value), new IntPtr(data));
    public Task Delay(int milliseconds, CancellationToken cancellation) => Task.Delay(milliseconds, cancellation);
}

// Out-of-context observation only: no keyboard/mouse hook, no focus or cursor changes.
internal sealed class BackgroundFocusAudit : IDisposable
{
    delegate void WinEvent(IntPtr hook, uint eventId, IntPtr window, int objectId, int child, uint thread, uint time);
    [DllImport("user32.dll")] static extern IntPtr SetWinEventHook(uint first, uint last, IntPtr module, WinEvent callback, uint process, uint thread, uint flags);
    [DllImport("user32.dll")] static extern bool UnhookWinEvent(IntPtr hook);
    readonly WinEvent callback;
    readonly Action<string> log;
    readonly HashSet<int> tracked = [];
    readonly IntPtr hook;
    uint since;
    public int GameForegroundEvents { get; private set; }
    public bool Available => hook != IntPtr.Zero;
    public BackgroundFocusAudit(Action<string> log, Action<int>? onForeground = null)
    {
        this.log = log;
        callback = (_, _, window, _, _, _, time) =>
        {
            Native.GetWindowThreadProcessId(window, out int pid);
            if (!tracked.Contains(pid) || unchecked((int)(time - since)) < 0) return;
            GameForegroundEvents++; log($"BACKGROUND_GAME_FOREGROUND pid={pid} window={window.ToInt64()} eventTick={time}");
            onForeground?.Invoke(pid);
        };
        hook = SetWinEventHook(3, 3, IntPtr.Zero, callback, 0, 0, 0);
    }
    public void Track(IEnumerable<int> pids) { tracked.Clear(); since = unchecked((uint)Environment.TickCount64); foreach (int pid in pids) tracked.Add(pid); GameForegroundEvents = 0; }
    public void Dispose() { tracked.Clear(); if (hook != IntPtr.Zero) UnhookWinEvent(hook); GC.KeepAlive(callback); }
}
