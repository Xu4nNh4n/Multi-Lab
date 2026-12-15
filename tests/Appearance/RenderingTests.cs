namespace RobloxMultiLab;

internal static class RenderingTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Wallpaper cache is reused across repaints and rebuilt on visual changes", CachedBackground),
        ("Resource refresh preserves existing row, selection and unchanged cells", StableRows),
        ("Buffered dropdown renders a stable themed surface and preserves keyboard selection", ComboSurface),
        ("Startup target page is selected before first shown event", StartupPage),
        ("Anti-AFK list refresh performs no redraw mutation for unchanged rows and keeps checks and selection", StableAfkList),
        ("Lazily constructed anti-AFK containers and native list receive buffering before first show", LazyAfkBuffers),
        ("Light motion stops its UI timer when hidden or disabled and settles pending transitions", MotionLifecycle),
        ("Themed close-all confirmation defaults to cancel, shows the count, and accepts only its explicit close action", CloseConfirmation)
    ];
    static void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
    static void CloseConfirmation()
    {
        bool original = LabTheme.IsLight;
        try
        {
            foreach (bool light in new[] { false, true })
            {
                LabTheme.SetLight(light);
                int count = light ? 7 : 1;
                using var dialog = new CloseAllClientsDialog(count);
                var controls = Descendants(dialog).ToArray();
                var cancel = controls.OfType<LabButton>().Single(button => button.Text == "Hủy");
                var close = controls.OfType<LabButton>().Single(button => button.Text == "Đóng tất cả");
                Check(dialog.AcceptButton == cancel && dialog.CancelButton == cancel && close.Destructive, "default key could confirm termination or destructive action lost its visual role");
                Check(controls.OfType<Label>().Any(label => label.Text == count.ToString()) && dialog.BackColor == LabTheme.Background, "client count or theme was not applied");
                using var timeout = new System.Windows.Forms.Timer { Interval = 2500 };
                timeout.Tick += (_, _) => dialog.DialogResult = DialogResult.Abort;
                dialog.Shown += (_, _) => dialog.BeginInvoke(() =>
                {
                    if (light) close.PerformClick();
                    else typeof(Form).GetMethod("ProcessDialogKey", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(dialog, [Keys.Return]);
                });
                timeout.Start(); var result = dialog.ShowDialog(); timeout.Stop();
                Check(result == (light ? DialogResult.OK : DialogResult.Cancel), "confirmation did not distinguish an explicit close from the safe default Enter action");
            }
        }
        finally { LabTheme.SetLight(original); }
    }
    static void MotionLifecycle()
    {
        using var form = new Form { ShowInTaskbar = false, Size = new(240, 160) };
        using var child = new Panel { Size = new(100, 60) }; form.Controls.Add(child);
        using var driver = new UiMotion(form, () => true);
        UiMotion.SetPreference(true); form.Show(); Application.DoEvents();
        float value = 0;
        driver.Start(child, t => value = t, 400);
        if (UiMotion.Allowed) Check(driver.Running && value == 0, "transition did not enter the shared UI clock");
        else Check(!driver.Running && value == 1, "Windows reduced motion must snap without a timer");
        float ripple = 0; driver.Start(child, t => ripple = t, 400, "ripple");
        UiMotion.SetPreference(false);
        Check(!driver.Running && value == 1 && ripple == 1, "hover/ripple channels replaced one another or failed to settle when disabled");
        UiMotion.SetPreference(true);
        int resets = 0, frames = 0;
        driver.AddAmbient(child, _ => { frames++; return true; }, () => resets++);
        form.Hide(); Application.DoEvents();
        Check(!driver.Running && resets > 0 && frames == 0, "hidden form kept an ambient animation running");
        value = 0; driver.Start(child, t => value = t);
        Check(!driver.Running && value == 1, "hidden control queued a background transition");
        form.Close(); Application.DoEvents();
    }
    static void CachedBackground()
    {
        using var form = new Form { ShowInTaskbar = false, Size = new(260, 260) };
        using var image = new Bitmap(100, 100); using (var g = Graphics.FromImage(image)) g.Clear(Color.Purple);
        using var canvas = new WallpaperPanel { Dock = DockStyle.Fill, Artwork = image, Placement = new("", "cover", 70), BackColor = Color.White };
        form.Controls.Add(canvas); form.Show(); Application.DoEvents();
        using var output = new Bitmap(canvas.Width, canvas.Height); canvas.DrawToBitmap(output, canvas.ClientRectangle); int builds = canvas.CacheBuilds;
        for (int i = 0; i < 8; i++) canvas.DrawToBitmap(output, canvas.ClientRectangle);
        Check(canvas.CacheBuilds == builds, "Wallpaper was rescaled during a stable repaint.");
        canvas.Placement = canvas.Placement with { Opacity = 90 }; canvas.DrawToBitmap(output, canvas.ClientRectangle);
        Check(canvas.CacheBuilds == builds + 1, "Wallpaper opacity failed to invalidate cache.");
        canvas.BackColor = Color.Black; canvas.DrawToBitmap(output, canvas.ClientRectangle);
        Check(canvas.CacheBuilds == builds + 2, "Theme background failed to invalidate cache.");
        canvas.Artwork = null; form.Close();
    }
    static void StableRows()
    {
        using var grid = new DataGridView { AllowUserToAddRows = false, MultiSelect = true, SelectionMode = DataGridViewSelectionMode.FullRowSelect };
        grid.Columns.Add("pid", "PID"); grid.Columns.Add("cpu", "CPU");
        var first = new (object Identity, object?[] Values, object? Tag)[] { ((1, 10L), [1, "10%"], "first") };
        UiRendering.UpdateRows(grid, first); var row = grid.Rows[0]; row.Selected = true; int updates = 0;
        grid.CellValueChanged += (_, _) => updates++;
        UiRendering.UpdateRows(grid, first);
        Check(ReferenceEquals(row, grid.Rows[0]) && grid.Rows[0].Selected && updates == 0, "Unchanged refresh rebuilt the grid or lost selection.");
        UiRendering.UpdateRows(grid, [((1, 10L), [1, "20%"], "new data")]);
        Check(ReferenceEquals(row, grid.Rows[0]) && updates == 1 && grid.Rows[0].Tag as string == "new data", "Changed refresh did not update just the changed cell.");
        UiRendering.UpdateRows(grid, [((1, 20L), [1, "30%"], "reused PID")]);
        Check(!ReferenceEquals(row, grid.Rows[0]), "Recycled PID kept old process identity.");
    }
    static void ComboSurface()
    {
        using var form = new Form { ShowInTaskbar = false, Size = new(360, 180) };
        using var combo = new LabComboBox { Bounds = new(15, 15, 260, 35) }; combo.Items.AddRange(["First", "Second"]); combo.SelectedIndex = 0;
        form.Controls.Add(combo); form.Show(); Application.DoEvents();
        using var first = new Bitmap(combo.Width, combo.Height); combo.DrawToBitmap(first, combo.ClientRectangle);
        using var second = new Bitmap(combo.Width, combo.Height); combo.DrawToBitmap(second, combo.ClientRectangle);
        Check(first.GetPixel(160, combo.Height / 2).ToArgb() == LabTheme.Raised.ToArgb() && first.GetPixel(160, combo.Height / 2) == second.GetPixel(160, combo.Height / 2), "Dropdown printed the native surface or unstable buffer.");
        combo.SelectedIndex = 1; combo.DrawToBitmap(second, combo.ClientRectangle);
        Check(combo.SelectedItem as string == "Second" && combo.AccessibilityObject.Role == AccessibleRole.ComboBox, "Custom paint changed selection/accessibility.");
        form.Close();
    }
    static IEnumerable<Control> Descendants(Control control)
    { foreach (Control child in control.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; } }
    static void StartupPage()
    {
        using var form = new MainForm(preview: true, initialPage: "settings"); bool selectedAtFirstShow = false;
        form.Shown += (_, _) => selectedAtFirstShow = Descendants(form).OfType<Label>().Any(label => label.Text == "Thiết lập" && label.Visible);
        form.Show(); Application.DoEvents(); Check(selectedAtFirstShow, "Startup page switched only after showing another page."); form.Close(); Application.DoEvents();
    }
    static void StableAfkList()
    {
        using var list = new ListView { View = View.Details, CheckBoxes = true };
        list.Columns.Add("PID"); list.Columns.Add("State");
        var entries = new (string Identity, string[] Values, object? Tag, Color Color, string Tooltip)[]
            { ("1:10", ["1", "Waiting"], "first", Color.White, "") };
        UiRendering.UpdateListRows(list, entries); var row = list.Items[0]; row.Checked = row.Selected = true;
        int checkEvents = 0; list.ItemCheck += (_, _) => checkEvents++;
        for (int i = 0; i < 10; i++) Check(UiRendering.UpdateListRows(list, entries) == 0, "Idle AFK tick requested redraw mutations.");
        Check(ReferenceEquals(row, list.Items[0]) && row.Checked && row.Selected && checkEvents == 0, "Stable refresh lost row identity or checkbox/selection.");
        Check(UiRendering.UpdateListRows(list, [("1:10", ["1", "Paused"], "latest", Color.White, "")]) == 1, "Changed status updated more than one subitem.");
        Check(row.SubItems[1].Text == "Paused" && row.Tag as string == "latest" && row.Checked, "Status update rebuilt a checked row.");
        UiRendering.UpdateListRows(list, [("1:20", ["1", "New session"], null, Color.White, "")]);
        Check(!ReferenceEquals(row, list.Items[0]) && !list.Items[0].Checked, "Reused PID inherited previous AFK selection.");
    }
    static void LazyAfkBuffers()
    {
        using var panel = new AntiAfkPanel();
        var property = typeof(Control).GetProperty("DoubleBuffered", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!;
        var controls = Descendants(panel).Prepend(panel).Where(control => control is Panel or UserControl or ListView).ToArray();
        Check(controls.Any(control => control is ListView) && controls.All(control => (bool)property.GetValue(control)!), "Lazy AFK child windows missed buffering.");
        Check(!panel.IsRunning, "Creating buffered UI enabled anti-AFK.");
    }
}
