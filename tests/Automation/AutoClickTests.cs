namespace RobloxMultiLab;

internal static class AutoClickTests
{
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static ClickPlan Plan(int rounds = 1) => new([new(10, 20, 50), new(30, 40, 200)], ClickButton.Left, rounds);
    sealed class Desktop : IClickDesktop
    {
        internal Rectangle[] Displays = [new(0, 0, 1920, 1080)];
        public Rectangle[] Screens => Displays;
        public bool Ready { get; set; } = true;
        internal readonly List<ClickPoint> Clicked = [];
        internal readonly List<int> Waits = [];
        internal Action? AfterClick;
        public Task Click(ClickPoint point, ClickButton button, CancellationToken token)
        { token.ThrowIfCancellationRequested(); Clicked.Add(point); AfterClick?.Invoke(); return Task.CompletedTask; }
        public Task Delay(int ms, CancellationToken token) { Waits.Add(ms); token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Auto Click preserves point order, delays and finite rounds using an immutable run snapshot", Order),
        ("Auto Click cancellation stops infinite repeats before a further point", Cancel),
        ("Auto Click refuses off-screen gaps, locked input and changed display layout", Refuse),
        ("Absolute mouse coordinates map negative-origin and edge pixels across multiple monitors", Coordinates),
        ("Mouse click always releases on cancellation and detects failed input", Release),
        ("Saved click points round-trip; corrupt data is refused without overwriting it", Store),
        ("Auto Click is a separate sidebar page, embedded in the main window and unarmed on startup", Integrated),
        ("Physical desktop enumeration and cursor query preserve the calling thread's DPI context", NativeGeometry)
    ];
    static void Order()
    {
        var desktop = new Desktop(); var plan = Plan(2);
        desktop.AfterClick = () => plan.Points[1] = new(99, 99, 999);
        long total = ClickSequence.Run(plan, desktop, CancellationToken.None).GetAwaiter().GetResult();
        Check(total == 4 && desktop.Clicked.Select(p => p.X).SequenceEqual([10, 30, 10, 30]) && desktop.Waits.SequenceEqual([50, 200, 50, 200]), "Point sequence or snapshot changed during a run.");
    }
    static void Cancel()
    {
        var desktop = new Desktop(); using var cts = new CancellationTokenSource(); desktop.AfterClick = () => cts.Cancel();
        try { ClickSequence.Run(Plan(0), desktop, cts.Token).GetAwaiter().GetResult(); throw new Exception("Not cancelled."); }
        catch (OperationCanceledException) { Check(desktop.Clicked.Count == 1, "Extra point after cancellation."); }
    }
    static void Refuse()
    {
        var gap = new Desktop { Displays = [new(0, 0, 500, 500), new(1000, 0, 500, 500)] };
        try { ClickSequence.Run(new([new(750, 100, 50)], ClickButton.Left, 1), gap, CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Clicked in a screen gap."); }
        catch (InvalidDataException) { Check(gap.Clicked.Count == 0, "Off-screen click sent."); }
        var locked = new Desktop { Ready = false };
        try { ClickSequence.Run(Plan(), locked, CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Locked input accepted."); }
        catch (InvalidOperationException) { Check(locked.Clicked.Count == 0, "Click sent on locked input."); }
        var changed = new Desktop(); changed.AfterClick = () => changed.Displays = [new(0, 0, 1280, 720)];
        try { ClickSequence.Run(Plan(), changed, CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Changed display accepted."); }
        catch (InvalidOperationException) { Check(changed.Clicked.Count == 1, "Click continued after layout change."); }
    }
    static void Coordinates()
    {
        var bounds = new Rectangle(-1920, -200, 3840, 1280);
        foreach (var point in new[] { new Point(-1920, -200), new Point(1919, 1079), new Point(0, 0) })
        {
            var normalized = HeldMouseClick.Normalize(point, bounds);
            Check(normalized.X is >= 0 and <= 65535 && normalized.Y is >= 0 and <= 65535, "Normalized coordinate out of bounds.");
            Check(bounds.Left + (long)normalized.X * bounds.Width / 65536 == point.X && bounds.Top + (long)normalized.Y * bounds.Height / 65536 == point.Y, "Mouse would land in another pixel.");
        }
    }
    sealed class Mouse : IClickMouse
    {
        internal readonly List<uint> Flags = [];
        internal CancellationTokenSource? CancelOnHold;
        internal uint Fail;
        public bool Send(int x, int y, uint flags) { Flags.Add(flags); return flags != Fail; }
        public Task Delay(int ms, CancellationToken token) { if (ms == 40) CancelOnHold?.Cancel(); token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    static void Release()
    {
        using var cts = new CancellationTokenSource(); var mouse = new Mouse { CancelOnHold = cts };
        try { HeldMouseClick.Run(mouse, new(10, 10), new(0, 0, 100, 100), ClickButton.Left, cts.Token).GetAwaiter().GetResult(); throw new Exception("Not cancelled."); }
        catch (OperationCanceledException) { Check(mouse.Flags.SequenceEqual([0xC001u, 2u, 4u]), "Left button remained down."); }
        mouse = new Mouse { Fail = 16 };
        try { HeldMouseClick.Run(mouse, new(10, 10), new(0, 0, 100, 100), ClickButton.Right, CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Failed release accepted."); }
        catch (InvalidOperationException) { Check(mouse.Flags.SequenceEqual([0xC001u, 8u, 16u, 16u]), "Right-button release was not retried."); }
        mouse = new Mouse { Fail = 0xC001 };
        try { HeldMouseClick.Run(mouse, new(10, 10), new(0, 0, 100, 100), ClickButton.Left, CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("Failed move accepted."); }
        catch (InvalidOperationException) { Check(mouse.Flags.Count == 1, "Clicked after a failed pointer move."); }
    }
    static void Store()
    {
        string folder = Path.Combine(Path.GetTempPath(), "MultiLab-ClickStore-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); string path = Path.Combine(folder, "points.json");
        try
        {
            var store = new ClickPlanStore(path); Check(store.Load() == null, "Missing plan auto-created input."); store.Save(Plan(3));
            var read = store.Load()!; Check(read.Rounds == 3 && read.Points.SequenceEqual(Plan().Points), "Points did not round trip.");
            File.WriteAllText(path, "broken");
            try { store.Load(); throw new Exception("Corrupt JSON accepted."); } catch (System.Text.Json.JsonException) { }
            Check(File.ReadAllText(path) == "broken", "Corrupt file overwritten.");
            try { store.Save(new([], ClickButton.Left, 0)); throw new Exception("Empty plan accepted."); } catch (InvalidDataException) { }
            Check(File.ReadAllText(path) == "broken", "Invalid plan replaced the old file.");
        }
        finally { Directory.Delete(folder, true); }
    }
    static IEnumerable<Control> Children(Control root)
    { foreach (Control child in root.Controls) { yield return child; foreach (var nested in Children(child)) yield return nested; } }
    static void Integrated()
    {
        using var form = new MainForm(preview: true, initialPage: "click"); form.Show(); Application.DoEvents();
        var all = Children(form).ToArray();
        Check(all.OfType<Button>().Any(b => b.Text == "Auto Click") && all.OfType<Button>().Any(b => b.Text == "Anti-AFK"), "Separate navigation missing.");
        var panel = all.OfType<AutoClickPanel>().Single(); Check(panel.FindForm() == form && !panel.IsRunning, "Auto Click is external or automatically armed.");
        Check(all.OfType<Button>().Single(b => b.Text == "Chạy · F8").Enabled == false, "Read-only preview enabled real input.");
        form.Close(); Application.DoEvents(); Check(form.IsDisposed, "Auto Click prevented closing.");
    }
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr GetThreadDpiAwarenessContext();
    static void NativeGeometry()
    {
        var before = GetThreadDpiAwarenessContext(); var screens = ClickScreenGeometry.Screens(); var point = ClickScreenGeometry.CursorPoint();
        Check(screens.Length > 0 && screens.All(s => s.Width > 0 && s.Height > 0) && screens.Any(s => s.Contains(point)), "Physical coordinates and screens disagree.");
        Check(GetThreadDpiAwarenessContext() == before, "Physical coordinate query leaked a DPI context change into WinForms.");
    }
}
