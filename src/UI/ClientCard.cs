using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class ClientCard : LabPanel
{
    readonly Label title, state, memory, subtitle, limits;
    readonly LabButton show, minimize, size;
    public Panel PreviewArea { get; } = new() { BackColor = LabTheme.Background };
    readonly Label previewNote;
    readonly bool readOnly;
    bool busy;
    public ClientRow Row { get; private set; }
    public PerformanceRow? Performance { get; private set; }
    public ClientWindowTarget? Target { get; private set; }
    public event Action<ClientCard, ClientWindowAction>? WindowAction;
    public event Action<ClientCard>? ResizeAction;
    public event Action<ClientCard>? RestoreSizeAction;
    public event Action<ClientCard>? ResourceAction;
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
        focus.Enabled = restoreSize.Enabled = resource.Enabled = resize.Enabled = !preview; ContextMenuStrip = menu;
        Controls.AddRange([title, state, subtitle, limits, PreviewArea, memory, show, minimize, size]);
        Resize += (_, _) => Arrange();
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
        title.Text = "Client " + row.Pid;
        subtitle.Text = $"PID {row.Pid}   ·   Mở lúc {row.Started}";
        state.Text = Target == null ? "Chờ cửa sổ" : iconic ? "Đã thu nhỏ" : Native.IsWindowVisible(Target.Window) ? "Đang hiển thị" : "Đang ẩn";
        state.ForeColor = iconic || Target == null ? LabTheme.Amber : LabTheme.Success;
        memory.Text = performance == null ? "Chưa đọc được tài nguyên" : $"CPU {(performance.CpuPercent is double cpu ? cpu.ToString("0.0") + "%" : "—")}   ·   RAM {(performance.PrivateResidentMiB is double ram ? LabTheme.Memory(ram) : "—")}";
        bool holding = performance != null && WindowSizing.IsHolding(performance);
        size.Selected = holding;
        previewNote.Text = Target == null ? "Chưa tìm thấy cửa sổ client" : iconic ? "Cửa sổ đang thu xuống taskbar\nẢnh xem trước được tạm dừng" : "Ảnh xem trước không khả dụng";
        show.Enabled = minimize.Enabled = size.Enabled = !readOnly && !busy && Target != null;
        AccessibleName = $"Roblox PID {row.Pid}, {state.Text}";
    }
    public void SetLimits(string text) { limits.Text = text is "" or "Không có" ? "Không có giới hạn riêng" : text; }
    public bool CanPreview => Target != null && Native.IsWindowVisible(Target.Window) && !ClientWindows.IsIconic(Target.Window);
    internal void SetBusy(bool value)
    {
        busy = value; show.Enabled = minimize.Enabled = size.Enabled = !readOnly && !busy && Target != null;
        if (ContextMenuStrip != null) foreach (ToolStripItem item in ContextMenuStrip.Items) item.Enabled = !readOnly && !busy;
    }
}

internal sealed class DwmPreview : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Props
    {
        public uint Flags; public Rect Destination, Source; public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref Props properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    IntPtr handle;
    Rectangle lastArea;
    bool lastVisible, placed;
    public IntPtr Source { get; }
    public bool Registered => handle != IntPtr.Zero;
    public DwmPreview(IntPtr destination, IntPtr source)
    {
        Source = source;
        if (DwmRegisterThumbnail(destination, source, out handle) != 0) handle = IntPtr.Zero;
    }
    public void Place(Rectangle area, bool visible, Size source)
    {
        if (handle == IntPtr.Zero) return;
        if (source.Width > 0 && source.Height > 0 && area.Width > 0 && area.Height > 0)
        {
            double scale = Math.Min((double)area.Width / source.Width, (double)area.Height / source.Height);
            var fit = new Size((int)(source.Width * scale), (int)(source.Height * scale));
            area = new Rectangle(area.X + (area.Width - fit.Width) / 2, area.Y + (area.Height - fit.Height) / 2, fit.Width, fit.Height);
        }
        if (placed && lastArea == area && lastVisible == visible) return;
        var props = new Props { Flags = 1 | 4 | 8 | 16, Destination = new Rect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom }, Opacity = 255, Visible = visible, ClientOnly = true };
        if (DwmUpdateThumbnailProperties(handle, ref props) == 0) { lastArea = area; lastVisible = visible; placed = true; }
    }
    public void Dispose() { if (handle != IntPtr.Zero) DwmUnregisterThumbnail(handle); handle = IntPtr.Zero; }
}
