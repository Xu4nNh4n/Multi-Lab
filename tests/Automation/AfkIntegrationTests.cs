namespace RobloxMultiLab;

internal static class AfkIntegrationTests
{
    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern IntPtr SendMessageW(IntPtr window, uint message, IntPtr value, IntPtr data);
    static readonly ClientWindowTarget A = new(10, 100, new(10)), B = new(20, 200, new(20));
    static void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
    public static readonly (string Name, Action Run)[] All =
    [
        ("Pausing and resuming one anti-AFK client does not pause another client", Isolation),
        ("An anti-AFK pause cannot transfer to a recycled PID or disappear while the same session lives", Identity),
        ("Application activation routes requests on the UI thread without creating receivers", Wake),
        ("Changing anti-AFK mode clears consent and leaves all input disabled", ModeConsent),
        ("Integrated anti-AFK reuses its control through navigation and tray hide without changing the game guard", IntegratedLifecycle)
    ];
    static void Isolation()
    {
        var book = new AfkClientPauses();
        book.Pause(A, "User verification");
        Check(book.IsPaused(A) && !book.IsPaused(B), "another client was paused");
        Check(!book.Pause(A, "Duplicate") && book.Reason(A) == "User verification", "pause reason was silently replaced");
        book.Pause(B, "Other"); book.Resume(A);
        Check(!book.IsPaused(A) && book.IsPaused(B), "resume affected another client");
    }
    static void Identity()
    {
        var book = new AfkClientPauses(); book.Pause(A, "Hold");
        book.Keep([(A.Pid, A.StartTicks), (B.Pid, B.StartTicks)]);
        Check(book.IsPaused(A), "a refresh cleared a live client pause");
        var reused = A with { StartTicks = A.StartTicks + 1 };
        Check(!book.IsPaused(reused), "recycled process inherited pause");
        book.Keep([(reused.Pid, reused.StartTicks)]);
        Check(!book.IsPaused(A), "dead process pause was retained");
    }
    static void Wake()
    {
        string name = "Local\\MultiLabWakeTest-" + Guid.NewGuid().ToString("N");
        Check(!AppActivation.Signal(AppPage.Afk, name, 1), "missing receiver was reported as signaled");
        using var host = new Form { ShowInTaskbar = false };
        var received = new List<AppPage>(); int uiThread = Environment.CurrentManagedThreadId;
        using (var activation = new AppActivation(host, page =>
        {
            Check(Environment.CurrentManagedThreadId == uiThread, "activation escaped UI thread"); received.Add(page);
        }, name))
        {
            // A request may arrive while the primary app is still starting.
            Check(AppActivation.Signal(AppPage.BackgroundAfk, name, 1), "startup request lost");
            host.Show();
            PumpUntil(() => received.Count == 1);
            Check(received[0] == AppPage.BackgroundAfk, "wrong startup page");
            Check(AppActivation.Signal(AppPage.Resources, name, 1), "existing app not signaled");
            PumpUntil(() => received.Count == 2);
            Check(received[1] == AppPage.Resources, "wrong second page");
        }
        Check(!AppActivation.Signal(AppPage.Main, name, 1), "disposed receiver stayed alive");
        host.Close();
    }
    static void PumpUntil(Func<bool> finished)
    {
        var clock = System.Diagnostics.Stopwatch.StartNew();
        while (!finished() && clock.ElapsedMilliseconds < 3000) { Application.DoEvents(); Thread.Sleep(10); }
        Check(finished(), "UI operation did not complete");
    }
    static IEnumerable<Control> Descendants(Control parent)
    {
        foreach (Control child in parent.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; }
    }
    static void ModeConsent()
    {
        using var form = new Form(); using var panel = new AntiAfkPanel(); form.Controls.Add(panel); form.Show(); Application.DoEvents();
        var controls = Descendants(form).ToArray();
        var mode = controls.OfType<ComboBox>().Single(c => c.AccessibleName == "Chế độ anti-AFK");
        var consent = controls.OfType<CheckBox>().Single();
        var stop = controls.OfType<Button>().Single(b => b.Text == "Dừng");
        Check(mode.SelectedIndex == 0 && !consent.Checked && !stop.Enabled, "panel auto-started");
        consent.Checked = true; mode.SelectedIndex = 1;
        Check(!consent.Checked && !stop.Enabled && panel.IsBackground, "mode change reused foreground consent");
        consent.Checked = true; mode.SelectedIndex = 0;
        Check(!consent.Checked && !stop.Enabled, "switching back enabled input");
        consent.Checked = true;
        SendMessageW(mode.Handle, 0x14E, new IntPtr(1), IntPtr.Zero); // native CB_SETCURSEL without CBN_SELCHANGE
        controls.OfType<Button>().Single(b => b.Text == "Bật anti-AFK").PerformClick();
        Check(!consent.Checked && !stop.Enabled && panel.IsBackground, "native mode selection reused old consent or mode");
        form.Close(); Application.DoEvents();
        Check(form.IsDisposed, "panel did not close cleanly");
    }
    sealed class Counter(Action dispose) : IDisposable { public void Dispose() => dispose(); }
    static void IntegratedLifecycle()
    {
        int acquisitions = 0, releases = 0;
        using var controller = new SessionController(_ => { acquisitions++; return new Counter(() => releases++); });
        controller.Arm(GuardMode.MutexOnly); controller.Tick(0);
        using var form = new MainForm(session: controller, guardClientCount: () => 0); form.Show(); Application.DoEvents();
        var originalForms = Application.OpenForms.Cast<Form>().ToArray();
        form.OpenAfk(false); Application.DoEvents();
        var panel = form.AfkPanel ?? throw new InvalidOperationException("AFK panel was not created");
        Check(panel.FindForm() == form && !panel.IsRunning, "AFK is not embedded and off by default");
        var controls = Descendants(panel).ToArray();
        var consent = controls.OfType<CheckBox>().Single(); consent.Checked = true;
        form.HideToTray(); Application.DoEvents();
        Check(!form.Visible && !panel!.IsDisposed && consent.Checked, "tray hide reset or disposed AFK settings");
        form.ActivatePage(AppPage.Resources); form.OpenAfk(); Application.DoEvents();
        Check(ReferenceEquals(panel, form.AfkPanel) && consent.Checked, "navigation recreated AFK or reset consent");
        form.SetSidebarSide(true); Application.DoEvents();
        var sidebar = Descendants(form).Single(c => c.AccessibleName == "Thanh điều hướng");
        Check(sidebar.Left > form.ClientSize.Width / 2 && ReferenceEquals(panel, form.AfkPanel), "moving sidebar right lost its position or recreated AFK");
        form.SetSidebarSide(false); Application.DoEvents();
        Check(sidebar.Left == 0 && controller.State == RunState.Holding && releases == 0, "moving sidebar left changed the game session");
        form.ActivatePage(AppPage.BackgroundAfk); Application.DoEvents();
        Check(panel.IsBackground && !consent.Checked && !panel.IsRunning, "shortcut auto-started input or reused consent");
        Check(Application.OpenForms.Cast<Form>().SequenceEqual(originalForms), "AFK created an extra top-level form");
        Check(acquisitions == 1 && releases == 0 && controller.State == RunState.Holding, "AFK navigation changed Roblox guard");
        form.RequestExit(); PumpUntil(() => form.IsDisposed);
        Check(panel.IsDisposed && releases == 1 && controller.State == RunState.Off, "exit did not dispose AFK and release owned guard once");
    }
}
