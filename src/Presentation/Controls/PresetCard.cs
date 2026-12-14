using System.Drawing.Drawing2D;

namespace RobloxMultiLab;

internal sealed class PresetCard : LabPanel
{
    readonly Label name, description, stats, choice;
    internal bool Selected { get; private set; }
    public event Action? Picked;
    public PresetCard(PerformancePreset preset, int index)
    {
        Dock = DockStyle.Fill; Margin = new(0, 0, 10, 0); Padding = Padding.Empty; Cursor = Cursors.Hand;
        AccessibleName = "Cấu hình " + preset.Name;
        var number = LabTheme.Label("0" + (index + 1), LabTheme.Small, LabTheme.Muted); number.SetBounds(16, 12, 40, 20);
        choice = LabTheme.Label("Áp dụng tất cả", LabTheme.Small, LabTheme.Muted); choice.SetBounds(110, 12, 140, 20); choice.TextAlign = ContentAlignment.MiddleRight;
        name = LabTheme.Label(preset.Name, new Font("Segoe UI Semibold", 15)); name.SetBounds(16, 40, 230, 30);
        description = LabTheme.Label(preset.Description, LabTheme.Small, LabTheme.Muted); description.SetBounds(16, 78, 230, 42); description.AutoEllipsis = false;
        stats = LabTheme.Label($"{(preset.WorkingSetMiB > 0 ? "RAM " + preset.WorkingSetMiB + " MB" : "RAM tự do")}  ·  CPU {(preset.CpuPercent == 0 ? "tự do" : preset.CpuPercent + "%")}\n{preset.Fps} FPS khi mở lại", LabTheme.Bold); stats.SetBounds(16, 124, 230, 42);
        Controls.AddRange([number, choice, name, description, stats]);
        Click += (_, _) => Picked?.Invoke();
        foreach (Control child in Controls) child.Click += (_, _) => Picked?.Invoke();
        SizeChanged += (_, _) => { name.Width = description.Width = stats.Width = Math.Max(80, Width - 32); choice.SetBounds(Math.Max(60, Width - 156), 12, 140, 20); };
    }
    internal void SetSelected(bool selected, bool active = false)
    {
        Selected = selected; choice.Text = active ? "● Đang dùng" : "Áp dụng tất cả";
        choice.ForeColor = selected ? LabTheme.Success : LabTheme.Muted; Invalidate();
    }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (!Selected) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = LabTheme.Rounded(new Rectangle(1, 1, Math.Max(1, Width - 3), Math.Max(1, Height - 3)), 15);
        using var border = new Pen(LabTheme.Success, 1.5f); e.Graphics.DrawPath(border, path);
    }
}
