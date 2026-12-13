using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal enum BackgroundProtocol { F13, Space, ActiveSpace, MouseMove }
internal static class BackgroundMethods
{
    static readonly BackgroundProtocol[] choices = [BackgroundProtocol.F13, BackgroundProtocol.Space, BackgroundProtocol.MouseMove];
    public static BackgroundProtocol Pick(int selection, int client) => selection <= 0 ? choices[client % choices.Length] : choices[selection - 1];
}
internal readonly record struct BackgroundState(long Foreground, int CursorX, int CursorY, uint InputStamp, bool Interactive);
internal interface IBackgroundDesktop
{
    bool Valid(ClientWindowTarget target);
    BackgroundState State { get; }
    Size ClientSize(ClientWindowTarget target);
    bool Post(ClientWindowTarget target, uint message, long value, long data);
    Task Delay(int milliseconds, CancellationToken cancellation);
}
internal sealed record BackgroundResult(bool Queued, bool FocusChanged, BackgroundState Before, BackgroundState After, string Message);

internal sealed class BackgroundAfkPulse(IBackgroundDesktop desktop)
{
    public async Task<BackgroundResult> Run(ClientWindowTarget target, BackgroundProtocol protocol, CancellationToken cancellation)
    {
        var before = desktop.State;
        if (!before.Interactive || !desktop.Valid(target) || before.Foreground == target.Window.ToInt64())
            return new(false, false, before, before, "Chưa gửi: client/desktop không sẵn sàng hoặc game đang ở trước.");
        bool queued = true, keyDown = false, active = false;
        uint key = protocol == BackgroundProtocol.F13 ? 0x7Cu : 0x20u;
        uint scan = protocol == BackgroundProtocol.F13 ? 0x64u : 0x39u;
        long down = 1u | (scan << 16), up = unchecked((int)(0xC0000001u | (scan << 16)));
        bool Post(uint message, long value, long data)
        {
            if (!desktop.Valid(target)) throw new InvalidOperationException("Client đã đổi trong lúc thử.");
            bool result = desktop.Post(target, message, value, data); queued &= result; return result;
        }
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (protocol == BackgroundProtocol.ActiveSpace)
            {
                active = true;
                Post(0x1C, 1, 0); Post(0x86, 1, 0); Post(0x6, 1, 0); Post(0x7, 0, 0);
                await desktop.Delay(80, cancellation);
            }
            if (desktop.State.Foreground == target.Window.ToInt64()) throw new InvalidOperationException("Game đã lên trước; dừng cách thử này.");
            if (protocol == BackgroundProtocol.MouseMove)
            {
                var size = desktop.ClientSize(target);
                if (size.Width < 4 || size.Height < 4) throw new InvalidOperationException("Cửa sổ đang thu nhỏ hoặc chưa có vùng nội dung.");
                int x = size.Width / 2, y = size.Height / 2;
                Post(0x200, 0, (y << 16) | x);
                await desktop.Delay(80, cancellation);
                Post(0x200, 0, (y << 16) | Math.Min(size.Width - 1, x + 1));
            }
            else
            {
                keyDown = Post(0x100, key, down);
                await desktop.Delay(80, cancellation);
            }
        }
        catch (OperationCanceledException) { queued = false; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { queued = false; }
        finally
        {
            if (desktop.Valid(target))
            {
                if (keyDown) queued &= desktop.Post(target, 0x101, key, up);
                if (active)
                {
                    desktop.Post(target, 0x8, 0, 0); desktop.Post(target, 0x6, 0, 0);
                    desktop.Post(target, 0x86, 0, 0); desktop.Post(target, 0x1C, 0, 0);
                }
            }
        }
        await desktop.Delay(250, CancellationToken.None);
        var after = desktop.State;
        bool changed = after.Foreground == target.Window.ToInt64() && after.Foreground != before.Foreground;
        return new(queued, changed, before, after, changed ? "Game đã lấy focus; đã dừng phép thử." : queued
            ? "Đã xếp thông điệp vào hàng đợi; chưa xác nhận game reset idle." : "Chưa gửi đủ thông điệp; không tự chuyển sang focus.");
    }
}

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
