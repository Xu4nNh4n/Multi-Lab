namespace RobloxMultiLab;

internal sealed class MemoryForm : Form
{
    readonly ListView table = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = true, AccessibleName = "Bộ nhớ và cửa sổ client" };
    readonly Label note = new() { Dock = DockStyle.Fill, AutoSize = false };
    readonly LabComboBox sizes = new() { Width = 150, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Kích thước client" };
    readonly TextBox result = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, AccessibleName = "Kết quả thử tối ưu" };
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    readonly List<string> lines = [];
    readonly string logPath;
    string signature = "";

    public MemoryForm()
    {
        Text = "RAM & cửa sổ • Roblox Multi Lab"; Font = new Font("Segoe UI", 10);
        ClientSize = new Size(860, 510); MinimumSize = new Size(860, 530); StartPosition = FormStartPosition.CenterScreen;
        BackColor = Color.FromArgb(242, 245, 249);
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp");
        Directory.CreateDirectory(folder); logPath = Path.Combine(folder, "memory-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".log");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), RowCount = 5, ColumnCount = 1 };
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 66)); layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50));
        layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 92)); layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 65));
        layout.RowStyles.Add(new RowStyle(SizeType.Percent, 50)); Controls.Add(layout);
        note.Text = "RAM & CỬA SỔ ROBLOX\nRAM riêng không gồm trang dùng chung. RAM tổng gồm cả trang dùng chung. Commit là bộ nhớ đã cấp phát, chưa phải RAM vật lý.";
        layout.Controls.Add(note);
        foreach (var item in new[] { ("PID", 70), ("RAM riêng MiB", 135), ("RAM tổng MiB", 135), ("Commit MiB", 135), ("Client px", 120), ("Bắt đầu", 110) }) table.Columns.Add(item.Item1, item.Item2);
        layout.Controls.Add(table);
        var controls = new FlowLayoutPanel { Dock = DockStyle.Fill };
        sizes.Items.AddRange(["320 × 240", "480 × 270", "640 × 360", "800 × 600"]); sizes.SelectedIndex = 0;
        controls.Controls.Add(sizes);
        Button Add(string text, Action action)
        {
            var button = new Button { Text = text, AutoSize = true, Height = 35, Padding = new Padding(4) };
            button.Click += (_, _) => Try(action); controls.Controls.Add(button); return button;
        }
        Add("Giữ kích thước đã chọn", ResizeSelected);
        Add("Bỏ giữ kích thước", () => { foreach (var row in Selected()) WindowSizing.StopHolding(row); Log("Đã bỏ giữ kích thước client đã chọn."); });
        Add("Khôi phục kích thước", () => { foreach (var row in Selected()) Log(WindowSizing.Restore(row)); RefreshRows(); });
        Add("Lưu cấu hình nhẹ", () =>
        {
            string backup = LightSettings.Apply();
            Log("Đã lưu Quality 1, Performance, 30 FPS. Bản sao cấu hình cũ: " + backup);
            Log("Áp dụng ở lần khởi động sau. Client đang chạy có thể ghi đè cấu hình khi thoát. Giới hạn FPS chủ yếu giảm CPU/GPU.");
        });
        layout.Controls.Add(controls);
        layout.Controls.Add(new Label { Dock = DockStyle.Fill,
            Text = "Chọn một hoặc nhiều client rồi thử thu nhỏ. Roblox có thể giới hạn kích thước; xem kết quả thực tế.\nThu nhỏ không bảo đảm giảm RAM. Tool không ép dọn working set hoặc đóng game.\nCấu hình nhẹ có bản sao lưu và sẽ được dùng khi mở lại Roblox." });
        layout.Controls.Add(result);
        timer.Tick += (_, _) => Try(RefreshRows); Shown += (_, _) => { Try(RefreshRows); timer.Start(); };
        FormClosed += (_, _) => { timer.Stop(); timer.Dispose(); };
    }
    IEnumerable<PerformanceRow> Selected()
    {
        if (table.SelectedItems.Count == 0) throw new InvalidOperationException("Chọn client trong bảng trước.");
        return table.SelectedItems.Cast<ListViewItem>().Select(item => (PerformanceRow)item.Tag!).ToArray();
    }
    void ResizeSelected()
    {
        var options = new[] { (320, 240), (480, 270), (640, 360), (800, 600) };
        var size = options[sizes.SelectedIndex];
        foreach (var row in Selected()) Log(WindowSizing.Resize(row, size.Item1, size.Item2));
        RefreshRows();
    }
    void RefreshRows()
    {
        WindowSizing.MaintainRequested(Log);
        var rows = WindowSizing.Scan();
        string next = string.Join(",", rows.Select(r => r.Pid));
        if (next != signature)
        {
            table.Items.Clear(); foreach (var row in rows) table.Items.Add(new ListViewItem([row.Pid.ToString(), "", "", "", "", ""]) { Tag = row });
            signature = next;
        }
        foreach (ListViewItem item in table.Items)
        {
            var row = rows.Single(r => r.Pid.ToString() == item.Text); item.Tag = row;
            item.SubItems[1].Text = row.PrivateResidentMiB?.ToString("F1") ?? "—";
            item.SubItems[2].Text = row.ResidentMiB.ToString("F1"); item.SubItems[3].Text = row.CommitMiB.ToString("F1");
            item.SubItems[4].Text = row.Width + "×" + row.Height; item.SubItems[5].Text = new DateTime(row.StartTicks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss");
        }
    }
    void Try(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or IOException or UnauthorizedAccessException or System.Xml.XmlException)
        { Log(ex.Message); }
    }
    void Log(string text)
    {
        string line = DateTimeOffset.Now.ToString("O") + " " + text; lines.Add(line);
        if (lines.Count > 100) lines.RemoveAt(0); result.Text = string.Join(Environment.NewLine, lines);
        try { File.AppendAllText(logPath, line + Environment.NewLine); } catch (IOException) { }
    }
}
