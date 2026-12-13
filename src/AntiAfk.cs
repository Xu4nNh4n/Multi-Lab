using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RobloxMultiLab;

internal readonly record struct AfkInput(uint Stamp, uint IdleMs, bool Interactive, bool Held);
internal sealed record AfkFocus(IntPtr Window, int Pid, long StartTicks);
internal enum AfkKey : ushort { Escape = 0x1B, F13 = 0x7C }
internal enum AfkProtocol { EscapeDouble, F13, EscapeDoublePreview5s, EscapeDoublePreview10s }
internal readonly record struct AfkKeyPress(uint Stamp, bool Interrupted, bool Released = true, string Diagnostic = "");
internal sealed record AfkResult(bool Sent, bool Interrupted, bool RestoreFailed, string Message,
    long ForegroundBefore = 0, long ForegroundAfter = 0, bool WasMinimized = false, int KeysSent = 0, bool NeedsReview = false, string Diagnostic = "");
internal interface IAfkDesktop
{
    AfkInput Input { get; }
    IntPtr Foreground { get; }
    AfkFocus? CaptureFocus();
    bool Valid(ClientWindowTarget target);
    bool Alive(AfkFocus target);
    bool Minimized(ClientWindowTarget target);
    Task Show(ClientWindowTarget target);
    Task Hide(ClientWindowTarget target);
    Task<bool> Focus(IntPtr window, Func<bool> allowed);
    Task<AfkKeyPress> Press(ClientWindowTarget target, AfkKey key, uint expectedInput, CancellationToken cancellation);
    Task Delay(int milliseconds, CancellationToken cancellation);
}

