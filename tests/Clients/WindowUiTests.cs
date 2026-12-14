namespace RobloxMultiLab;

internal static class WindowUiTests
{
    public static readonly (string Name, Action Run)[] All =
    [
        ("Own window minimizes and restores without activation", MinimizeRestore),
        ("Window action refuses stale process identity and mismatched window owner", StaleIdentity),
        ("Read-only dashboard stays unarmed through tray hide/restore and closes cleanly", PreviewLifecycle)
    ];
    sealed class Fixture : Form
    {
        protected override bool ShowWithoutActivation => true;
        public Fixture() { Text = "Multi Lab own window fixture"; ShowInTaskbar = false; Size = new(360, 240); }
    }
    sealed class Counter : IDisposable { public void Dispose() { } }
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static void Pump(Task task)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!task.IsCompleted && clock.ElapsedMilliseconds < 2000) { Application.DoEvents(); Thread.Sleep(10); }
        Check(task.IsCompleted, "Window operation did not complete."); task.GetAwaiter().GetResult(); Application.DoEvents();
    }
    static void MinimizeRestore()
    {
        using var form = new Fixture(); form.Show(); Application.DoEvents();
        var target = ClientWindows.OwnedFixture(form.Handle); IntPtr foreground = ClientWindows.GetForegroundWindow();
        Pump(ClientWindows.Apply(target, ClientWindowAction.Minimize));
        Check(ClientWindows.IsIconic(form.Handle), "Fixture did not minimize.");
        Pump(ClientWindows.Apply(target, ClientWindowAction.Restore));
        Check(!ClientWindows.IsIconic(form.Handle), "Fixture did not restore.");
        Check(ClientWindows.GetForegroundWindow() == foreground, "Non-activating window operation stole foreground.");
        form.Close(); Application.DoEvents();
    }
    static void StaleIdentity()
    {
        using var form = new Fixture(); form.Show(); Application.DoEvents();
        var target = ClientWindows.OwnedFixture(form.Handle);
        foreach (var bad in new[] { target with { StartTicks = target.StartTicks + 1 }, target with { Pid = target.Pid + 100000 } })
        {
            bool refused = false;
            try { ClientWindows.Apply(bad, ClientWindowAction.Minimize).GetAwaiter().GetResult(); }
            catch (InvalidOperationException) { refused = true; }
            Check(refused && !ClientWindows.IsIconic(form.Handle), "Stale identity reached the window operation.");
        }
        form.Close(); Application.DoEvents();
    }
    static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control control in parent.Controls) { yield return control; foreach (var child in Descendants(control)) yield return child; }
    }
    static void PreviewLifecycle()
    {
        int acquisitions = 0;
        var controller = new SessionController(_ => { acquisitions++; return new Counter(); });
        using var form = new MainForm(preview: true, session: controller);
        form.Show(); Application.DoEvents();
        Check(Descendants(form).OfType<Button>().Where(b => b.Text is "+  Thêm cửa sổ" or "Bật nhiều cửa sổ" or "Dừng phiên" or "Thử bật khi đang chơi" or "Thu nhỏ" or "Giữ 320×240" or "Bỏ giữ cỡ" or "Mở bảng Anti-AFK" or "Thử nền không focus" or "Mở anti-AFK khi rời máy" or "Mở thử nghiệm nền" or "Mở bằng phiên đã lưu").All(b => !b.Enabled), "Preview exposed a mutating control.");
        form.HideToTray(); Application.DoEvents(); Check(!form.Visible, "Tray hide did not hide its own window.");
        form.ShowFromTray(); Application.DoEvents(); Check(form.Visible, "Tray restore did not show its own window.");
        Check(acquisitions == 0 && controller.State == RunState.Off, "Preview acquired or armed a guard.");
        form.Close(); Application.DoEvents();
        Check(form.IsDisposed && acquisitions == 0, "Preview did not close without acquiring a guard.");
    }
}
