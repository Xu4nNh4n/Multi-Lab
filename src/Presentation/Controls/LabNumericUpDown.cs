using System.Drawing.Drawing2D;
using System.ComponentModel;

namespace RobloxMultiLab;

// Let the frame grow independently of Windows' fixed-height numeric editor.
// Editing, validation, stepping and range handling stay with NumericUpDown.
internal sealed class LabNumericUpDown : UserControl
{
    readonly NumericUpDown input = new() { BorderStyle = BorderStyle.None, TextAlign = HorizontalAlignment.Center };
    SpinSkin? skin;
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Minimum { get => input.Minimum; set => input.Minimum = value; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Maximum { get => input.Maximum; set => input.Maximum = value; }
    [DesignerSerializationVisibility(DesignerSerializationVisibility.Hidden)]
    internal decimal Value { get => input.Value; set => input.Value = value; }
    internal event EventHandler? ValueChanged { add => input.ValueChanged += value; remove => input.ValueChanged -= value; }
    internal void UpButton() => input.UpButton();
    internal void DownButton() => input.DownButton();
    public LabNumericUpDown()
    {
        DoubleBuffered = true; MinimumSize = new(64, 34); Size = new(80, 34);
        Font = LabTheme.Body; BackColor = LabTheme.Raised; ForeColor = LabTheme.Text;
        AccessibleRole = AccessibleRole.SpinButton; Margin = new(3, 1, 8, 1);
        input.Font = Font; input.BackColor = BackColor; input.ForeColor = ForeColor; Controls.Add(input);
        foreach (Control child in input.Controls)
        {
            child.GotFocus += (_, _) => Invalidate(); child.LostFocus += (_, _) => Invalidate();
            if (child is not TextBox) skin = new SpinSkin(child);
        }
        input.Layout += (_, _) => FitEditor();
    }
    void FitEditor()
    {
        foreach (Control child in input.Controls)
        {
            if (child is TextBox edit) edit.SetBounds(0, 0, Math.Max(20, input.Width - 22), input.Height);
            else child.SetBounds(input.Width - 22, 0, 22, input.Height);
        }
    }
    protected override void OnLayout(LayoutEventArgs e)
    {
        base.OnLayout(e);
        input.SetBounds(7, Math.Max(2, (Height - input.PreferredHeight) / 2), Math.Max(42, Width - 14), input.PreferredHeight);
        FitEditor();
    }
    protected override void OnHandleCreated(EventArgs e) { base.OnHandleCreated(e); input.AccessibleName = AccessibleName; }
    protected override void OnEnter(EventArgs e) { base.OnEnter(e); input.Focus(); Invalidate(); }
    protected override void OnBackColorChanged(EventArgs e) { base.OnBackColorChanged(e); if (input != null) input.BackColor = BackColor; Invalidate(); }
    protected override void OnForeColorChanged(EventArgs e) { base.OnForeColorChanged(e); if (input != null) input.ForeColor = ForeColor; }
    protected override void OnFontChanged(EventArgs e) { base.OnFontChanged(e); if (input != null) { input.Font = Font; PerformLayout(); } }
    protected override void OnPaintBackground(PaintEventArgs e)
    {
        var parent = Parent?.BackColor ?? LabTheme.Surface;
        e.Graphics.Clear(parent.A == 255 ? parent : LabTheme.Surface); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        if (Width < 12 || Height < 12) return;
        using var path = LabTheme.Rounded(new Rectangle(1, 1, Width - 3, Height - 3), 8);
        using var fill = new SolidBrush(BackColor); e.Graphics.FillPath(fill, path);
        using var border = new Pen(ContainsFocus && Enabled ? LabTheme.Success : LabTheme.Stroke); e.Graphics.DrawPath(border, path);
    }
    protected override void Dispose(bool disposing) { if (disposing) { skin?.Dispose(); skin = null; } base.Dispose(disposing); }

    sealed class SpinSkin : NativeWindow, IDisposable
    {
        readonly Control control;
        bool hovered;
        public SpinSkin(Control control)
        {
            this.control = control;
            control.HandleCreated += Created; control.HandleDestroyed += Destroyed;
            control.MouseEnter += Entered; control.MouseLeave += Left;
            if (control.IsHandleCreated) AssignHandle(control.Handle);
        }
        void Created(object? sender, EventArgs e) => AssignHandle(control.Handle);
        void Destroyed(object? sender, EventArgs e) => ReleaseHandle();
        void Entered(object? sender, EventArgs e) { hovered = true; control.Invalidate(); }
        void Left(object? sender, EventArgs e) { hovered = false; control.Invalidate(); }
        protected override void WndProc(ref Message m)
        {
            base.WndProc(ref m);
            if (m.Msg != 0x000f || Handle == IntPtr.Zero || control.IsDisposed) return;
            using var g = Graphics.FromHwnd(Handle); g.SmoothingMode = SmoothingMode.AntiAlias;
            g.Clear(control.Parent?.BackColor ?? LabTheme.Raised);
            if (hovered && control.Enabled) { using var brush = new SolidBrush(LabTheme.AccentDim); g.FillRectangle(brush, control.ClientRectangle); }
            int half = control.Height / 2;
            using var line = new Pen(LabTheme.Stroke); g.DrawLine(line, 0, 1, 0, control.Height - 1); g.DrawLine(line, 3, half, control.Width - 2, half);
            using var arrow = new Pen(control.Enabled ? LabTheme.Muted : LabTheme.Stroke, 1.4f) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            int x = control.Width / 2 + 1, y = half / 2;
            g.DrawLines(arrow, new[] { new Point(x - 3, y + 1), new Point(x, y - 2), new Point(x + 3, y + 1) });
            y = half + half / 2;
            g.DrawLines(arrow, new[] { new Point(x - 3, y - 1), new Point(x, y + 2), new Point(x + 3, y - 1) });
        }
        public void Dispose()
        {
            control.HandleCreated -= Created; control.HandleDestroyed -= Destroyed;
            control.MouseEnter -= Entered; control.MouseLeave -= Left;
            ReleaseHandle();
        }
    }
}
