namespace RobloxMultiLab;

internal static class RenderingTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Wallpaper cache is reused across repaints and rebuilt on visual changes", CachedBackground),
        ("Resource refresh preserves existing row, selection and unchanged cells", StableRows),
        ("Buffered dropdown renders a stable themed surface and preserves keyboard selection", ComboSurface),
        ("Startup target page is selected before first shown event", StartupPage)
    ];
    static void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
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
}
