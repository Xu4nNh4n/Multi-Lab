using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RobloxMultiLab;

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
