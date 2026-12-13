using System.Diagnostics;

namespace RobloxMultiLab;

internal sealed class ConnectionPanel : UserControl
{
    readonly CancellationTokenSource lifetime = new();
    readonly DataGridView table = new() { Dock = DockStyle.Fill, AccessibleName = "Kết quả kết nối Roblox và CAPTCHA" };
    readonly Label status = LabTheme.Label("Chưa kiểm tra kết nối", LabTheme.Bold, LabTheme.Muted);
    readonly Label outcome = LabTheme.Label("CAPTCHA đang tải bình thường thì bạn có thể giữ nguyên kết nối hiện tại.", LabTheme.Small, LabTheme.Muted);
    readonly LabButton check = LabTheme.Button("Kiểm tra kết nối", true, 185);
    readonly LabButton repair = LabTheme.Button("Sửa DNS Roblox", false, 180);
    readonly LabButton restore = LabTheme.Button("Hoàn tác DNS", false, 150);
    readonly bool preview;
    readonly Action<string> log;
    bool busy;
    public ConnectionPanel(bool preview, Action<string> log)
    {
        this.preview = preview; this.log = log; Dock = DockStyle.Fill; BackColor = LabTheme.Background;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4, Margin = Padding.Empty };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        root.RowStyles.Add(new(SizeType.Absolute, 207)); root.RowStyles.Add(new(SizeType.Absolute, 45));
        root.RowStyles.Add(new(SizeType.Percent, 100)); root.RowStyles.Add(new(SizeType.Absolute, 85)); Controls.Add(root);
        var intro = new LabPanel { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 14), Padding = new(16) };
        var title = LabTheme.Label("Hỗ trợ tải trang đăng nhập và CAPTCHA", LabTheme.Bold); title.SetBounds(18, 15, 900, 27);
        var note = LabTheme.Label("Kiểm tra DNS và kết nối HTTPS tới Roblox / dịch vụ CAPTCHA.\nSửa DNS dùng lại cách đã khôi phục trang đăng nhập trước đây, giữ nguyên IP hiện tại.", LabTheme.Small, LabTheme.Muted);
        note.SetBounds(18, 48, 930, 46); note.AutoEllipsis = false;
        var actions = new FlowLayoutPanel { Height = 44, Left = 14, Top = 102, Width = 960, WrapContents = false };
        var login = LabTheme.Button("Trang đăng nhập", false, 177); login.AccessibleName = "Mở trang đăng nhập Roblox chính thức";
        login.Click += (_, _) => OpenOfficial(); actions.Controls.AddRange([check, repair, restore, login]);
        var hint = LabTheme.Label(preview ? "Bản xem thử khóa các thao tác mạng." : "Windows có thể hỏi quyền quản trị khi sửa/hoàn tác DNS. CAPTCHA vẫn do bạn tự xác minh.", LabTheme.Small, LabTheme.Muted);
        hint.SetBounds(18, 153, 930, 29); hint.AutoEllipsis = false;
        intro.Controls.AddRange([title, note, actions, hint]);
        intro.SizeChanged += (_, _) => { title.Width = note.Width = hint.Width = Math.Max(200, intro.Width - 36); actions.Width = Math.Max(300, intro.Width - 28); };
        root.Controls.Add(intro, 0, 0);
        status.Dock = DockStyle.Fill; status.TextAlign = ContentAlignment.MiddleLeft; root.Controls.Add(status, 0, 1);
        table.ReadOnly = true; table.AllowUserToAddRows = table.AllowUserToDeleteRows = false; table.RowHeadersVisible = false;
        table.SelectionMode = DataGridViewSelectionMode.FullRowSelect; table.MultiSelect = false; table.BorderStyle = BorderStyle.None;
        table.BackgroundColor = LabTheme.Surface; table.GridColor = LabTheme.Stroke; table.EnableHeadersVisualStyles = false;
        table.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill; table.ColumnHeadersHeight = 40; table.RowTemplate.Height = 66;
        table.DefaultCellStyle = new() { BackColor = LabTheme.Surface, ForeColor = LabTheme.Text, SelectionBackColor = LabTheme.AccentDim, SelectionForeColor = LabTheme.Text, Padding = new(9, 4, 9, 4), WrapMode = DataGridViewTriState.True };
        table.ColumnHeadersDefaultCellStyle = new() { BackColor = LabTheme.Raised, ForeColor = LabTheme.Muted, Font = LabTheme.Bold };
        foreach (var column in new[] { ("Dịch vụ", 30f), ("DNS", 20f), ("HTTPS", 18f), ("Kết quả", 52f) })
        { int index = table.Columns.Add(column.Item1, column.Item1); table.Columns[index].FillWeight = column.Item2; }
        foreach (var target in NetworkProbe.Targets) table.Rows.Add(target.Name, "Chưa kiểm tra", "—", target.Address.Host);
        table.ClearSelection(); root.Controls.Add(table, 0, 2);
        outcome.Dock = DockStyle.Fill; outcome.AutoEllipsis = false; outcome.Padding = new(4, 13, 4, 0); root.Controls.Add(outcome, 0, 3);
        check.Click += async (_, _) => await RunAsync(CheckAsync);
        repair.Click += async (_, _) => await RunAsync(() => RepairAsync("apply"));
        restore.Click += async (_, _) => await RunAsync(() => RepairAsync("restore"));
        check.Enabled = repair.Enabled = restore.Enabled = login.Enabled = !preview;
    }
    async Task RunAsync(Func<Task> operation)
    {
        if (preview || busy || IsDisposed) return;
        busy = true; check.Enabled = repair.Enabled = restore.Enabled = false;
        try { await operation(); }
        catch (OperationCanceledException) { if (!IsDisposed) status.Text = "Đã dừng kiểm tra."; }
        catch (Exception ex)
        {
            if (!IsDisposed) { status.ForeColor = LabTheme.Error; status.Text = "Chưa hoàn tất thao tác kết nối"; outcome.Text = ex.Message; log("WEB_SUPPORT_FAILED type=" + ex.GetType().Name); }
        }
        finally { busy = false; if (!IsDisposed) check.Enabled = repair.Enabled = restore.Enabled = true; }
    }
    async Task CheckAsync()
    {
        status.ForeColor = LabTheme.Muted; status.Text = "Đang kiểm tra · không gửi thông tin đăng nhập";
        var progress = new Progress<NetworkCheck>(row =>
        {
            if (IsDisposed || lifetime.IsCancellationRequested) return;
            int index = Array.FindIndex(NetworkProbe.Targets, target => target.Address.Host == row.Host);
            if (index >= 0) table.Rows[index].SetValues(row.Name, row.Dns, row.Https, row.Detail);
        });
        await NetworkProbe.RunAsync(progress, lifetime.Token);
        if (IsDisposed) return;
        table.ClearSelection(); status.Text = "Đã kiểm tra đường kết nối · chưa xác nhận CAPTCHA thành công";
        outcome.Text = "HTTP 200/3xx/4xx cho thấy dịch vụ có phản hồi HTTPS tại đường dẫn kiểm tra. Điều này chưa chứng minh một CAPTCHA cụ thể tải được. Nếu CAPTCHA đang hiện bình thường, bạn chỉ cần tự xác minh trong Roblox.";
        log("WEB_CHECK_COMPLETED targets=" + NetworkProbe.Targets.Length + " credentials=false");
    }
    async Task RepairAsync(string action)
    {
        status.ForeColor = LabTheme.Muted; status.Text = "Đang chờ Windows xử lý DNS…";
        var result = await WebDnsRepair.RunAsync(action);
        if (IsDisposed) return;
        status.ForeColor = result.Success ? LabTheme.Success : LabTheme.Amber;
        status.Text = result.Success ? result.Changed ? "Đã cập nhật quy tắc DNS" : "Đã kiểm tra · không cần đổi quy tắc" : "Chưa thay đổi xong DNS";
        outcome.Text = result.Message;
        log($"WEB_DNS action={action} success={result.Success} changed={result.Changed} owned={result.Owned}");
        if (result.Success && action == "apply")
        {
            await CheckAsync();
            if (!IsDisposed) outcome.Text = result.Message + "\n" + outcome.Text;
        }
    }
    void OpenOfficial()
    {
        if (preview) return;
        try { Process.Start(new ProcessStartInfo("https://www.roblox.com/newlogin") { UseShellExecute = true }); }
        catch (Exception ex) { outcome.Text = "Chưa mở được trình duyệt: " + ex.Message; }
    }
    protected override void Dispose(bool disposing)
    { if (disposing) { lifetime.Cancel(); lifetime.Dispose(); } base.Dispose(disposing); }
}
