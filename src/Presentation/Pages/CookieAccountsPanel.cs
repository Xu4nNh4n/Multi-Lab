namespace RobloxMultiLab;

internal sealed class CookieAccountsPanel : UserControl
{
    readonly CookieAccountVault vault;
    readonly bool preview;
    readonly Func<Guid, CancellationToken, Task<(int Pid, string User)>> launch;
    readonly Func<Task> beforeLogin;
    readonly Action<IReadOnlyList<int>>? validateClients;
    readonly CookieAccountList list;
    readonly AccountAvatars? avatars;
    readonly Label empty = LabTheme.Label("Chưa có tài khoản\n\nBấm Thêm tài khoản để lưu cookie của bạn.\nSau đó chọn tên và Đăng nhập khi cần.", LabTheme.Body, LabTheme.Muted);
    readonly TextBox place = new() { Dock = DockStyle.Fill, AccessibleName = "Game cho account đang chọn" };
    readonly Label result = LabTheme.Label("Thêm cookie của chính bạn để lưu account. Chỉ mở Roblox khi bạn bấm nút; không tự đăng nhập lúc bật tool.", LabTheme.Small, LabTheme.Muted);
    readonly LabButton add = LabTheme.Button("+ Thêm tài khoản", true, 175), checkSession = LabTheme.Button("Kiểm tra phiên", false, 145), update = LabTheme.Button("Cập nhật cookie", false, 140), remove = LabTheme.Button("Xóa acc", false, 85);
    readonly LabButton open = LabTheme.Button("Đăng nhập", true, 180), openAll = LabTheme.Button("Đăng nhập tất cả", false, 200), saveGame = LabTheme.Button("Lưu game", false, 130), cancel = LabTheme.Button("Hủy hàng đợi", false, 150), reload = LabTheme.Button("Tải lại", false, 75);
    CancellationTokenSource? cancellation;
    Task active = Task.CompletedTask;
    bool busy, closing, available;
    internal bool Busy => busy;
    CookieAccount? Selected => list.SelectedItem as CookieAccount;
    internal CookieAccountsPanel(bool preview, CookieAccountVault vault, Func<Guid, CancellationToken, Task<(int Pid, string User)>> launch, Func<Task> beforeLogin, AccountAvatars? avatars = null, Action<IReadOnlyList<int>>? validateClients = null)
    {
        this.preview = preview; this.vault = vault; this.launch = launch; this.beforeLogin = beforeLogin;
        this.avatars = avatars;
        this.validateClients = validateClients;
        list = new CookieAccountList { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, AccessibleName = "Account đăng nhập bằng cookie", Font = LabTheme.Body, Avatars = avatars };
        Dock = DockStyle.Fill; BackColor = LabTheme.Background;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 6, Margin = Padding.Empty };
        foreach (int height in new[] { 100, 54 }) root.RowStyles.Add(new(SizeType.Absolute, height));
        root.RowStyles.Add(new(SizeType.Percent, 100));
        foreach (int height in new[] { 90, 56, 90 }) root.RowStyles.Add(new(SizeType.Absolute, height));
        Controls.Add(root);
        var intro = new LabPanel { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 12), Padding = new(16) };
        var title = LabTheme.Label("Tài khoản Roblox", LabTheme.Bold); title.Dock = DockStyle.Top; title.Height = 29;
        var note = LabTheme.Label("Thêm tài khoản bằng cookie, chọn tên trong danh sách rồi Đăng nhập. Đăng nhập tất cả mở lần lượt các acc.\nCookie được mã hóa cho user Windows hiện tại. Mở tool không tự đăng nhập tài khoản.", LabTheme.Small, LabTheme.Muted); note.Dock = DockStyle.Fill; note.AutoEllipsis = false;
        intro.Controls.Add(note); intro.Controls.Add(title); root.Controls.Add(intro);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false }; tools.Controls.AddRange([add, checkSession, update, remove, reload]); root.Controls.Add(tools);
        list.BackColor = LabTheme.Surface; list.ForeColor = LabTheme.Text;
        var listHost = new LabPanel { Dock = DockStyle.Fill, Padding = new(10), Margin = Padding.Empty }; listHost.Controls.Add(list);
        empty.Dock = DockStyle.Fill; empty.TextAlign = ContentAlignment.MiddleCenter; empty.AutoEllipsis = false; listHost.Controls.Add(empty); empty.BringToFront(); root.Controls.Add(listHost);
        var gameArea = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2, Padding = new(0, 12, 0, 8) };
        gameArea.ColumnStyles.Add(new(SizeType.Percent, 100)); gameArea.ColumnStyles.Add(new(SizeType.Absolute, 150));
        gameArea.RowStyles.Add(new(SizeType.Absolute, 25)); gameArea.RowStyles.Add(new(SizeType.Percent, 100));
        var caption = LabTheme.Label("Game cho account đang chọn · Place ID/link, bỏ trống để mở Home", LabTheme.Small, LabTheme.Muted); caption.Dock = DockStyle.Fill;
        gameArea.Controls.Add(caption, 0, 0); gameArea.SetColumnSpan(caption, 2);
        place.BackColor = LabTheme.Surface; place.ForeColor = LabTheme.Text; place.BorderStyle = BorderStyle.None;
        var placeFrame = new LabPanel { Dock = DockStyle.Fill, Padding = new(12, 10, 12, 7), Margin = new(0, 0, 8, 0) }; placeFrame.Controls.Add(place);
        gameArea.Controls.Add(placeFrame, 0, 1); gameArea.Controls.Add(saveGame, 1, 1); root.Controls.Add(gameArea);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false }; actions.Controls.AddRange([open, openAll, cancel]); root.Controls.Add(actions);
        result.Dock = DockStyle.Fill; result.AutoEllipsis = false; root.Controls.Add(result);
        add.Click += (_, _) => active = ImportAsync(null);
        update.Click += (_, _) => { if (Selected is { } account) active = ImportAsync(account); };
        reload.Click += (_, _) => Reload(); list.SelectedIndexChanged += (_, _) => { place.Text = Selected?.PlaceId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? ""; ControlsState(); };
        saveGame.Click += (_, _) => Run(() => { if (Selected is not { } account) return; vault.SetPlace(account.Id, ParsePlace()); Reload(account.Id); result.Text = "Đã lưu game cho account. Chưa mở Roblox."; });
        open.Click += (_, _) => active = OpenAsync(); cancel.Click += (_, _) => cancellation?.Cancel();
        openAll.Click += (_, _) => active = OpenAllAsync();
        checkSession.Click += (_, _) => active = CheckSessionAsync();
        list.DoubleClick += (_, _) => { if (open.Enabled) active = OpenAsync(); };
        remove.Click += (_, _) => Remove();
        ControlsState(); UiRendering.BufferTree(this);
    }
    long? ParsePlace() => string.IsNullOrWhiteSpace(place.Text) ? null : GamePlace.Parse(place.Text);
    internal void SetLaunchStatus(string message) { if (!IsDisposed && !closing && busy) result.Text = message; }
    internal void Reload(Guid? selected = null)
    {
        if (preview) { result.Text = "Bản xem trước không đọc kho cookie và không đăng nhập."; return; }
        Run(() =>
        {
            selected ??= Selected?.Id; available = false; var accounts = vault.Load(); available = true;
            list.BeginUpdate();
            try { list.Items.Clear(); foreach (var account in accounts.OrderBy(a => a.Label, StringComparer.OrdinalIgnoreCase)) list.Items.Add(account); list.SelectedItem = accounts.Find(a => a.Id == selected); }
            finally { list.EndUpdate(); }
            result.Text = $"Đã lưu {accounts.Count} tài khoản. Chọn tên rồi Đăng nhập, hoặc Đăng nhập tất cả. Cookie hết hạn có thể cập nhật riêng.";
            if (avatars != null) _ = LoadAvatarsAsync(accounts);
        });
        ControlsState();
    }
    async Task ImportAsync(CookieAccount? account)
    {
        if (preview || busy || closing) return;
        busy = true; ControlsState();
        try
        {
            await beforeLogin(); if (closing || IsDisposed) return;
            using var dialog = new CookieImportForm(vault, account);
            if (dialog.ShowDialog(FindForm()) == DialogResult.OK && dialog.Saved is { } saved)
            { Reload(saved.Id); result.Text = "Đã lưu @" + saved.Username + ". Chọn account và bấm Đăng nhập khi cần; không phải dán cookie lại."; }
        }
        catch (Exception) { result.Text = "Chưa mở được hộp lưu cookie. Dữ liệu cũ được giữ nguyên."; }
        finally { busy = false; ControlsState(); }
    }
    async Task OpenAsync()
    {
        if (preview || busy || closing || Selected is not { } account) return;
        cancellation?.Dispose(); cancellation = new(); busy = true; ControlsState();
        try
        {
            long? game = ParsePlace(); if (game != account.PlaceId) account = vault.SetPlace(account.Id, game);
            result.Text = "Đang kiểm tra phiên của @" + account.Username + " và xin vé mở Roblox…";
            var opened = await launch(account.Id, cancellation.Token);
            Reload(account.Id); result.Text = $"Client @{opened.User} · PID {opened.Pid} đã có cửa sổ ổn định qua lần theo dõi ban đầu. Kiểm tra tên account và vào game để xác nhận đăng nhập.";
        }
        catch (OperationCanceledException) { result.Text = "Đã hủy mở Roblox."; }
        catch (AccountException ex) { Reload(account.Id); result.Text = ex.Message; }
        catch (Exception) { result.Text = "Chưa mở được account. Kiểm tra kết nối, quyền đọc kho và Roblox chính thức. Không ghi dữ liệu xác thực vào log."; }
        finally { busy = false; ControlsState(); }
    }
    async Task OpenAllAsync()
    {
        if (preview || busy || closing) return;
        cancellation?.Dispose(); cancellation = new(); busy = true; ControlsState();
        try
        {
            if (Selected is { } selected) { long? game = ParsePlace(); if (game != selected.PlaceId) vault.SetPlace(selected.Id, game); }
            var accounts = vault.Load().OrderBy(a => a.Label, StringComparer.OrdinalIgnoreCase).ToArray();
            var completed = await CookieBatchLogin.Run(accounts, launch, p => result.Text = $"{p.Completed}/{p.Total} · cửa sổ đã theo dõi {p.Opened} · bỏ qua {p.Skipped} · lỗi {p.Failed}\n{p.Message}", cancellation.Token, validateClients: validateClients);
            Reload(); result.Text = completed.Total == 0 ? "Kho chưa có account. Bấm Thêm tài khoản để lưu cookie trước." : completed.Message;
        }
        catch (OperationCanceledException) { Reload(); result.Text = "Đã dừng hàng đợi. Các client đã mở vẫn được giữ nguyên."; }
        catch (AccountException ex) { Reload(); result.Text = ex.Message; }
        catch (Exception) { result.Text = "Hàng đợi đã dừng vì chưa mở được client. Không tự thử lại; các game đã mở vẫn giữ nguyên."; }
        finally { busy = false; ControlsState(); }
    }
    async Task CheckSessionAsync()
    {
        if (preview || busy || closing || Selected is not { } account) return;
        cancellation?.Dispose(); cancellation = new(); busy = true; ControlsState();
        try
        {
            result.Text = "Đang kiểm tra lại @" + account.Username + " trên kết nối hiện tại; chưa xin vé hoặc mở game…";
            using var api = new CookieImportClient();
            var user = await SavedCookieLogin.CheckSession(vault, account.Id, api, cancellation.Token);
            Reload(account.Id); result.Text = "Roblox chấp nhận phiên của @" + user.Name + " trên kết nối hiện tại. Đã mở lại nút Đăng nhập; chưa mở client.";
        }
        catch (OperationCanceledException) { result.Text = "Đã hủy kiểm tra phiên."; }
        catch (AccountException ex) { result.Text = ex.Message; }
        catch (Exception) { result.Text = "Chưa kiểm tra được phiên. Dữ liệu cookie cũ vẫn được giữ; không ghi dữ liệu xác thực vào log."; }
        finally { busy = false; ControlsState(); }
    }
    async Task LoadAvatarsAsync(IEnumerable<CookieAccount> accounts)
    {
        try
        {
            await Task.WhenAll(accounts.Select(async account =>
            {
                await avatars!.Get(account.UserId);
                if (closing || IsDisposed) return;
                for (int i = 0; i < list.Items.Count; i++) if (list.Items[i] is CookieAccount a && a.UserId == account.UserId) list.Invalidate(list.GetItemRectangle(i));
            }));
        }
        catch (Exception) { /* Public thumbnails are optional; keep the account list usable. */ }
    }
    void Remove()
    {
        if (preview || busy || Selected is not { } account) return;
        if (MessageBox.Show(this, "Xóa cookie đã lưu của @" + account.Username + " khỏi kho? Không đăng xuất hoặc đóng game.", "Xóa account", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Run(() => { vault.Remove(account.Id); Reload(); result.Text = "Đã xóa khỏi kho. Không đóng Roblox hoặc thu hồi phiên trên máy chủ."; }); ControlsState();
    }
    void Run(Action action)
    {
        try { action(); }
        catch (Exception) { result.Text = "Chưa đọc/ghi được kho cookie. Dữ liệu cũ được giữ nguyên; không tự tạo lại kho bị lỗi."; }
    }
    void ControlsState()
    {
        if (IsDisposed || closing) return;
        add.Enabled = reload.Enabled = !preview && !busy;
        checkSession.Enabled = update.Enabled = remove.Enabled = saveGame.Enabled = place.Enabled = !preview && !busy && available && Selected != null;
        open.Enabled = update.Enabled && Selected?.Status == "ready"; cancel.Enabled = busy && cancellation != null;
        openAll.Enabled = !preview && !busy && available && list.Items.Count != 0;
        empty.Visible = list.Items.Count == 0;
    }
    internal async Task ShutdownAsync() { closing = true; cancellation?.Cancel(); await active; }
    internal async Task StopOpeningAsync() { cancellation?.Cancel(); await active; }
    protected override void Dispose(bool disposing) { if (disposing) { closing = true; cancellation?.Cancel(); cancellation?.Dispose(); } base.Dispose(disposing); }
}
