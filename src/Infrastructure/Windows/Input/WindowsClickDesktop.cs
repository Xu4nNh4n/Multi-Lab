using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed class WindowsClickDesktop : IClickDesktop, IClickMouse
{
    [StructLayout(LayoutKind.Sequential)] struct Mouse { public int X, Y; public uint Data, Flags, Time; public nuint Extra; }
    [StructLayout(LayoutKind.Explicit)] struct Union { [FieldOffset(0)] public Mouse Mouse; }
    [StructLayout(LayoutKind.Sequential)] struct Input { public uint Type; public Union Data; }
    [DllImport("user32.dll", SetLastError = true)] static extern uint SendInput(uint n, Input[] input, int size);
    [DllImport("user32.dll")] static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] static extern IntPtr OpenInputDesktop(uint flags, bool inherit, uint access);
    [DllImport("user32.dll")] static extern bool CloseDesktop(IntPtr desktop);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern bool GetUserObjectInformation(IntPtr desktop, int index, StringBuilder info, int size, out int needed);
    public Rectangle[] Screens => ClickScreenGeometry.Screens();
    public bool Ready
    {
        get
        {
            if (new[] { 1, 2, 4, 0x10, 0x11, 0x12, 0x5B, 0x5C }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0)) return false;
            var d = OpenInputDesktop(0, false, 1); if (d == IntPtr.Zero) return false;
            try { var name = new StringBuilder(128); return GetUserObjectInformation(d, 2, name, 256, out _) && name.ToString() == "Default"; }
            finally { CloseDesktop(d); }
        }
    }
    public Task Click(ClickPoint point, ClickButton button, CancellationToken token)
        => HeldMouseClick.Run(this, new(point.X, point.Y), Screens.Aggregate(Rectangle.Union), button, token);
    public bool Send(int x, int y, uint flags)
        => SendInput(1, [new() { Type = 0, Data = new() { Mouse = new() { X = x, Y = y, Flags = flags } } }], Marshal.SizeOf<Input>()) == 1;
    public Task Delay(int ms, CancellationToken token) => Task.Delay(ms, token);
}
// Coordinates saved by the picker and SendInput both use physical desktop pixels,
// even if the WinForms window itself is scaled on a monitor with another DPI.
internal static class ClickScreenGeometry
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    delegate bool MonitorCallback(IntPtr monitor, IntPtr dc, ref Rect bounds, IntPtr data);
    [DllImport("user32.dll", SetLastError = true)] static extern bool EnumDisplayMonitors(IntPtr dc, IntPtr clip, MonitorCallback callback, IntPtr data);
    [DllImport("user32.dll")] static extern IntPtr SetThreadDpiAwarenessContext(IntPtr context);
    [DllImport("user32.dll", SetLastError = true)] static extern bool GetPhysicalCursorPos(out Point point);
    internal static Point CursorPoint()
    { if (!GetPhysicalCursorPos(out var point)) throw new InvalidOperationException("Chưa đọc được vị trí chuột."); return point; }
    internal static Rectangle[] Screens()
    {
        var previous = SetThreadDpiAwarenessContext(new IntPtr(-4));
        try
        {
            var screens = new List<Rectangle>();
            bool Add(IntPtr monitor, IntPtr dc, ref Rect rect, IntPtr data) { screens.Add(Rectangle.FromLTRB(rect.Left, rect.Top, rect.Right, rect.Bottom)); return true; }
            if (!EnumDisplayMonitors(IntPtr.Zero, IntPtr.Zero, Add, IntPtr.Zero) || screens.Count == 0) throw new InvalidOperationException("Chưa đọc được các màn hình hiện tại.");
            return screens.ToArray();
        }
        finally { if (previous != IntPtr.Zero) SetThreadDpiAwarenessContext(previous); }
    }
}
