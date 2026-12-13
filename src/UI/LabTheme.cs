using System.Drawing.Drawing2D;

namespace RobloxMultiLab;

internal static class LabTheme
{
    internal static bool IsLight { get; private set; }
    internal static string AccentName { get; private set; } = "neutral";
    internal static event Action? Changed;
    static Color Tone(int dark, int light) => Color.FromArgb(255, Color.FromArgb(IsLight ? light : dark));
    public static Color Background => AccentName switch { "violet" => Tone(0x100c1d, 0xf7f4fc), "blue" => Tone(0x0b1420, 0xf1f6fc), "green" => Tone(0x0b1712, 0xf1f7f4), _ => Tone(0x0a0a0b, 0xf5f5f6) };
    public static Color Sidebar => AccentName switch { "violet" => Tone(0x160f27, 0xeee8f6), "blue" => Tone(0x101d2d, 0xe5edf7), "green" => Tone(0x102219, 0xe4f0e9), _ => Tone(0x101011, 0xededf0) };
    public static Color Surface => AccentName switch { "violet" => Tone(0x1b142d, 0xfffbff), "blue" => Tone(0x132236, 0xfcfdff), "green" => Tone(0x14291e, 0xfbfffc), _ => Tone(0x121213, 0xffffff) };
    public static Color Raised => AccentName switch { "violet" => Tone(0x261d3d, 0xefe8f7), "blue" => Tone(0x1b304a, 0xeaf1fa), "green" => Tone(0x1c3829, 0xe8f4ed), _ => Tone(0x1c1c1e, 0xf0f0f2) };
    public static Color Stroke => AccentName switch { "violet" => Tone(0x3c3053, 0xe0d6ed), "blue" => Tone(0x2b4563, 0xd4e1f1), "green" => Tone(0x2a4d39, 0xd3e5db), _ => Tone(0x2c2c30, 0xdedee3) };
    public static Color Text => Tone(0xf2f2f3, 0x1a1a1e);
    public static Color Muted => Tone(0xa3a3ad, 0x62626e);
    public static Color Accent => AccentName switch { "violet" => Tone(0xc4adff, 0x6041b6), "blue" => Tone(0x8dc4ff, 0x205fa8), "green" => Tone(0x87d7b2, 0x176c49), _ => Tone(0xe9e9ed, 0x232328) };
    public static Color AccentDim => AccentName switch { "violet" => Tone(0x322a45, 0xeee7fc), "blue" => Tone(0x253648, 0xe4effa), "green" => Tone(0x233c32, 0xe3f3eb), _ => Tone(0x303034, 0xe1e1e8) };
    public static Color Amber => Tone(0xe7be77, 0x936217);
    public static Color Error => Tone(0xee999f, 0xb42e43);
    public static Color Success => Tone(0x7ad3a0, 0x207a4c);
    static string ThemePath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "theme.txt");
    static Color[] Palette() => [Background, Sidebar, Surface, Raised, Stroke, Text, Muted, Accent, AccentDim, Amber, Error, Success];
    internal static void LoadPreference()
    {
        var settings = AppearanceStore.Current().LoadOrDefault(); IsLight = settings.Theme == "light"; AccentName = settings.Accent;
    }
    internal static void SetLight(bool light, bool persist = false)
        => SetAppearance(light, AccentName, persist);
    internal static void SetAppearance(bool light, string accent, bool persist = false)
    {
        if (accent is not ("neutral" or "violet" or "blue" or "green")) throw new ArgumentException("Màu nhấn không hợp lệ.");
        var previous = Palette(); IsLight = light; AccentName = accent; var next = Palette();
        Color Remap(Color color) { int index = Array.FindIndex(previous, c => c.ToArgb() == color.ToArgb()); return index < 0 ? color : next[index]; }
        void Apply(Control root)
        {
            root.BackColor = Remap(root.BackColor); root.ForeColor = Remap(root.ForeColor);
            foreach (Control child in root.Controls) Apply(child);
            if (root is DataGridView grid)
            {
                grid.BackgroundColor = Surface; grid.GridColor = Stroke;
                grid.DefaultCellStyle = new DataGridViewCellStyle(grid.DefaultCellStyle)
                { BackColor = LabTheme.Surface, ForeColor = LabTheme.Text, SelectionBackColor = LabTheme.AccentDim, SelectionForeColor = LabTheme.Text };
                grid.ColumnHeadersDefaultCellStyle = new DataGridViewCellStyle(grid.ColumnHeadersDefaultCellStyle)
                { BackColor = LabTheme.Raised, ForeColor = LabTheme.Muted };
            }
            root.Invalidate();
        }
        foreach (Form form in Application.OpenForms) Apply(form);
        Changed?.Invoke();
        if (persist)
        {
            var store = AppearanceStore.Current(); var settings = store.LoadOrDefault(); settings.Theme = light ? "light" : "dark"; settings.Accent = accent; settings.Preset = "custom"; store.Save(settings);
            Directory.CreateDirectory(Path.GetDirectoryName(ThemePath)!); File.WriteAllText(ThemePath, light ? "light" : "dark");
        }
    }
    public static readonly Font Body = new("Segoe UI", 10);
    public static readonly Font Small = new("Segoe UI", 9);
    public static readonly Font Bold = new("Segoe UI", 10, FontStyle.Bold);
    public static readonly Font Heading = new("Segoe UI Semibold", 23);
    public static readonly Font Metric = new("Segoe UI Semibold", 25);

    public static Label Label(string text, Font? font = null, Color? color = null) => new()
    {
        Text = text, Font = font ?? Body, ForeColor = color ?? Text,
        AutoSize = false, AutoEllipsis = true, BackColor = Color.Transparent, UseMnemonic = false
    };
    public static LabButton Button(string text, bool primary = false, int width = 150) => new(text, primary)
    { Width = width, Height = 40, AccessibleName = text, Margin = new Padding(0, 0, 8, 0) };

    public static GraphicsPath Rounded(Rectangle rect, int radius)
    {
        var path = new GraphicsPath();
        int d = radius * 2;
        path.AddArc(rect.Left, rect.Top, d, d, 180, 90);
        path.AddArc(rect.Right - d, rect.Top, d, d, 270, 90);
        path.AddArc(rect.Right - d, rect.Bottom - d, d, d, 0, 90);
        path.AddArc(rect.Left, rect.Bottom - d, d, d, 90, 90);
        path.CloseFigure(); return path;
    }
    public static string Memory(double mib) => mib >= 1024 ? $"{mib / 1024:0.00} GB" : $"{mib:0} MB";
}

