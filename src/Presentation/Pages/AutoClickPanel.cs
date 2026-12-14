namespace RobloxMultiLab;

internal sealed class AutoClickPanel : UserControl
{
    readonly DataGridView points = new();
    readonly LabNumericUpDown delay = new() { Minimum = 50, Maximum = 3600000, Value = 500, Width = 110, AccessibleName = "Chờ sau điểm mới (ms)" };
    readonly LabNumericUpDown rounds = new() { Minimum = 0, Maximum = 100000, Value = 0, Width = 100, AccessibleName = "Số vòng (0 là liên tục)" };
    readonly LabComboBox button = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, AccessibleName = "Nút chuột Auto Click" };
    readonly CheckBox minimize = new LabCheckBox { Text = "Thu nhỏ tool khi chọn / chạy", Checked = true, AutoSize = true };
    readonly Label status = LabTheme.Label("Đang tắt · F6 ghi điểm, F7 xong, F8 chạy/dừng, F9 dừng khẩn cấp.", LabTheme.Bold, LabTheme.Accent);
    readonly LabButton capture = LabTheme.Button("Chọn điểm · F6", true, 165), start = LabTheme.Button("Chạy · F8", true, 140), stop = LabTheme.Button("Dừng · F9", false, 135);
    readonly List<Control> editing = [];
    readonly ClickPlanStore store;
    readonly IClickDesktop desktop;
    readonly bool preview;
    ClickHotkeys? hotkeys;
    CancellationTokenSource? cancellation;
    Task active = Task.CompletedTask;
    bool capturing, running, closing;
    internal bool IsRunning => running;
    internal event Action? Starting;

    internal AutoClickPanel(bool preview = false, IClickDesktop? desktop = null, ClickPlanStore? store = null)
    {
        this.preview = preview; this.desktop = desktop ?? new WindowsClickDesktop();
        this.store = store ?? new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "auto-click.json"));
        Dock = DockStyle.Fill; BackColor = LabTheme.Background; Font = LabTheme.Body;
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5 };
        foreach (var row in new[] { new RowStyle(SizeType.Absolute, 68), new(SizeType.Absolute, 92), new(SizeType.Absolute, 56), new(SizeType.Percent, 100), new(SizeType.Absolute, 56) }) layout.RowStyles.Add(row);
        var guide = LabTheme.Label("1  Bấm Chọn điểm → đưa chuột tới điểm cần bấm → F6 để ghi thêm. F7 để kết thúc chọn.\n2  Sửa thứ tự / thời gian chờ trong bảng → F8 để chạy. F9 dừng ở mọi cửa sổ.", LabTheme.Body, LabTheme.Muted); guide.Dock = DockStyle.Fill; layout.Controls.Add(guide);
        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
        void Caption(string text, int width) { var l = LabTheme.Label(text, LabTheme.Small); l.Size = new(width, 35); l.TextAlign = ContentAlignment.MiddleLeft; options.Controls.Add(l); }
        Caption("Chờ điểm mới (ms)", 135); options.Controls.Add(delay); Caption("Nút chuột", 78);
        button.Items.AddRange(["Chuột trái", "Chuột phải"]); button.SelectedIndex = 0; options.Controls.Add(button);
        Caption("Số vòng · 0 = liên tục", 155); options.Controls.Add(rounds); options.Controls.Add(minimize); layout.Controls.Add(options);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
        capture.Click += (_, _) => BeginCapture(); start.Click += (_, _) => Toggle(); stop.Click += (_, _) => StopFromHost();
        actions.Controls.AddRange([capture, start, stop]);
        var save = LabTheme.Button("Lưu danh sách", false, 145); save.Click += (_, _) => Try(() => { this.store.Save(ReadPlan()); status.Text = "Đã lưu danh sách điểm trên máy này."; }); actions.Controls.Add(save);
        var pad = LabTheme.Button("Bàn thử click", false, 145); pad.Click += (_, _) => { var form = new ClickTestPad(); form.Show(); }; actions.Controls.Add(pad); layout.Controls.Add(actions);
        points.Dock = DockStyle.Fill; points.AllowUserToAddRows = points.AllowUserToDeleteRows = false; points.RowHeadersVisible = false;
        points.MultiSelect = false; points.SelectionMode = DataGridViewSelectionMode.FullRowSelect;
        points.BackgroundColor = LabTheme.Surface; points.BorderStyle = BorderStyle.None; points.GridColor = LabTheme.Stroke;
        points.DefaultCellStyle = new() { BackColor = LabTheme.Surface, ForeColor = LabTheme.Text, SelectionBackColor = LabTheme.AccentDim, SelectionForeColor = LabTheme.Text, Padding = new(8, 2, 8, 2) };
        points.ColumnHeadersDefaultCellStyle = new() { BackColor = LabTheme.Raised, ForeColor = LabTheme.Text, Font = LabTheme.Bold };
        points.EnableHeadersVisualStyles = false; points.ColumnHeadersHeight = 40; points.RowTemplate.Height = 36; points.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        foreach (string name in new[] { "Thứ tự", "X màn hình", "Y màn hình", "Chờ sau click (ms)" }) points.Columns.Add(name, name);
        points.Columns[0].ReadOnly = true; points.AccessibleName = "Các điểm Auto Click"; layout.Controls.Add(points);
        var bottom = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var up = LabTheme.Button("Lên", false, 62); up.Click += (_, _) => MovePoint(-1);
        var down = LabTheme.Button("Xuống", false, 76); down.Click += (_, _) => MovePoint(1);
        var remove = LabTheme.Button("Bỏ điểm", false, 100); remove.Click += (_, _) => { if (points.CurrentRow != null) points.Rows.Remove(points.CurrentRow); NumberRows(); };
        status.Size = new(690, 48); bottom.Controls.AddRange([up, down, remove, status]); layout.Controls.Add(bottom); Controls.Add(layout);
        bottom.SizeChanged += (_, _) => status.Width = Math.Max(200, bottom.ClientSize.Width - 270);
        editing.AddRange([options, capture, save, pad, up, down, remove]);
        Load += (_, _) =>
        {
            if (!preview) { hotkeys = new(OnHotkey); EnableIdleHotkeys(); }
            Try(() => { var plan = this.store.Load(); if (plan == null) return; foreach (var p in plan.Points) AddPoint(p); button.SelectedIndex = (int)plan.Button; rounds.Value = plan.Rounds; }); UpdateControls();
        };
        VisibleChanged += (_, _) =>
        {
            if (Visible) EnableIdleHotkeys();
            else if (!running && !capturing) hotkeys?.Remove(0x77, 0x78);
        };
        UiRendering.BufferTree(this);
    }
    void Try(Action action)
    { try { action(); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException or InvalidOperationException or ArgumentException or FormatException or OverflowException) { status.Text = ex.Message; } }
    void EnableIdleHotkeys()
    { if (!preview && Visible && hotkeys != null && !hotkeys.Require(0x77, 0x78)) status.Text = "F8/F9 đang được app khác dùng. Đóng app đó trước khi chạy Auto Click."; }
    void OnHotkey(int key)
    {
        if (closing) return;
        if (key == 0x78) StopFromHost();
        else if (key == 0x76 && capturing) FinishCapture();
        else if (key == 0x75 && capturing) Try(() => { if (points.Rows.Count >= 200) throw new InvalidOperationException("Đã đủ 200 điểm."); var p = ClickScreenGeometry.CursorPoint(); AddPoint(new(p.X, p.Y, (int)delay.Value)); status.Text = $"Đã ghi {points.Rows.Count} điểm · F6 thêm, F7 xong."; });
        else if (key == 0x77 && (running || (Visible && !capturing))) Toggle();
    }
    void AddPoint(ClickPoint p) => points.Rows.Add(points.Rows.Count + 1, p.X, p.Y, p.WaitMs);
    void NumberRows() { foreach (DataGridViewRow row in points.Rows) row.Cells[0].Value = row.Index + 1; }
    void MovePoint(int step)
    {
        if (points.CurrentRow is not { } row || row.Index + step < 0 || row.Index + step >= points.Rows.Count) return;
        int a = row.Index, b = a + step;
        for (int i = 1; i < 4; i++) (points.Rows[a].Cells[i].Value, points.Rows[b].Cells[i].Value) = (points.Rows[b].Cells[i].Value, points.Rows[a].Cells[i].Value);
        points.CurrentCell = points.Rows[b].Cells[1];
    }
    ClickPlan ReadPlan()
    {
        points.EndEdit(); var result = new ClickPlan(points.Rows.Cast<DataGridViewRow>().Select(r => new ClickPoint(Convert.ToInt32(r.Cells[1].Value), Convert.ToInt32(r.Cells[2].Value), Convert.ToInt32(r.Cells[3].Value))).ToArray(), (ClickButton)button.SelectedIndex, (int)rounds.Value);
        result.Validate(); return result;
    }
    void BeginCapture()
    {
        if (preview || running || closing) return;
        if (hotkeys?.Require(0x75, 0x76, 0x78) != true) { status.Text = "Không đăng ký được F6/F7/F9. Chưa bắt đầu chọn điểm."; return; }
        capturing = true; status.Text = "Đưa chuột tới vị trí muốn bấm → F6 ghi điểm. F7 kết thúc, F9 hủy chọn."; UpdateControls();
        if (minimize.Checked && FindForm() is { } form) form.WindowState = FormWindowState.Minimized;
    }
    void FinishCapture()
    {
        capturing = false; hotkeys?.Remove(0x75, 0x76); UpdateControls(); status.Text = $"Đã chọn {points.Rows.Count} điểm. F8 chạy, F9 dừng.";
        if (FindForm() is { } form) { form.Show(); form.WindowState = FormWindowState.Normal; form.Activate(); }
    }
    void Toggle()
    {
        if (running) { StopFromHost(); return; }
        if (preview || capturing || closing || !active.IsCompleted) return;
        Try(() =>
        {
            var plan = ReadPlan();
            if (plan.Points.Any(p => !desktop.Screens.Any(s => s.Contains(p.X, p.Y)))) throw new InvalidOperationException("Có điểm ngoài màn hình. Chọn lại tọa độ.");
            if (hotkeys?.Require(0x77, 0x78) != true) throw new InvalidOperationException("F8/F9 đang được app khác dùng. Chưa phát click.");
            Starting?.Invoke(); cancellation?.Dispose(); cancellation = new(); running = true; UpdateControls();
            if (minimize.Checked && FindForm() is { } form) form.WindowState = FormWindowState.Minimized;
            active = Run(plan, cancellation.Token);
        });
    }
    async Task Run(ClickPlan plan, CancellationToken token)
    {
        try
        {
            for (int second = 3; second > 0; second--) { status.Text = $"Bắt đầu sau {second} giây · F9 để dừng."; await desktop.Delay(1000, token); }
            await ClickSequence.Run(plan, desktop, token, (count, index) => status.Text = $"Đã click {count} lần · điểm {index + 1}/{plan.Points.Length} · F9 dừng.");
            status.Text = "Đã chạy xong số vòng đã chọn.";
        }
        catch (OperationCanceledException) { status.Text = "Đã dừng Auto Click."; }
        catch (Exception ex) { status.Text = "Đã dừng: " + ex.Message; }
        finally { running = false; UpdateControls(); if (!Visible) hotkeys?.Remove(0x77, 0x78); }
    }
    internal void StopFromHost()
    { cancellation?.Cancel(); if (capturing) { FinishCapture(); status.Text = "Đã dừng chọn điểm. Các điểm đã ghi vẫn giữ nguyên."; } }
    internal async Task StopForLoginAsync() { StopFromHost(); await active; }
    internal async Task ShutdownAsync() { closing = true; cancellation?.Cancel(); capturing = false; hotkeys?.Dispose(); hotkeys = null; await active; }
    void UpdateControls()
    { foreach (var c in editing) c.Enabled = !running && !capturing && !preview; points.ReadOnly = running || capturing || preview; start.Enabled = !preview && !running && !capturing; stop.Enabled = running || capturing; }
    protected override void Dispose(bool disposing)
    { if (disposing) { closing = true; cancellation?.Cancel(); hotkeys?.Dispose(); hotkeys = null; cancellation?.Dispose(); } base.Dispose(disposing); }
}
internal sealed class ClickTestPad : Form
{
    readonly Label count = LabTheme.Label("A: 0   B: 0", LabTheme.Heading);
    int a, b;
    internal ClickTestPad()
    {
        Text = "Multi Lab · bàn thử Auto Click"; ClientSize = new(640, 260); Font = LabTheme.Body; BackColor = LabTheme.Background;
        var first = LabTheme.Button("Điểm A", true, 230); first.SetBounds(30, 65, 230, 90); first.Click += (_, _) => { a++; count.Text = $"A: {a}   B: {b}"; };
        var second = LabTheme.Button("Điểm B", true, 230); second.SetBounds(360, 65, 230, 90); second.Click += (_, _) => { b++; count.Text = $"A: {a}   B: {b}"; };
        count.SetBounds(30, 175, 580, 60); Controls.AddRange([first, second, count]);
        var note = LabTheme.Label("Chọn tâm A và B để thử. Đây là bộ đếm thử cục bộ.", LabTheme.Small, LabTheme.Muted); note.SetBounds(30, 14, 580, 38); Controls.Add(note);
    }
}
