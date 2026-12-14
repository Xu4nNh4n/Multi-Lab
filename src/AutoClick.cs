using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record ClickPoint(int X, int Y, int WaitMs);
internal enum ClickButton { Left, Right }
internal sealed record ClickPlan(ClickPoint[] Points, ClickButton Button, int Rounds)
{
    internal void Validate()
    {
        if (Points == null || Points.Length is < 1 or > 200 || Points.Any(p => p == null || p.WaitMs is < 50 or > 3600000 || Math.Abs((long)p.X) > 100000 || Math.Abs((long)p.Y) > 100000))
            throw new InvalidDataException("Cần 1–200 điểm; thời gian chờ mỗi điểm từ 50 đến 3.600.000 ms.");
        if (!Enum.IsDefined(Button) || Rounds is < 0 or > 100000) throw new InvalidDataException("Cấu hình nút chuột hoặc số vòng không hợp lệ.");
    }
}
internal interface IClickDesktop
{
    Rectangle[] Screens { get; }
    bool Ready { get; }
    Task Click(ClickPoint point, ClickButton button, CancellationToken token);
    Task Delay(int ms, CancellationToken token);
}
internal static class ClickSequence
{
    internal static async Task<long> Run(ClickPlan source, IClickDesktop desktop, CancellationToken token, Action<long, int>? progress = null)
    {
        source.Validate(); var plan = source with { Points = source.Points.ToArray() };
        var screens = desktop.Screens.OrderBy(r => r.X).ThenBy(r => r.Y).ToArray();
        if (plan.Points.Any(p => !screens.Any(r => r.Contains(p.X, p.Y)))) throw new InvalidDataException("Có điểm nằm ngoài màn hình hiện tại. Chọn lại điểm trước khi chạy.");
        long clicks = 0;
        for (long round = 0; plan.Rounds == 0 || round < plan.Rounds; round++)
            for (int i = 0; i < plan.Points.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!screens.SequenceEqual(desktop.Screens.OrderBy(r => r.X).ThenBy(r => r.Y))) throw new InvalidOperationException("Màn hình đã thay đổi. Đã dừng; chọn lại tọa độ.");
                if (!desktop.Ready) throw new InvalidOperationException("Màn hình bị khóa hoặc có phím/chuột đang giữ. Đã dừng Auto Click.");
                await desktop.Click(plan.Points[i], plan.Button, token);
                clicks++; progress?.Invoke(clicks, i);
                await desktop.Delay(plan.Points[i].WaitMs, token);
            }
        return clicks;
    }
}
internal interface IClickMouse
{
    bool Send(int x, int y, uint flags);
    Task Delay(int ms, CancellationToken token);
}
internal static class HeldMouseClick
{
    internal static Point Normalize(Point point, Rectangle desktop)
    {
        if (desktop.Width < 1 || desktop.Height < 1 || !desktop.Contains(point)) throw new InvalidDataException("Điểm nằm ngoài màn hình.");
        // Pixel centers, including negative-origin monitors; maps to the virtual desktop.
        return new((int)(((long)(point.X - desktop.Left) * 65536 + 32768) / desktop.Width),
            (int)(((long)(point.Y - desktop.Top) * 65536 + 32768) / desktop.Height));
    }
    internal static async Task Run(IClickMouse mouse, Point point, Rectangle desktop, ClickButton button, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); var p = Normalize(point, desktop);
        if (!mouse.Send(p.X, p.Y, 0xC001)) throw new InvalidOperationException("Windows chưa nhận lệnh di chuyển chuột.");
        await mouse.Delay(60, token); token.ThrowIfCancellationRequested();
        uint down = button == ClickButton.Left ? 2u : 8u, up = button == ClickButton.Left ? 4u : 16u;
        if (!mouse.Send(0, 0, down)) throw new InvalidOperationException("Windows chưa nhận phím chuột xuống.");
        try { await mouse.Delay(40, token); }
        finally
        {
            if (!mouse.Send(0, 0, up) && !mouse.Send(0, 0, up))
                throw new InvalidOperationException("Windows chưa thả được chuột. Đã dừng Auto Click.");
        }
    }
}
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
internal sealed class ClickPlanStore(string path)
{
    internal ClickPlan? Load()
    {
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 100000) throw new InvalidDataException("Danh sách điểm quá lớn.");
        var plan = JsonSerializer.Deserialize<ClickPlan>(File.ReadAllText(path)) ?? throw new InvalidDataException("Danh sách điểm không hợp lệ.");
        plan.Validate(); return plan;
    }
    internal void Save(ClickPlan plan)
    {
        plan.Validate(); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, true);
    }
}