internal sealed class AntiAfkPulse(IAfkDesktop desktop)
{
    public const uint IdleThresholdMs = 30_000;
    uint? ownInputStamp;
    public async Task<AfkResult> Run(ClientWindowTarget target, CancellationToken cancellation, AfkProtocol protocol = AfkProtocol.EscapeDouble, Action<string>? progress = null)
    {
        var input = desktop.Input;
        if (!input.Interactive || input.Held || (input.IdleMs < IdleThresholdMs && input.Stamp != ownInputStamp))
            return new(false, true, false, "Chờ bạn rời chuột/bàn phím ít nhất 30 giây; máy phải mở khóa.");
        if (!desktop.Valid(target)) return new(false, false, false, "Client đã đổi hoặc không còn cửa sổ.");
        var previous = desktop.CaptureFocus();
        if (previous == null) return new(false, false, false, "Không xác định được cửa sổ để trả focus; chưa gửi phím.");
        uint expected = input.Stamp;
        bool sent = false, interrupted = false, restoreFailed = false, shown = false;
        int keysSent = 0;
        var diagnostics = new List<string>();
        bool wasMinimized = desktop.Minimized(target);
        string message = "Chưa gửi phím.";
        bool Quiet()
        {
            var next = desktop.Input;
            return next.Interactive && !next.Held && next.Stamp == expected;
        }
        bool Allowed() => !cancellation.IsCancellationRequested && Quiet() && desktop.Valid(target);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (wasMinimized)
            {
                if (!Allowed()) throw new OperationCanceledException();
                await desktop.Show(target); shown = true;
                await desktop.Delay(300, cancellation);
            }
            if (!Allowed()) throw new OperationCanceledException();
            bool focused = await desktop.Focus(target.Window, Allowed);
            if (!focused) message = "Windows chưa cho chuyển focus; không gửi phím.";
            else
            {
                await desktop.Delay(120, cancellation);
                if (!Allowed() || desktop.Foreground != target.Window) throw new OperationCanceledException();
                int count = protocol == AfkProtocol.F13 ? 1 : 2;
                AfkKey key = protocol == AfkProtocol.F13 ? AfkKey.F13 : AfkKey.Escape;
                for (int i = 0; i < count; i++)
                {
                    if (!Allowed() || desktop.Foreground != target.Window) throw new OperationCanceledException();
                    var press = await desktop.Press(target, key, expected, cancellation);
                    diagnostics.Add($"key{i + 1}[{press.Diagnostic}]");
                    expected = press.Stamp; keysSent++;
                    ownInputStamp = press.Interrupted ? null : expected;
                    if (!press.Released) throw new InvalidOperationException("Windows chưa thả được phím; đã dừng anti-AFK.");
                    if (press.Interrupted) throw new OperationCanceledException();
                    if (i + 1 < count)
                    {
                        int gap = protocol switch { AfkProtocol.EscapeDoublePreview5s => 5000, AfkProtocol.EscapeDoublePreview10s => 10000, _ => 400 };
                        for (int remaining = gap; remaining > 0;)
                        {
                            if (!Allowed() || desktop.Foreground != target.Window) throw new OperationCanceledException();
                            progress?.Invoke($"Đã gửi ESC lần 1 · còn {remaining / 1000.0:0.#} giây tới ESC lần 2. Giữ máy rảnh.");
                            int step = Math.Min(1000, remaining);
                            await desktop.Delay(step, cancellation); remaining -= step;
                        }
                    }
                    else if (key == AfkKey.Escape) progress?.Invoke("Đã gửi ESC lần 2 · đang trả focus.");
                }
                sent = keysSent == count;
                await desktop.Delay(80, cancellation);
                if (!Quiet() || desktop.Foreground != target.Window) interrupted = true;
                message = protocol != AfkProtocol.F13
                    ? "Đã gửi ESC ×2; chưa xác nhận menu đóng hoặc chống AFK. Cần thử quá 20 phút."
                    : "Đã gửi F13; cần theo dõi game quá 20 phút để xác nhận chống AFK.";
            }
        }
        catch (OperationCanceledException) { interrupted = true; message = "Đã nhường thao tác cho bạn; dừng lượt này."; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { restoreFailed = true; message = "Chưa hoàn tất lượt gửi phím: " + ex.Message; }
        finally
        {
            // Human input wins: never pull focus away from a window the user just selected.
            if (!Quiet()) interrupted = true;
            if (!interrupted)
            {
                try
                {
                    IntPtr foreground = desktop.Foreground;
                    if (foreground == target.Window && previous.Window != target.Window)
                    {
                        if (!desktop.Alive(previous) || !await desktop.Focus(previous.Window, Quiet)) restoreFailed = true;
                    }
                    else if (foreground != previous.Window && foreground != target.Window)
                        interrupted = true;
                    if (!interrupted && !restoreFailed && shown && Quiet() && desktop.Valid(target)) await desktop.Hide(target);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
                { restoreFailed = true; message = "Chưa khôi phục được cửa sổ sau lượt thử: " + ex.Message; }
            }
        }
        if (restoreFailed) message = "Chưa trả được focus/trạng thái cửa sổ. Anti-AFK đã tạm dừng để bạn kiểm tra.";
        else if (interrupted) message = "Bạn đã thao tác; không tự kéo focus hoặc thu cửa sổ lại.";
        bool review = protocol != AfkProtocol.F13 && keysSent == 1;
        if (review) message = "Chỉ gửi được ESC đầu tiên. Client đã tạm dừng riêng; kiểm tra và tự đóng menu trước khi Tiếp tục.";
        if (interrupted) ownInputStamp = null;
        return new(sent, interrupted, restoreFailed, message, previous.Window.ToInt64(), desktop.Foreground.ToInt64(), wasMinimized, keysSent, review, string.Join(';', diagnostics));
    }
}

internal sealed class WindowsAfkDesktop : IAfkDesktop, IAfkKeyboard
{
    [StructLayout(LayoutKind.Sequential)] struct LastInput { public uint Size, Time; }
    [StructLayout(LayoutKind.Sequential)] struct Keyboard { public ushort Key, Scan; public uint Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Sequential)] struct Mouse { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit)] struct InputUnion
    { [FieldOffset(0)] public Keyboard Keyboard; [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)] struct InputRecord { public uint Type; public InputUnion Data; }
    [DllImport("user32.dll")] static extern bool GetLastInputInfo(ref LastInput input);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint count, InputRecord[] inputs, int size);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("kernel32.dll")] static extern uint GetCurrentThreadId();
    [DllImport("user32.dll")] static extern bool AttachThreadInput(uint from, uint to, bool attach);
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] static extern bool IsHungAppWindow(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr handle, int index, StringBuilder info, int bytes, out int needed);

    static bool Interactive()
    {
        IntPtr desktop = OpenInputDesktop(0, false, 1);
        if (desktop == IntPtr.Zero) return false;
        try
        {
            var name = new StringBuilder(128);
            return GetUserObjectInformation(desktop, 2, name, name.Capacity * 2, out _) && name.ToString().Equals("Default", StringComparison.OrdinalIgnoreCase);
        }
        finally { CloseDesktop(desktop); }
    }
    public AfkInput Input
    {
        get
        {
            var last = new LastInput { Size = (uint)Marshal.SizeOf<LastInput>() };
            if (!GetLastInputInfo(ref last)) return new(0, 0, false, true);
            bool held = new[] { 1, 2, 4, 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(key => (GetAsyncKeyState(key) & 0x8000) != 0);
            return new(last.Time, unchecked((uint)Environment.TickCount64 - last.Time), Interactive(), held);
        }
    }
    public IntPtr Foreground => ClientWindows.GetForegroundWindow();
    public AfkFocus? CaptureFocus()
    {
        var window = Foreground;
        if (window == IntPtr.Zero || !IsWindow(window)) return null;
        Native.GetWindowThreadProcessId(window, out int pid);
        try { using var process = Process.GetProcessById(pid); return new(window, pid, process.StartTime.ToUniversalTime().Ticks); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { return null; }
    }
    public bool Alive(AfkFocus target)
    {
        if (!IsWindow(target.Window)) return false;
        Native.GetWindowThreadProcessId(target.Window, out int pid);
        if (pid != target.Pid) return false;
        try { using var process = Process.GetProcessById(pid); return process.StartTime.ToUniversalTime().Ticks == target.StartTicks; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { return false; }
    }
    public bool Valid(ClientWindowTarget target)
    {
        try { ClientWindows.Validate(target); return Native.IsWindowVisible(target.Window) && !IsHungAppWindow(target.Window); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { return false; }
    }
    public bool Minimized(ClientWindowTarget target) => ClientWindows.IsIconic(target.Window);
    public Task Show(ClientWindowTarget target) => ClientWindows.Apply(target, ClientWindowAction.Restore);
    public Task Hide(ClientWindowTarget target) => ClientWindows.Apply(target, ClientWindowAction.Minimize);
    public async Task<bool> Focus(IntPtr window, Func<bool> allowed)
    {
        if (!allowed() || !IsWindow(window)) return false;
        if (Foreground == window) return true;
        SetForegroundWindow(window);
        for (int i = 0; i < 10; i++)
        {
            if (!allowed()) return false;
            if (Foreground == window) return true;
            await Task.Delay(10);
        }
        if (!allowed()) return false;
        uint mine = GetCurrentThreadId(), other = Native.GetWindowThreadProcessId(Foreground, out _);
        bool attached = other != 0 && mine != other && AttachThreadInput(mine, other, true);
        try { if (allowed()) SetForegroundWindow(window); }
        finally { if (attached) AttachThreadInput(mine, other, false); }
        for (int i = 0; i < 30; i++)
        {
            if (!allowed()) return false;
            if (Foreground == window) return true;
            await Task.Delay(10);
        }
        return false;
    }
    public Task<AfkKeyPress> Press(ClientWindowTarget target, AfkKey key, uint expectedInput, CancellationToken cancellation)
        => new HeldAfkKey(this).Run(target, key, expectedInput, cancellation);
    uint IAfkKeyboard.Stamp => unchecked((uint)Environment.TickCount64);
    bool IAfkKeyboard.Send(AfkKey key, bool down, uint stamp)
    {
        var input = new InputRecord { Type = 1, Data = new() { Keyboard = new() { Key = (ushort)key, Scan = key == AfkKey.Escape ? (ushort)1 : (ushort)0x64, Flags = down ? 0u : 2u, Time = stamp } } };
        return SendInput(1, [input], Marshal.SizeOf<InputRecord>()) == 1;
    }
    public Task Delay(int milliseconds, CancellationToken cancellation) => Task.Delay(milliseconds, cancellation);
}
