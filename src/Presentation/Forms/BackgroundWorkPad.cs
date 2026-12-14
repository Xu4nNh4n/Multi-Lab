namespace RobloxMultiLab;

internal sealed class BackgroundWorkPad : Form
{
    readonly TextBox typing = new() { Multiline = true, Dock = DockStyle.Top, Height = 130, Font = new Font("Consolas", 13), AccessibleName = "Ô gõ kiểm thử nền", ScrollBars = ScrollBars.Vertical };
    readonly LabComboBox selected = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 220, AccessibleName = "PID xem ảnh không lấy focus" };
    readonly Panel preview = new() { Dock = DockStyle.Fill, BackColor = LabTheme.Background };
    readonly Label status = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    DwmPreview? picture;
    bool menuOpen;
    List<PerformanceRow> rows = [];
    public BackgroundWorkPad()
    {
        Text = "Bàn thử nền • Roblox Multi Lab"; ClientSize = new(1100, 850); MinimumSize = new(900, 700);
        BackColor = LabTheme.Background; ForeColor = LabTheme.Text; Font = LabTheme.Body; StartPosition = FormStartPosition.CenterScreen;
        var title = LabTheme.Label("Gõ ở đây để kiểm tra. Ảnh game bên dưới dùng DWM, không chuyển focus sang Roblox.", LabTheme.Bold); title.Dock = DockStyle.Top; title.Height = 48;
        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 45 }; bar.Controls.Add(selected);
        var hint = LabTheme.Label("Chọn PID để xem trạng thái game. Nội dung bạn gõ không được ghi vào log.", LabTheme.Small, LabTheme.Muted); hint.AutoSize = true; hint.Margin = new(10); bar.Controls.Add(hint);
        status.Dock = DockStyle.Bottom; status.Height = 35;
        Controls.Add(preview); Controls.Add(bar); Controls.Add(typing); Controls.Add(title); Controls.Add(status);
        selected.SelectedIndexChanged += (_, _) => UpdatePreview();
        selected.DropDown += (_, _) => { menuOpen = true; UpdatePreview(); };
        selected.DropDownClosed += (_, _) => { menuOpen = false; UpdatePreview(); };
        timer.Tick += (_, _) => UpdatePreview(); Shown += (_, _) => { RefreshRows(); timer.Start(); typing.Focus(); };
        Resize += (_, _) => UpdatePreview(); Move += (_, _) => UpdatePreview();
        FormClosed += (_, _) => { timer.Stop(); timer.Dispose(); picture?.Dispose(); };
        UiRendering.BufferTree(this);
    }
    void RefreshRows()
    {
        rows = WindowSizing.Scan(); selected.Items.Clear(); foreach (var row in rows) selected.Items.Add("PID " + row.Pid);
        if (rows.Count > 0) selected.SelectedIndex = 0;
    }
    void UpdatePreview()
    {
        if (!IsHandleCreated || selected.SelectedIndex < 0 || selected.SelectedIndex >= rows.Count) return;
        var identity = rows[selected.SelectedIndex];
        var row = WindowSizing.Scan().FirstOrDefault(r => r.Pid == identity.Pid && r.StartTicks == identity.StartTicks);
        var target = row == null ? null : ClientWindows.Capture(row);
        if (picture?.Source != target?.Window) { picture?.Dispose(); picture = target == null ? null : new DwmPreview(Handle, target.Window); }
        bool visible = !menuOpen && Visible && WindowState != FormWindowState.Minimized && target != null && !ClientWindows.IsIconic(target.Window);
        picture?.Place(new Rectangle(PointToClient(preview.PointToScreen(Point.Empty)), preview.ClientSize), visible, new(row?.Width ?? 0, row?.Height ?? 0));
        status.Text = $"Đã gõ {typing.TextLength} ký tự · foreground HWND {ClientWindows.GetForegroundWindow().ToInt64()} · {(visible ? "Ảnh live" : "Không có ảnh / client đang thu nhỏ")}";
    }
}
