using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class WallpaperPanel : Panel
{
    internal Bitmap? Artwork;
    internal ImageAppearance Placement = new();
    Bitmap? cached;
    Bitmap? cachedSource;
    ImageAppearance? cachedPlacement;
    Color cachedColor;
    internal int CacheBuilds { get; private set; }
    public WallpaperPanel() { DoubleBuffered = true; SetStyle(ControlStyles.AllPaintingInWmPaint, true); }
    Bitmap? BackgroundCache()
    {
        if (ClientSize.Width < 1 || ClientSize.Height < 1 || Artwork == null) { cached?.Dispose(); cached = null; cachedSource = null; return null; }
        if (cached != null && cached.Size == ClientSize && ReferenceEquals(cachedSource, Artwork) && cachedPlacement == Placement && cachedColor == BackColor) return cached;
        cached?.Dispose(); cached = new Bitmap(ClientSize.Width, ClientSize.Height, PixelFormat.Format32bppPArgb);
        using var graphics = Graphics.FromImage(cached); graphics.Clear(BackColor.A == 255 ? BackColor : LabTheme.Background);
        AppearanceImages.Draw(graphics, Artwork, ClientRectangle, Placement.Fit, Placement.Opacity / 100f);
        cachedSource = Artwork; cachedPlacement = Placement; cachedColor = BackColor; CacheBuilds++; return cached;
    }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var background = BackgroundCache();
        if (background != null) e.Graphics.DrawImageUnscaled(background, Point.Empty);
        else e.Graphics.Clear(BackColor.A == 255 ? BackColor : LabTheme.Background);
    }
    internal static bool PaintBehind(Control child, Graphics graphics)
    {
        for (Control? parent = child.Parent; parent != null; parent = parent.Parent)
        {
            if (parent is not WallpaperPanel { Artwork: not null } canvas) continue;
            Point offset = canvas.PointToClient(child.PointToScreen(Point.Empty)); var state = graphics.Save(); graphics.TranslateTransform(-offset.X, -offset.Y);
            var background = canvas.BackgroundCache(); if (background != null) graphics.DrawImageUnscaled(background, Point.Empty); graphics.Restore(state); return true;
        }
        return false;
    }
    protected override void Dispose(bool disposing) { if (disposing) { cached?.Dispose(); cached = null; } base.Dispose(disposing); }
}

internal sealed class BrandPicture : Control
{
    internal Bitmap? Artwork;
    internal string Fit = "cover";
    internal bool DecorativeMotion;
    UiMotion? motion;
    long nextShine, shineStarted;
    float shine = -1;
    public BrandPicture() { SetStyle(ControlStyles.SupportsTransparentBackColor | ControlStyles.UserPaint | ControlStyles.OptimizedDoubleBuffer, true); BackColor = Color.Transparent; }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        if (DecorativeMotion && FindForm() is { } form)
        {
            motion = UiMotion.For(form); nextShine = Environment.TickCount64 + 4000;
            motion.AddAmbient(this, AnimateShine, ResetShine);
        }
    }
    bool AnimateShine(long now)
    {
        if (Artwork == null) return false;
        if (shine < 0 && now < nextShine) return false;
        if (shine < 0) shineStarted = now;
        shine = (now - shineStarted) / 1200f;
        if (shine >= 1) { shine = -1; nextShine = now + (UiMotion.Level == "rich" ? 4500 : 7500); Invalidate(); return false; }
        Invalidate(); return true;
    }
    void ResetShine()
    {
        nextShine = Environment.TickCount64 + 4000;
        if (shine >= 0) { shine = -1; Invalidate(); }
    }
    protected override void OnHandleDestroyed(EventArgs e) { motion?.Remove(this); motion = null; base.OnHandleDestroyed(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e); if (Artwork == null) return;
        var state = e.Graphics.Save(); using var clip = LabTheme.Rounded(new(0, 0, Width - 1, Height - 1), Math.Min(12, Height / 4)); e.Graphics.SetClip(clip);
        AppearanceImages.Draw(e.Graphics, Artwork, ClientRectangle, Fit);
        if (shine >= 0 && UiMotion.Allowed)
        {
            float bandWidth = Width * .75f, left = -bandWidth + shine * (Width + bandWidth);
            using var light = new System.Drawing.Drawing2D.LinearGradientBrush(new RectangleF(left, 0, bandWidth, Height), Color.Transparent, Color.White, 0f);
            light.InterpolationColors = new System.Drawing.Drawing2D.ColorBlend
            { Colors = [Color.FromArgb(0, Color.White), Color.FromArgb(55, Color.White), Color.FromArgb(0, Color.White)], Positions = [0, .5f, 1] };
            e.Graphics.FillRectangle(light, left, 0, bandWidth, Height);
            int alpha = (int)(MathF.Sin(shine * MathF.PI) * 160);
            using var sparkle = new Pen(Color.FromArgb(alpha, Color.White), 1);
            e.Graphics.DrawLine(sparkle, Width - 10, 4, Width - 10, 12);
            e.Graphics.DrawLine(sparkle, Width - 14, 8, Width - 6, 8);
        }
        e.Graphics.Restore(state);
    }
}
