using System.Runtime.InteropServices;
using System.Drawing.Drawing2D;

namespace RobloxMultiLab;

internal sealed class ClientCard : LabPanel
{
    readonly Label title, state, memory, subtitle, limits;
    readonly LabButton show, minimize, size;
    public Panel PreviewArea { get; } = new() { BackColor = LabTheme.Background };
    readonly Label previewNote;
    readonly PictureBox avatar = new() { SizeMode = PictureBoxSizeMode.Zoom };
    string? accountName;
    readonly bool readOnly;
    bool busy;
    float hoverGlow;
    bool hovered;
    public ClientRow Row { get; private set; }
    public PerformanceRow? Performance { get; private set; }
    public ClientWindowTarget? Target { get; private set; }
    public ClientProcessTarget? ProcessTarget => Performance is { } p ? new(p.Pid, p.StartTicks) : null;
    public event Action<ClientCard, ClientWindowAction>? WindowAction;
    public event Action<ClientCard>? ResizeAction;
    public event Action<ClientCard>? RestoreSizeAction;
    public event Action<ClientCard>? ResourceAction;
    public event Action<ClientCard>? CloseAction;
    public ClientCard(ClientRow row, bool preview)
    {
        Row = row; readOnly = preview; Width = 395; Height = 332; Padding = Padding.Empty; Margin = new Padding(0, 0, 16, 16);
        title = LabTheme.Label("Roblox", LabTheme.Bold); title.SetBounds(16, 180, 160, 25);
        state = LabTheme.Label("", LabTheme.Small, LabTheme.Success); state.SetBounds(190, 183, 187, 22); state.TextAlign = ContentAlignment.MiddleRight;
        subtitle = LabTheme.Label("", LabTheme.Small, LabTheme.Muted); subtitle.SetBounds(16, 207, 360, 22);
        limits = LabTheme.Label("Không có giới hạn", LabTheme.Small, LabTheme.Muted); limits.SetBounds(16, 232, 360, 21);
        PreviewArea.SetBounds(12, 12, 371, 155); PreviewArea.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        previewNote = LabTheme.Label("Đang chuẩn bị ảnh cửa sổ", LabTheme.Small, LabTheme.Muted);
        previewNote.Dock = DockStyle.Fill; previewNote.TextAlign = ContentAlignment.MiddleCenter; PreviewArea.Controls.Add(previewNote);
        memory = LabTheme.Label("", LabTheme.Small, LabTheme.Muted); memory.SetBounds(16, 251, 365, 24);
        show = LabTheme.Button("Hiện cửa sổ", false, 118); show.SetBounds(16, 287, 118, 32);
        minimize = LabTheme.Button("Thu nhỏ", false, 94); minimize.SetBounds(142, 287, 94, 32);
        size = LabTheme.Button("•••", false, 40); size.SetBounds(340, 287, 40, 32); size.AccessibleName = "Thao tác client";
        show.Click += (_, _) => WindowAction?.Invoke(this, ClientWindowAction.Restore);
        minimize.Click += (_, _) => WindowAction?.Invoke(this, ClientWindowAction.Minimize);
        var menu = new LabContextMenu();
        size.Click += (_, _) => menu.Show(size, new Point(0, size.Height));
        var resource = menu.Items.Add("Giới hạn CPU / FPS", null, (_, _) => ResourceAction?.Invoke(this));
        var resize = menu.Items.Add("Giữ / bỏ giữ 320×240", null, (_, _) => ResizeAction?.Invoke(this));
        var focus = menu.Items.Add("Đưa lên trước", null, (_, _) => WindowAction?.Invoke(this, ClientWindowAction.Focus));
        var restoreSize = menu.Items.Add("Hoàn tác kích thước", null, (_, _) => RestoreSizeAction?.Invoke(this));
        menu.Items.Add(new ToolStripSeparator());
        var close = menu.Items.Add("Đóng client này", null, (_, _) => CloseAction?.Invoke(this)); close.ForeColor = LabTheme.Error;
        focus.Enabled = restoreSize.Enabled = resource.Enabled = resize.Enabled = close.Enabled = !preview; ContextMenuStrip = menu;
        avatar.SetBounds(16, 181, 38, 38); avatar.Visible = false;
        Controls.AddRange([title, state, subtitle, limits, PreviewArea, memory, show, minimize, size, avatar]);
        void Watch(Control control)
        {
            control.MouseEnter += (_, _) => Hover(true);
            control.MouseLeave += (_, _) => { if (!ClientRectangle.Contains(PointToClient(Cursor.Position))) Hover(false); };
            foreach (Control child in control.Controls) Watch(child);
        }
        Watch(this);
        Resize += (_, _) => Arrange();
    }
    void Hover(bool value)
    {
        if (hovered == value) return; hovered = value;
        if (!UiMotion.Expanded) { hoverGlow = 0; Invalidate(); return; }
        float from = hoverGlow, target = value ? 1 : 0;
        UiMotion.Animate(this, t => { hoverGlow = from + (target - from) * t; Invalidate(); }, 180, "card-hover");
    }
    protected override void OnHandleDestroyed(EventArgs e) { UiMotion.Forget(this); base.OnHandleDestroyed(e); }
    protected override void OnPaint(PaintEventArgs e)
    {
        base.OnPaint(e);
        if (hoverGlow <= .01f || !UiMotion.Expanded) return;
        e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;
        using var path = LabTheme.Rounded(new Rectangle(2, 2, Math.Max(1, Width - 5), Math.Max(1, Height - 5)), 14);
        using var halo = new Pen(Color.FromArgb((int)(hoverGlow * 24), LabTheme.Accent), 4);
        using var edge = new Pen(Color.FromArgb((int)(hoverGlow * 125), LabTheme.Accent), 1);
        e.Graphics.DrawPath(halo, path); e.Graphics.DrawPath(edge, path);
    }
    void Arrange()
    {
        state.Width = Math.Min(130, Width / 2); state.Left = Width - state.Width - 16;
        subtitle.Width = memory.Width = limits.Width = Width - 32;
        int half = (Width - 88) / 2;
        show.SetBounds(14, 287, half, 34); minimize.SetBounds(22 + half, 287, half, 34);
        size.SetBounds(Width - 52, 287, 38, 34);
    }
    public void UpdateRow(ClientRow row, PerformanceRow? performance)
    {
        Row = row; Performance = performance; Target = performance == null ? null : ClientWindows.Capture(performance);
        bool iconic = Target != null && ClientWindows.IsIconic(Target.Window);
        title.Text = accountName == null ? "Client " + row.Pid : "@" + accountName;
        subtitle.Text = accountName == null ? $"PID {row.Pid}   ·   Mở lúc {row.Started}" : $"Từ kho · PID {row.Pid} · {row.Started}";
        state.Text = Target == null ? "Chờ cửa sổ" : iconic ? "Đã thu nhỏ" : Native.IsWindowVisible(Target.Window) ? "Đang hiển thị" : "Đang ẩn";
        state.ForeColor = iconic || Target == null ? LabTheme.Amber : LabTheme.Success;
        memory.Text = performance == null ? "Chưa đọc được tài nguyên" : $"CPU {(performance.CpuPercent is double cpu ? cpu.ToString("0.0") + "%" : "—")}   ·   RAM {(performance.PrivateResidentMiB is double ram ? LabTheme.Memory(ram) : "—")}";
        bool holding = performance != null && WindowSizing.IsHolding(performance);
        size.Selected = holding;
        previewNote.Text = Target == null ? "Chưa tìm thấy cửa sổ client" : iconic ? "Cửa sổ đang thu xuống taskbar\nẢnh xem trước được tạm dừng" : "Ảnh xem trước không khả dụng";
        show.Enabled = minimize.Enabled = !readOnly && !busy && Target != null;
        size.Enabled = !readOnly && !busy && ProcessTarget != null;
        AccessibleName = $"Roblox PID {row.Pid}, {state.Text}";
    }
    public void SetLimits(string text) { limits.Text = text is "" or "Không có" ? "Không có giới hạn riêng" : text; }
    internal void SetAccount(CookieAccount? account, Bitmap? image)
    {
        accountName = account?.Username; avatar.Visible = account != null;
        if (!ReferenceEquals(avatar.Image, image)) avatar.Image = image;
        title.Left = subtitle.Left = account == null ? 16 : 66;
        title.Width = account == null ? 160 : Math.Max(80, state.Left - 70);
        subtitle.Width = Width - subtitle.Left - 16;
        title.Text = accountName == null ? "Client " + Row.Pid : "@" + accountName;
    }
    public bool CanPreview => Target != null && Native.IsWindowVisible(Target.Window) && !ClientWindows.IsIconic(Target.Window);
    internal void SetBusy(bool value)
    {
        busy = value; show.Enabled = minimize.Enabled = !readOnly && !busy && Target != null;
        size.Enabled = !readOnly && !busy && ProcessTarget != null;
        if (ContextMenuStrip != null) foreach (ToolStripItem item in ContextMenuStrip.Items) item.Enabled = !readOnly && !busy;
    }
}
