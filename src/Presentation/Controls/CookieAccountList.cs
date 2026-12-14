using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed class CookieAccountList : ListBox
{
    [System.ComponentModel.DesignerSerializationVisibility(System.ComponentModel.DesignerSerializationVisibility.Hidden)]
    internal AccountAvatars? Avatars { get; init; }
    internal CookieAccountList() { DrawMode = DrawMode.OwnerDrawFixed; ItemHeight = 78; }
    protected override void OnDrawItem(DrawItemEventArgs e)
    {
        if (e.Index < 0 || e.Index >= Items.Count || Items[e.Index] is not CookieAccount account) return;
        bool selected = (e.State & DrawItemState.Selected) != 0;
        using var background = new SolidBrush(selected ? LabTheme.AccentDim : LabTheme.Surface); e.Graphics.FillRectangle(background, e.Bounds);
        var imageArea = new Rectangle(e.Bounds.Left + 12, e.Bounds.Top + 13, 50, 50);
        var clip = e.Graphics.Save(); e.Graphics.SmoothingMode = System.Drawing.Drawing2D.SmoothingMode.AntiAlias;
        using (var circle = new System.Drawing.Drawing2D.GraphicsPath())
        {
            circle.AddEllipse(imageArea); e.Graphics.SetClip(circle);
            if (Avatars?.Peek(account.UserId) is { } avatar) e.Graphics.DrawImage(avatar, imageArea);
            else { using var fill = new SolidBrush(LabTheme.Raised); e.Graphics.FillEllipse(fill, imageArea); }
        }
        e.Graphics.Restore(clip);
        if (Avatars?.Peek(account.UserId) == null) TextRenderer.DrawText(e.Graphics, account.Username[..1].ToUpperInvariant(), LabTheme.Bold, imageArea, LabTheme.Muted, TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter);
        if (selected) { using var stripe = new SolidBrush(LabTheme.Accent); e.Graphics.FillRectangle(stripe, e.Bounds.Left + 2, e.Bounds.Top + 14, 3, e.Bounds.Height - 28); }
        int width = Math.Max(0, e.Bounds.Width - 88);
        TextRenderer.DrawText(e.Graphics, "@" + account.Username, LabTheme.Bold, new Rectangle(e.Bounds.Left + 76, e.Bounds.Top + 12, width, 25), LabTheme.Text, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        string note = account.Status == "ready" ? account.PlaceId is { } id ? "Đã lưu phiên · Game " + id : "Đã lưu phiên · Mở Home" : "Phiên cần kiểm tra · chưa kết luận cookie hết hạn";
        TextRenderer.DrawText(e.Graphics, note, LabTheme.Small, new Rectangle(e.Bounds.Left + 76, e.Bounds.Top + 40, width, 24), account.Status == "ready" ? LabTheme.Muted : LabTheme.Amber, TextFormatFlags.EndEllipsis | TextFormatFlags.SingleLine);
        if (Focused && selected) e.DrawFocusRectangle();
    }
}
