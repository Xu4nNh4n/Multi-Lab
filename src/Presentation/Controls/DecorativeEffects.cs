using System.Drawing.Drawing2D;

namespace RobloxMultiLab;

internal sealed class MotionAccentStrip : Control
{
    float progress = 1;
    internal MotionAccentStrip()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        TabStop = false; AccessibleRole = AccessibleRole.None;
    }
    internal void Play()
    {
        if (!UiMotion.Allowed || !UiMotion.Expanded) { progress = 1; Invalidate(); return; }
        progress = 0;
        UiMotion.Animate(this, t => { progress = t; Invalidate(); }, 360, "page");
    }
    protected override void OnHandleDestroyed(EventArgs e) { UiMotion.Forget(this); base.OnHandleDestroyed(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(LabTheme.Background);
        if (progress >= 1 || Width < 2 || !UiMotion.Allowed || !UiMotion.Expanded) return;
        float width = Math.Min(200, Width * .4f), left = -width + progress * (Width + width);
        int alpha = (int)(MathF.Sin(progress * MathF.PI) * 170);
        using var beam = new LinearGradientBrush(new RectangleF(left, 0, width, Math.Max(1, Height)), Color.Transparent, LabTheme.Accent, 0f);
        beam.InterpolationColors = new ColorBlend
        { Colors = [Color.FromArgb(0, LabTheme.Accent), Color.FromArgb(alpha, LabTheme.Accent), Color.FromArgb(0, LabTheme.Accent)], Positions = [0, .5f, 1] };
        e.Graphics.FillRectangle(beam, left, 0, width, Height);
    }
}

// A small separator-sized canvas, rather than an animated full-window wallpaper.
internal sealed class SidebarSparkles : Control
{
    UiMotion? motion;
    long frameTime;
    internal SidebarSparkles()
    {
        SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer | ControlStyles.Opaque, true);
        TabStop = false; AccessibleRole = AccessibleRole.None;
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (FindForm() is { } form) { motion = UiMotion.For(form); motion.AddAmbient(this, Frame, Reset); }
    }
    bool Frame(long now)
    {
        if (!UiMotion.Expanded) { Reset(); return false; }
        frameTime = now; Invalidate(); return true;
    }
    void Reset() { if (frameTime != 0) { frameTime = 0; Invalidate(); } }
    protected override void OnHandleDestroyed(EventArgs e) { motion?.Remove(this); motion = null; base.OnHandleDestroyed(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        e.Graphics.Clear(Parent?.BackColor ?? LabTheme.Sidebar);
        WallpaperPanel.PaintBehind(this, e.Graphics);
        if (frameTime == 0 || !UiMotion.Allowed || !UiMotion.Expanded) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        int count = UiMotion.Level == "rich" ? 9 : 4;
        float seconds = frameTime % 120000 / 1000f;
        for (int i = 0; i < count; i++)
        {
            float pulse = .5f + .5f * MathF.Sin(seconds * (1.2f + i * .13f) + i * 1.7f);
            float x = (i + .5f) * Width / count + MathF.Sin(seconds * .32f + i) * 3;
            float y = Height / 2f + MathF.Sin(seconds * .6f + i * 2) * 2;
            float radius = 1 + pulse * 1.5f;
            using var pen = new Pen(Color.FromArgb((int)(15 + pulse * 105), LabTheme.Accent), 1);
            e.Graphics.DrawLine(pen, x - radius, y, x + radius, y);
            e.Graphics.DrawLine(pen, x, y - radius, x, y + radius);
        }
    }
}
