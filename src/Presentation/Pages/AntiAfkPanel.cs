using System.Diagnostics;

namespace RobloxMultiLab;

internal sealed class AntiAfkPanel : UserControl
{
    readonly IAfkDesktop desktop = new WindowsAfkDesktop();
    readonly AntiAfkPulse pulse;
    bool background;
    AfkProtocol foregroundProtocol = AfkProtocol.EscapeDouble;
    readonly LabComboBox mode = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 630, AccessibleName = "Chế độ anti-AFK" };
    readonly AfkClientPauses pauses = new();
    readonly LabButton pauseClient = LabTheme.Button("Tạm dừng client", false, 175), resumeClient = LabTheme.Button("Tiếp tục client", false, 175);
    readonly Label explanation = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly Label heading = LabTheme.Label("", LabTheme.Heading);
    readonly Label activity = LabTheme.Label("Đang tắt", LabTheme.Small, LabTheme.Muted);
    readonly Action synchronizeMode;
    CancellationTokenSource? clientCancellation;
    (int Pid, long Start)? currentClient;
    readonly BackgroundAfkPulse backgroundPulse = new(new WindowsBackgroundDesktop());
    readonly BackgroundFocusAudit focusAudit;
    readonly LabComboBox variants = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 540, AccessibleName = "Cách gửi nền thử nghiệm" };
    readonly Dictionary<(int Pid, long Start), BackgroundProtocol> assignments = [];
    BackgroundWorkPad? workPad;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 2000 };
    readonly ListView clients = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, CheckBoxes = true, HideSelection = false, AccessibleName = "Client tham gia anti-AFK" };
    readonly CheckBox consent = new LabCheckBox { AutoSize = true, Text = "Cho phép đổi focus ngắn khi tôi không dùng máy", ForeColor = LabTheme.Text };
    readonly LabNumericUpDown interval = new() { Minimum = 1, Maximum = 10, Value = 5, Width = 80, AccessibleName = "Chu kỳ anti-AFK (phút)" };
    readonly Label status = LabTheme.Label("Đang tắt. Chọn client và cho phép đổi focus trước khi bật.", LabTheme.Bold, LabTheme.Amber);
    readonly LabButton start = LabTheme.Button("Bật anti-AFK", true, 154), stop = LabTheme.Button("Dừng", false, 100);
    readonly TextBox journal = new() { Dock = DockStyle.Fill, Multiline = true, ReadOnly = true, ScrollBars = ScrollBars.Vertical, BackColor = LabTheme.Surface, ForeColor = LabTheme.Muted, BorderStyle = BorderStyle.None, AccessibleName = "Nhật ký anti-AFK" };
    readonly Dictionary<(int Pid, long Start), long> due = [];
    readonly Dictionary<(int Pid, long Start), string> last = [];
    readonly List<string> lines = [];
    readonly string logPath;
    Task activeTick = Task.CompletedTask;
    CancellationTokenSource? cancellation;
    bool enabled, busy, closing, resourcesDisposed;
    public event Action? HideRequested;
    internal event Action? Starting;
    internal bool IsRunning => enabled;
    internal bool IsBackground => background;

    public AntiAfkPanel(bool background = false)
    {
        this.background = background;
        pulse = new(desktop);
        Text = background ? "Anti-AFK nền • Roblox Multi Lab" : "Anti-AFK • Roblox Multi Lab"; BackColor = LabTheme.Background; ForeColor = LabTheme.Text; Font = LabTheme.Body;
        Dock = DockStyle.Fill;
        string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp");
        Directory.CreateDirectory(folder); logPath = Path.Combine(folder, $"anti-afk-{DateTime.Now:yyyyMMdd-HHmmss}-{Environment.ProcessId}.log");
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 7, ColumnCount = 1 };
        foreach (var style in new[] { new RowStyle(SizeType.Absolute, 104), new(SizeType.Absolute, 178), new(SizeType.Absolute, 52), new(SizeType.Percent, 65), new(SizeType.Absolute, 44), new(SizeType.Absolute, 42), new(SizeType.Percent, 35) }) layout.RowStyles.Add(style);
        Controls.Add(layout);
        var header = new Panel { Dock = DockStyle.Fill };
        heading.SetBounds(0, 0, 940, 45);
        explanation.SetBounds(2, 49, 950, 56); explanation.Anchor = AnchorStyles.Top | AnchorStyles.Left | AnchorStyles.Right;
        header.Controls.AddRange([heading, explanation]); layout.Controls.Add(header);
        var options = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = true };
        var modeRow = new FlowLayoutPanel { Width = 920, Height = 36 };
        mode.Items.AddRange(["Rời máy · ESC ×2 / F13, đổi focus ngắn", "Đang làm việc · nền thử nghiệm"]);
        mode.SelectedIndex = background ? 1 : 0; modeRow.Controls.Add(mode); options.Controls.Add(modeRow);
        consent.Margin = new(0, 6, 20, 8); consent.Width = 500;
        options.Controls.Add(consent);
        var caption = LabTheme.Label("Lặp mỗi", LabTheme.Small); caption.Size = new(65, 32); caption.TextAlign = ContentAlignment.MiddleLeft; options.Controls.Add(caption);
        options.Controls.Add(interval); var minutes = LabTheme.Label("phút", LabTheme.Small); minutes.Size = new(45, 34); minutes.TextAlign = ContentAlignment.MiddleLeft; options.Controls.Add(minutes);
        variants.Items.AddRange(["So sánh 3 cách — F13 / Space / MouseMove", "Bàn phím F13", "Bàn phím Space", "MouseMove trong cửa sổ"]); variants.SelectedIndex = 0;
        var variantRow = new FlowLayoutPanel { Width = 920, Height = 36 }; variantRow.Controls.Add(variants); options.Controls.Add(variantRow);
        focusAudit = new(Log, pid =>
        {
            if (!this.background || !enabled) return;
            foreach (ListViewItem row in clients.Items.Cast<ListViewItem>().ToArray())
                if (row.Tag is ClientWindowTarget target && target.Pid == pid && due.ContainsKey((target.Pid, target.StartTicks)))
                    PauseClient(target, "Client lên trước — kiểm tra game hoặc CAPTCHA rồi bấm Tiếp tục");
        });
        var actions = new FlowLayoutPanel { Width = 920, Height = 44, WrapContents = true };
        var all = LabTheme.Button("Chọn tất cả", false, 137); var none = LabTheme.Button("Bỏ chọn", false, 115);
        all.Click += (_, _) => { if (!enabled) foreach (ListViewItem row in clients.Items) row.Checked = true; };
        none.Click += (_, _) => { if (!enabled) foreach (ListViewItem row in clients.Items) row.Checked = false; };
        start.Click += (_, _) => StartAfk(); stop.Click += (_, _) => StopAfk("Đã dừng theo yêu cầu.");
        var hide = LabTheme.Button("Ẩn tool vào khay", false, 165); hide.Click += (_, _) => HideRequested?.Invoke();
        actions.Controls.AddRange([all, none, start, stop, hide]); options.Controls.Add(actions); layout.Controls.Add(options);
        var work = LabTheme.Button("Bàn thử gõ", false, 140);
        work.Click += (_, _) => { if (workPad == null || workPad.IsDisposed) workPad = new BackgroundWorkPad(); workPad.Show(this); workPad.Activate(); };
        actions.Controls.Add(work);
        void FitOptions()
        {
            int width = Math.Max(300, ClientSize.Width - 12);
            modeRow.Width = variantRow.Width = actions.Width = width;
            mode.Width = Math.Min(630, width - 6); variants.Width = Math.Min(540, width - 6);
            bool wrap = this.background && width < 850;
            actions.Height = wrap ? 88 : 44;
            layout.RowStyles[1].Height = wrap ? 224 : 178;
        }
        void ApplyMode()
        {
            this.background = mode.SelectedIndex == 1; consent.Checked = false;
            consent.Text = this.background ? "Cho phép thử thông điệp nền trên client đã chọn" : "Cho phép đổi focus ngắn khi tôi không dùng máy";
            variantRow.Visible = true; work.Visible = this.background; interval.Value = this.background ? 1 : 5;
            variants.Items.Clear();
            variants.Items.AddRange(this.background
                ? ["So sánh 3 cách — F13 / Space / MouseMove", "Bàn phím F13", "Bàn phím Space", "MouseMove trong cửa sổ"]
                : ["ESC ×2 · cách nhau 400 ms (thử nghiệm)", "F13 · đối chứng", "ESC ×2 · xem menu trong 5 giây", "ESC ×2 · xem menu trong 10 giây"]);
            variants.SelectedIndex = 0;
            variants.AccessibleName = this.background ? "Cách gửi nền thử nghiệm" : "Kiểu phím anti-AFK";
            heading.Text = this.background ? "Thử anti-AFK khi đang làm việc" : "Giữ phiên khi treo máy";
            Text = this.background ? "Anti-AFK nền • Roblox Multi Lab" : "Anti-AFK • Roblox Multi Lab";
            explanation.Text = this.background ? "Chế độ đang kiểm chứng: gửi thông điệp nền, không chủ động đổi focus hoặc di chuyển chuột.\nClient lên trước sẽ tạm dừng riêng. Chưa xác nhận chống AFK thành công; không tự chuyển sang phím thật." : "ESC ×2 đổi focus ngắn rồi trả lại, chờ máy rảnh 30 giây. Chỉ chọn client đang trong game; tạm dừng khi gặp đăng nhập/CAPTCHA.\nLượt chỉ gửi được một ESC sẽ dừng riêng để bạn kiểm tra menu. Chưa tự xác nhận menu hoặc chống idle thành công.";
            status.Text = "Đang tắt. Chọn client, đánh dấu cho phép rồi bật anti-AFK.";
            FitOptions();
        }
        synchronizeMode = ApplyMode;
        mode.SelectedIndexChanged += (_, _) => { if (!enabled && !busy) ApplyMode(); };
        ApplyMode();
        SizeChanged += (_, _) => FitOptions();
        status.Dock = DockStyle.Fill; layout.Controls.Add(status);
        clients.BackColor = LabTheme.Surface; clients.ForeColor = LabTheme.Text; clients.BorderStyle = BorderStyle.None;
        clients.ShowItemToolTips = true;
        foreach (var (text, width) in new[] { ("Chọn / PID", 110), ("Mở lúc", 90), ("Cửa sổ", 120), ("Anti-AFK", 180), ("Lần gửi / kết quả gần nhất", 460) }) clients.Columns.Add(text, width);
        layout.Controls.Add(clients);
        clients.ItemCheck += (_, e) => { if (enabled || busy) e.NewValue = e.CurrentValue; };
        var clientActions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        pauseClient.Click += (_, _) => { if (SelectedClient() is { } target) PauseClient(target, "Bạn tạm dừng — tự xác minh CAPTCHA nếu có"); };
        resumeClient.Click += (_, _) => ResumeClient();
        activity.Width = 540; activity.Height = 35; activity.TextAlign = ContentAlignment.MiddleLeft;
        clientActions.Controls.AddRange([pauseClient, resumeClient, activity]); layout.Controls.Add(clientActions);
        clients.SelectedIndexChanged += (_, _) => UpdateControls();
        var note = LabTheme.Label("Đổi trang hoặc ẩn tool vào khay vẫn chạy. Bấm Dừng để ngừng; thoát tool dừng toàn bộ anti-AFK. Mở tool lại mặc định tắt.", LabTheme.Small, LabTheme.Muted); note.Dock = DockStyle.Fill; layout.Controls.Add(note); layout.Controls.Add(journal);
        timer.Tick += (_, _) => { if (!closing && activeTick.IsCompleted) activeTick = TickAsync(); };
        Load += (_, _) => { RefreshClients(); UpdateControls(); timer.Start(); Log("AFK_PANEL_START enabled=false integrated=true"); };
        // This page is constructed lazily after MainForm's initial BufferTree.
        UiRendering.BufferTree(this);
    }
    internal bool SelectMode(bool useBackground)
    {
        if (enabled || busy || closing) return false;
        mode.SelectedIndex = useBackground ? 1 : 0;
        return true;
    }
    internal void StopFromHost() => StopAfk("Đã dừng từ khay hệ thống.");
    internal void PauseForClosing(ClientWindowTarget target) => PauseClient(target, "Đã yêu cầu đóng client này");
    internal async Task StopForLoginAsync()
    {
        StopAfk("Đã dừng để bạn đăng nhập Roblox. Bật lại thủ công khi xong.");
        await activeTick;
    }
    internal async Task ShutdownAsync()
    {
        closing = true; timer.Stop(); StopAfk("Đang thoát tool, đã dừng anti-AFK.");
        await activeTick;
    }
    protected override void Dispose(bool disposing)
    {
        if (disposing && !resourcesDisposed)
        {
            resourcesDisposed = true;
            closing = true; cancellation?.Cancel(); timer.Stop(); timer.Dispose();
            cancellation?.Dispose(); focusAudit.Dispose(); workPad?.Dispose();
        }
        base.Dispose(disposing);
    }
    ClientWindowTarget? SelectedClient() => clients.SelectedItems.Count == 1 ? clients.SelectedItems[0].Tag as ClientWindowTarget : null;
    void PauseClient(ClientWindowTarget target, string reason)
    {
        if (!pauses.Pause(target, reason)) return;
        if (currentClient == (target.Pid, target.StartTicks)) clientCancellation?.Cancel();
        status.Text = $"PID {target.Pid} đã tạm dừng riêng. Các client khác giữ chu kỳ.";
        Log($"AFK_CLIENT_PAUSE pid={target.Pid} reason={reason}");
        RefreshClients(); UpdateControls();
    }
    void ResumeClient()
    {
        var target = SelectedClient(); if (target == null || !pauses.IsPaused(target)) return;
        try { ClientWindows.Validate(target); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { status.Text = "Client đã thay đổi. Hãy chọn lại dòng hiện tại."; return; }
        pauses.Resume(target);
        if (enabled && due.ContainsKey((target.Pid, target.StartTicks))) due[(target.Pid, target.StartTicks)] = Environment.TickCount64 + (long)interval.Value * 60000;
        status.Text = enabled ? $"PID {target.Pid} tiếp tục ở chu kỳ kế tiếp. Chỉ tiếp tục sau khi bạn tự xác minh xong." : $"PID {target.Pid} đã bỏ tạm dừng. Bảng đang tắt; chưa phát input.";
        Log($"AFK_CLIENT_RESUME pid={target.Pid} enabled={enabled}"); RefreshClients(); UpdateControls();
    }
    void StartAfk()
    {
        // Accessibility providers can change native selection without a managed event.
        // Never reuse consent or run the previous mode in that case.
        if (background != (mode.SelectedIndex == 1)) { synchronizeMode(); return; }
        if (!consent.Checked) { status.Text = background ? "Cần chọn cho phép thử thông điệp nền." : "Cần cho phép đổi focus trước khi bật."; return; }
        if (background && focusAudit?.Available != true) { status.Text = "Chưa theo dõi được sự kiện foreground; không bắt đầu thử."; return; }
        var selected = clients.CheckedItems.Cast<ListViewItem>().Select(r => (ClientWindowTarget)r.Tag!).ToArray();
        if (selected.Length == 0) { status.Text = "Chọn ít nhất một client trong bảng."; return; }
        Starting?.Invoke();
        cancellation?.Dispose(); cancellation = new(); due.Clear();
        foregroundProtocol = variants.SelectedIndex switch { 1 => AfkProtocol.F13, 2 => AfkProtocol.EscapeDoublePreview5s, 3 => AfkProtocol.EscapeDoublePreview10s, _ => AfkProtocol.EscapeDouble };
        foreach (var target in selected) due[(target.Pid, target.StartTicks)] = 0;
        assignments.Clear();
        for (int i = 0; i < selected.Length; i++) assignments[(selected[i].Pid, selected[i].StartTicks)] = BackgroundMethods.Pick(variants.SelectedIndex, i);
        focusAudit.Track(background ? selected.Select(t => t.Pid) : []);
        enabled = true; Log($"AFK_ON mode={(background ? "BackgroundTrial" : "IdleFocus")} protocol={foregroundProtocol} selected=[{string.Join(',', selected.Select(t => t.Pid))}] intervalMin={interval.Value} idleSeconds={(background ? 0 : 30)}");
        status.Text = background ? "Đang thử nền. Dùng Bàn thử gõ để làm việc và xem ảnh game mà không đưa game lên trước." : "Đã bật. Chờ bạn rời chuột/bàn phím 30 giây để gửi lượt đầu."; UpdateControls();
    }
    void StopAfk(string message)
    {
        enabled = false; cancellation?.Cancel(); due.Clear(); focusAudit?.Track([]); status.Text = message;
        Log("AFK_OFF"); UpdateControls();
    }
    void UpdateControls()
    {
        mode.Enabled = variants.Enabled = consent.Enabled = interval.Enabled = !enabled && !busy;
        start.Enabled = !enabled && !busy; stop.Enabled = enabled || busy; status.ForeColor = enabled ? LabTheme.Accent : LabTheme.Amber;
        var target = SelectedClient(); pauseClient.Enabled = target != null && !pauses.IsPaused(target);
        resumeClient.Enabled = target != null && pauses.IsPaused(target) && currentClient != (target.Pid, target.StartTicks);
        int waiting = clients.Items.Cast<ListViewItem>().Count(r => r.Tag is ClientWindowTarget t && due.ContainsKey((t.Pid, t.StartTicks)) && pauses.IsPaused(t));
        activity.Text = enabled ? $"{due.Count - waiting} client theo chu kỳ · {waiting} tạm dừng" : "Đang tắt · mở lại không tự bật";
    }
    void RefreshClients()
    {
        var rows = WindowSizing.Scan(); var keys = rows.Select(r => (r.Pid, r.StartTicks)).ToHashSet();
        pauses.Keep(keys);
        foreach (var key in due.Keys.Where(key => !keys.Contains(key)).ToArray()) due.Remove(key);
        var entries = new List<(string Identity, string[] Values, object? Tag, Color Color, string Tooltip)>();
        foreach (var row in rows)
        {
            var target = ClientWindows.Capture(row); if (target == null) continue;
            bool paused = pauses.IsPaused(target);
            string state = paused ? "Tạm dừng — chờ bạn" : enabled && due.ContainsKey((row.Pid, row.StartTicks)) ? "Theo chu kỳ" : "Đang tắt";
            string result = last.TryGetValue((row.Pid, row.StartTicks), out var text) ? text : "Chưa chọn / chưa gửi";
            entries.Add(($"{row.Pid}:{row.StartTicks}", [row.Pid.ToString(), new DateTime(row.StartTicks, DateTimeKind.Utc).ToLocalTime().ToString("HH:mm:ss"), ClientWindows.IsIconic(target.Window) ? "Đang thu nhỏ" : "Đang hiển thị", state, result], target, paused ? LabTheme.Amber : LabTheme.Text, pauses.Reason(target) ?? ""));
        }
        UiRendering.UpdateListRows(clients, entries);
    }
    async Task TickAsync()
    {
        if (busy || closing) return;
        try { RefreshClients(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { Log("AFK_SCAN_FAILED type=" + ex.GetType().Name); return; }
        if (!enabled || cancellation == null) return;
        if (due.Count == 0) { StopAfk("Không còn client đã chọn. Chưa tự chọn client mới."); return; }
        var selected = clients.Items.Cast<ListViewItem>().Select(i => (ClientWindowTarget)i.Tag!).Where(t =>
            !pauses.IsPaused(t) && due.TryGetValue((t.Pid, t.StartTicks), out long next) && Environment.TickCount64 >= next).ToArray();
        if (selected.Length == 0) return;
        busy = true; UpdateControls();
        try
        {
            foreach (var target in selected)
            {
                if (!enabled || cancellation.IsCancellationRequested) break;
                var key = (target.Pid, target.StartTicks);
                if (pauses.IsPaused(target)) continue;
                if (!due.TryGetValue(key, out long next) || Environment.TickCount64 < next) continue;
                using var oneClient = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
                clientCancellation = oneClient; currentClient = key;
                try
                {
                if (background)
                {
                    var protocol = assignments[key];
                    var attempt = await backgroundPulse.Run(target, protocol, oneClient.Token);
                    last[key] = DateTime.Now.ToString("HH:mm:ss") + " · " + protocol + " · " + attempt.Message;
                    status.Text = $"PID {target.Pid}: {attempt.Message}";
                    Log("BACKGROUND_POST " + System.Text.Json.JsonSerializer.Serialize(new { Pid = target.Pid, Protocol = protocol.ToString(), attempt.Queued, attempt.FocusChanged, attempt.Before, attempt.After, GameForegroundEvents = focusAudit!.GameForegroundEvents }));
                    if (attempt.FocusChanged) PauseClient(target, "Game đã lên trước — kiểm tra rồi bấm Tiếp tục");
                    if (enabled && due.ContainsKey(key)) due[key] = Environment.TickCount64 + (long)interval.Value * 60000;
                    continue;
                }
                var result = await pulse.Run(target, oneClient.Token, foregroundProtocol,
                    text => { if (!closing && !IsDisposed) status.Text = $"PID {target.Pid}: {text}"; });
                last[key] = DateTime.Now.ToString("HH:mm:ss") + " · " + result.Message;
                status.Text = $"PID {target.Pid}: {result.Message}";
                if (result.Sent || result.KeysSent > 0 || !result.Interrupted || result.RestoreFailed) Log($"AFK_PULSE pid={target.Pid} protocol={foregroundProtocol} sent={result.Sent} keys={result.KeysSent} needsReview={result.NeedsReview} interrupted={result.Interrupted} restoreFailed={result.RestoreFailed} foregroundBefore={result.ForegroundBefore} foregroundAfter={result.ForegroundAfter} wasMinimized={result.WasMinimized} diagnostic={result.Diagnostic} message={result.Message}");
                if (result.NeedsReview) PauseClient(target, result.Message);
                if (result.RestoreFailed) { StopAfk(result.Message); break; }
                if (enabled && due.ContainsKey(key)) due[key] = Environment.TickCount64 + (result.Sent ? (long)interval.Value * 60000 : 30000);
                if (result.Interrupted) break;
                }
                finally { clientCancellation = null; currentClient = null; }
            }
        }
        catch (Exception ex) { StopAfk("Anti-AFK đã dừng vì lỗi. Xem nhật ký."); Log("AFK_ERROR type=" + ex.GetType().Name); }
        finally
        {
            busy = false; UpdateControls();
            if (!closing)
            {
                try { RefreshClients(); }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { Log("AFK_SCAN_FAILED type=" + ex.GetType().Name); }
            }
        }
    }
    void Log(string text)
    {
        string line = DateTimeOffset.Now.ToString("O") + " " + text; lines.Add(line); if (lines.Count > 200) lines.RemoveAt(0);
        journal.Text = string.Join(Environment.NewLine, lines); journal.SelectionStart = journal.TextLength; journal.ScrollToCaret();
        try { File.AppendAllText(logPath, line + Environment.NewLine); } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
