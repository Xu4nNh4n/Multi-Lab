using System.Drawing.Drawing2D;

namespace RobloxMultiLab;

internal sealed class LabContextMenu : ContextMenuStrip
{
    public LabContextMenu()
    {
        Font = LabTheme.Body; Padding = new(6); ShowImageMargin = false; ShowCheckMargin = false;
        BackColor = LabTheme.Surface; ForeColor = LabTheme.Text; Renderer = new MenuRenderer();
    }
    protected override void OnItemAdded(ToolStripItemEventArgs e)
    {
        base.OnItemAdded(e);
        if (e.Item is ToolStripMenuItem item) { item.Padding = new(12, 7, 12, 7); item.Margin = new(0, 1, 0, 1); }
    }
    protected override void OnOpening(System.ComponentModel.CancelEventArgs e)
    { BackColor = LabTheme.Surface; ForeColor = LabTheme.Text; base.OnOpening(e); }
    sealed class MenuRenderer : ToolStripProfessionalRenderer
    {
        public MenuRenderer() { RoundedEdges = false; }
        protected override void OnRenderToolStripBackground(ToolStripRenderEventArgs e) => e.Graphics.Clear(LabTheme.Surface);
        protected override void OnRenderToolStripBorder(ToolStripRenderEventArgs e)
        {
            using var border = new Pen(LabTheme.Stroke);
            e.Graphics.DrawRectangle(border, 0, 0, e.ToolStrip.Width - 1, e.ToolStrip.Height - 1);
        }
        protected override void OnRenderMenuItemBackground(ToolStripItemRenderEventArgs e)
        {
            if (!e.Item.Selected || !e.Item.Enabled) return;
            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
            using var path = LabTheme.Rounded(new Rectangle(1, 0, Math.Max(10, e.Item.Width - 2), Math.Max(10, e.Item.Height - 1)), 6);
            using var fill = new SolidBrush(LabTheme.AccentDim); e.Graphics.FillPath(fill, path);
        }
        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        { e.TextColor = !e.Item.Enabled ? LabTheme.Muted : e.Item.ForeColor == LabTheme.Error ? LabTheme.Error : LabTheme.Text; base.OnRenderItemText(e); }
        protected override void OnRenderSeparator(ToolStripSeparatorRenderEventArgs e)
        { using var pen = new Pen(LabTheme.Stroke); e.Graphics.DrawLine(pen, 10, e.Item.Height / 2, e.Item.Width - 10, e.Item.Height / 2); }
        protected override void OnRenderArrow(ToolStripArrowRenderEventArgs e)
        { e.ArrowColor = LabTheme.Muted; base.OnRenderArrow(e); }
    }
}
