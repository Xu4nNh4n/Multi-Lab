using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class LabComboBox : ComboBox
{
    bool hovering;
    [StructLayout(LayoutKind.Sequential)] struct PaintInfo
    {
        public IntPtr Device;
        public int Erase;
        public int Left, Top, Right, Bottom;
        public int Restore, Incremental;
        [MarshalAs(UnmanagedType.ByValArray, SizeConst = 32)] public byte[] Reserved;
    }
    [DllImport("user32.dll")] static extern IntPtr BeginPaint(IntPtr window, out PaintInfo info);
    [DllImport("user32.dll")] static extern bool EndPaint(IntPtr window, ref PaintInfo info);
    public LabComboBox()
    {
        DropDownStyle = ComboBoxStyle.DropDownList; FlatStyle = FlatStyle.Flat;
        BackColor = LabTheme.Raised; ForeColor = LabTheme.Text; Font = LabTheme.Body;
        DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 26; IntegralHeight = false; DropDownHeight = 240;
        Margin = new(0, 1, 8, 1); Cursor = Cursors.Hand;
    }
    protected override void OnMouseEnter(EventArgs e) { hovering = true; Invalidate(); base.OnMouseEnter(e); }
    protected override void OnMouseLeave(EventArgs e) { hovering = false; Invalidate(); base.OnMouseLeave(e); }
    protected override void OnGotFocus(EventArgs e) { Invalidate(); base.OnGotFocus(e); }
    protected override void OnLostFocus(EventArgs e) { Invalidate(); base.OnLostFocus(e); }
    protected override void OnEnabledChanged(EventArgs e) { Invalidate(); base.OnEnabledChanged(e); }
    protected override void OnSelectedIndexChanged(EventArgs e) { base.OnSelectedIndexChanged(e); Invalidate(); }
    protected override void OnDropDown(EventArgs e)
    {
        base.OnDropDown(e);
        int needed = Items.Cast<object>().Select(item => TextRenderer.MeasureText(GetItemText(item), Font).Width + 58).DefaultIfEmpty(Width).Max();
        DropDownWidth = Math.Clamp(Math.Max(Width, needed), Width, Math.Max(Width, Screen.FromControl(this).WorkingArea.Width - 48));
        Invalidate();
    }
    protected override void OnDropDownClosed(EventArgs e) { base.OnDropDownClosed(e); Invalidate(); }
    protected override void WndProc(ref Message m)
    {
        // Native popup/accessibility stay intact. The closed control is painted
        // once, off screen; never show the native surface before themed paint.
        if (!IsHandleCreated || IsDisposed || Width < 12 || Height < 12) { base.WndProc(ref m); return; }
        if (m.Msg == 0x0014) { m.Result = new IntPtr(1); return; }
        if (m.Msg is 0x0317 or 0x0318 && m.WParam != IntPtr.Zero)
        { using var graphics = Graphics.FromHdc(m.WParam); DrawSurface(graphics); m.Result = IntPtr.Zero; return; }
        if (m.Msg != 0x000f) { base.WndProc(ref m); return; }
        IntPtr device = BeginPaint(Handle, out var info);
        try
        {
            if (device != IntPtr.Zero)
            {
                using var target = Graphics.FromHdc(device);
                using var buffer = BufferedGraphicsManager.Current.Allocate(target, ClientRectangle);
                DrawSurface(buffer.Graphics); buffer.Render(target);
            }
        }
        finally { EndPaint(Handle, ref info); }
        m.Result = IntPtr.Zero;
    }
    void DrawSurface(Graphics graphics)
    {
        graphics.SmoothingMode = SmoothingMode.AntiAlias;
        var parent = Parent?.BackColor ?? LabTheme.Surface;
        graphics.Clear(parent.A == 255 ? parent : LabTheme.Surface);
        using var path = LabTheme.Rounded(new Rectangle(1, 1, Width - 3, Height - 3), 8);
        using var fill = new SolidBrush(Enabled ? LabTheme.Raised : LabTheme.Surface); graphics.FillPath(fill, path);
        using var border = new Pen(Enabled && Focused ? LabTheme.Success : hovering && Enabled ? LabTheme.Muted : LabTheme.Stroke);
        graphics.DrawPath(border, path);
        TextRenderer.DrawText(graphics, SelectedItem == null ? Text : GetItemText(SelectedItem), Font,
            new Rectangle(12, 1, Math.Max(1, Width - 48), Height - 2), Enabled ? LabTheme.Text : LabTheme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix);
        using var arrow = new Pen(Enabled ? LabTheme.Muted : LabTheme.Stroke, 1.6f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
        int x = Width - 21, y = Height / 2;
        graphics.DrawLines(arrow, new[] { new Point(x - 4, y - 2), new Point(x, y + 2), new Point(x + 4, y - 2) });
    }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(LabTheme.Surface);
        e.Graphics.FillRectangle(background, e.Bounds);
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (selected && e.Bounds.Width > 10 && e.Bounds.Height > 8)
        {
            using var path = LabTheme.Rounded(new Rectangle(e.Bounds.X + 3, e.Bounds.Y + 2, e.Bounds.Width - 6, e.Bounds.Height - 4), 5);
            using var highlight = new SolidBrush(LabTheme.AccentDim); e.Graphics.FillPath(highlight, path);
        }
        string text = e.Index >= 0 && e.Index < Items.Count ? GetItemText(Items[e.Index]) ?? "" : Text;
        var bounds = new Rectangle(e.Bounds.X + 12, e.Bounds.Y, Math.Max(0, e.Bounds.Width - 42), e.Bounds.Height);
        TextRenderer.DrawText(e.Graphics, text, Font, bounds, Enabled ? LabTheme.Text : LabTheme.Muted,
            TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix | TextFormatFlags.PreserveGraphicsClipping | TextFormatFlags.PreserveGraphicsTranslateTransform);
    }
}