internal sealed class LabButton : Button
{
    bool hovering, pressed;
    public bool Primary { get; }
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal bool Selected { get; set; }
    public LabButton(string text, bool primary = false)
    {
        Text = text; Primary = primary; Font = LabTheme.Bold;
        FlatStyle = FlatStyle.Flat; FlatAppearance.BorderSize = 0;
        UseVisualStyleBackColor = false;
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.SupportsTransparentBackColor, true);
        BackColor = LabTheme.Surface; ForeColor = LabTheme.Text; Cursor = Cursors.Hand;
        EnabledChanged += (_, _) => Invalidate();
    }
    protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = pressed = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnMouseDown(MouseEventArgs e) { pressed = true; Invalidate(); base.OnMouseDown(e); }
    protected override void OnMouseUp(MouseEventArgs e) { pressed = false; Invalidate(); base.OnMouseUp(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e);
        if (Width < 6 || Height < 6) return;
        using var path = LabTheme.Rounded(new Rectangle(1, 1, Width - 3, Height - 3), Math.Min(18, Height / 2 - 2));
        var previous = Region; Region = new Region(path); previous?.Dispose();
    }
    protected override void OnPaintBackground(PaintEventArgs e) => e.Graphics.Clear(BackColor);
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        Color fill = !Enabled ? LabTheme.Surface : Primary || Selected ? LabTheme.Accent : LabTheme.Raised;
        if (Enabled && (hovering || pressed)) fill = ControlPaint.Light(fill, pressed ? .05f : .12f);
        using var path = LabTheme.Rounded(new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3)), Math.Min(18, Height / 2 - 2));
        using var brush = new SolidBrush(fill); e.Graphics.FillPath(brush, path);
        if (!Primary && !Selected) { using var pen = new Pen(LabTheme.Stroke); e.Graphics.DrawPath(pen, path); }
        Color ink = !Enabled ? LabTheme.Muted : Primary || Selected ? LabTheme.Background : LabTheme.Text;
        var flags = TextFormatFlags.VerticalCenter | TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine;
        flags |= TextAlign == ContentAlignment.MiddleLeft ? TextFormatFlags.Left : TextFormatFlags.HorizontalCenter;
        TextRenderer.DrawText(e.Graphics, Text, Font, new Rectangle(12, 0, Math.Max(0, Width - 24), Height), ink, flags);
        if (Focused && ShowFocusCues) ControlPaint.DrawFocusRectangle(e.Graphics, new Rectangle(5, 5, Width - 10, Height - 10), ink, fill);
    }
}

internal class LabPanel : Panel
{
    public LabPanel() { DoubleBuffered = true; BackColor = LabTheme.Surface; Padding = new Padding(18); }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        Color backdrop = Parent?.BackColor ?? LabTheme.Background;
        e.Graphics.Clear(backdrop.A == 0 ? LabTheme.Background : backdrop); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        bool wallpaper = WallpaperPanel.PaintBehind(this, e.Graphics);
        using var path = LabTheme.Rounded(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), Math.Min(16, Math.Min(Width, Height) / 2));
        using var brush = new SolidBrush(wallpaper ? Color.FromArgb(170, BackColor) : BackColor); e.Graphics.FillPath(brush, path);
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var pen = new Pen(LabTheme.Stroke);
        using var path = LabTheme.Rounded(new Rectangle(0, 0, Math.Max(1, Width - 1), Math.Max(1, Height - 1)), Math.Min(16, Math.Min(Width, Height) / 2));
        e.Graphics.DrawPath(pen, path);
    }
}

internal sealed class MetricPanel : LabPanel
{
    readonly Label value, note;
    public MetricPanel(string title, string initial, string subtitle)
    {
        Size = new Size(310, 110);
        var caption = LabTheme.Label(title, LabTheme.Small, LabTheme.Muted); caption.SetBounds(18, 12, 260, 20);
        value = LabTheme.Label(initial, new Font("Segoe UI Semibold", 21)); value.SetBounds(16, 30, 270, 38);
        note = LabTheme.Label(subtitle, LabTheme.Small, LabTheme.Muted); note.SetBounds(18, 68, 274, 18);
        caption.Anchor = value.Anchor = note.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        Controls.AddRange([caption, value, note]);
    }
    public void UpdateValue(string text, string? subtitle = null) { value.Text = text; if (subtitle != null) note.Text = subtitle; }
}
