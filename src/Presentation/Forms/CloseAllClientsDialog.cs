using System.Drawing.Drawing2D;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

// Presentation only: confirmation returns a result, it never closes processes.
internal sealed class CloseAllClientsDialog : Form
{
    [DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    readonly LabButton cancel = LabTheme.Button("Hủy", false, 108);
    readonly LabButton confirm = LabTheme.Button("Đóng tất cả", true, 164);
    internal CloseAllClientsDialog(int clientCount, bool preview = false)
    {
        if (clientCount <= 0) throw new ArgumentOutOfRangeException(nameof(clientCount));
        Text = preview ? "Xem thử · Đóng tất cả client" : "Đóng tất cả client · Multi Lab";
        ClientSize = new(560, 386); FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false; ShowInTaskbar = preview; ShowIcon = false;
        StartPosition = preview ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
        AutoScaleMode = AutoScaleMode.Dpi; Font = LabTheme.Body;
        BackColor = LabTheme.Background; ForeColor = LabTheme.Text;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new(24), ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
        foreach (int height in new[] { 88, 106, 78, 1, 65 }) root.RowStyles.Add(new(SizeType.Absolute, height));
        root.ColumnStyles.Add(new(SizeType.Percent, 100)); Controls.Add(root);

        var heading = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 14) };
        heading.ColumnStyles.Add(new(SizeType.Absolute, 64)); heading.ColumnStyles.Add(new(SizeType.Percent, 100));
        heading.Controls.Add(new CloseSymbol { Size = new(48, 48), Margin = new(0, 6, 16, 0) }, 0, 0);
        var words = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var title = LabTheme.Label("Đóng tất cả client?", new Font("Segoe UI Semibold", 20)); title.Dock = DockStyle.Top; title.Height = 40;
        var subtitle = LabTheme.Label("Kết thúc các cửa sổ Roblox đang mở.", LabTheme.Body, LabTheme.Muted); subtitle.Dock = DockStyle.Fill; subtitle.AutoEllipsis = false;
        words.Controls.Add(subtitle); words.Controls.Add(title); heading.Controls.Add(words, 1, 0); root.Controls.Add(heading, 0, 0);

        var summary = new LabPanel { Dock = DockStyle.Fill, Padding = new(16), Margin = new(0, 0, 0, 14) };
        var count = LabTheme.Label(clientCount.ToString(System.Globalization.CultureInfo.InvariantCulture), new Font("Segoe UI Semibold", 26), LabTheme.Error);
        count.Dock = DockStyle.Left; count.Width = 68; count.TextAlign = ContentAlignment.MiddleLeft;
        var detail = new Panel { Dock = DockStyle.Fill, Padding = new(4, 3, 0, 0) };
        var countTitle = LabTheme.Label("Client sẽ được đóng", new Font("Segoe UI Semibold", 12)); countTitle.Dock = DockStyle.Top; countTitle.Height = 27;
        var countBody = LabTheme.Label("Bao gồm cửa sổ đang ẩn dưới khay hệ thống.", LabTheme.Small, LabTheme.Muted); countBody.Dock = DockStyle.Fill; countBody.AutoEllipsis = false;
        detail.Controls.Add(countBody); detail.Controls.Add(countTitle); summary.Controls.Add(detail); summary.Controls.Add(count); root.Controls.Add(summary, 0, 1);

        var notice = new Panel { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 14), Padding = new(0, 3, 0, 0) };
        var warning = LabTheme.Label("Các client này sẽ thoát game ngay.", LabTheme.Bold, LabTheme.Error); warning.Dock = DockStyle.Top; warning.Height = 27;
        var hint = LabTheme.Label("Hãy hoàn tất thao tác trong game trước khi đóng.", LabTheme.Small, LabTheme.Muted); hint.Dock = DockStyle.Fill; hint.AutoEllipsis = false;
        notice.Controls.Add(hint); notice.Controls.Add(warning); root.Controls.Add(notice, 0, 2);
        root.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = LabTheme.Stroke, Margin = Padding.Empty }, 0, 3);

        var footer = new Panel { Dock = DockStyle.Fill, Padding = new(0, 20, 0, 0), Margin = Padding.Empty };
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 284, FlowDirection = FlowDirection.LeftToRight, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
        cancel.Margin = new(0, 0, 12, 0); confirm.Margin = Padding.Empty;
        cancel.DialogResult = DialogResult.Cancel; cancel.TabIndex = 0;
        confirm.DialogResult = DialogResult.OK; confirm.TabIndex = 1; confirm.Destructive = true;
        buttons.Controls.AddRange([cancel, confirm]);
        var escape = LabTheme.Label(preview ? "Chỉ xem thử" : "Esc để hủy", LabTheme.Small, LabTheme.Muted); escape.Dock = DockStyle.Fill; escape.TextAlign = ContentAlignment.MiddleLeft;
        footer.Controls.Add(escape); footer.Controls.Add(buttons); root.Controls.Add(footer, 0, 4);
        AcceptButton = CancelButton = cancel;
        Shown += (_, _) => { ActiveControl = cancel; cancel.Focus(); };
        UiRendering.BufferTree(this);
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        int dark = LabTheme.IsLight ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int));
    }
    sealed class CloseSymbol : Control
    {
        internal CloseSymbol() { SetStyle(ControlStyles.UserPaint | ControlStyles.AllPaintingInWmPaint | ControlStyles.OptimizedDoubleBuffer, true); TabStop = false; AccessibleRole = AccessibleRole.None; }
        protected override void OnPaint(PaintEventArgs e)
        {
            e.Graphics.Clear(LabTheme.Background); e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var fill = new SolidBrush(UiMotion.Blend(LabTheme.Background, LabTheme.Error, .12f));
            e.Graphics.FillEllipse(fill, 1, 1, Width - 2, Height - 2);
            using var pen = new Pen(LabTheme.Error, 2) { StartCap = LineCap.Round, EndCap = LineCap.Round };
            float cx = Width / 2f, cy = Height / 2f;
            e.Graphics.DrawArc(pen, cx - 10, cy - 9, 20, 20, -52, 284);
            e.Graphics.DrawLine(pen, cx, cy - 12, cx, cy - 1);
        }
    }
}
