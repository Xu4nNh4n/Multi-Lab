using System.Net.Http;
using System.Security.Cryptography;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed class AccountsForm : Form
{
    readonly AccountStore store;
    readonly LastPlaceStore lastPlace;
    readonly GameLibrary gameLibrary;
    readonly LabComboBox savedGames = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Chọn game đã lưu" };
    readonly Button manageGames = new() { Text = "Lưu / sửa game", Dock = DockStyle.Fill };
    readonly LabComboBox launchMode = new() { Dock = DockStyle.Fill, DropDownStyle = ComboBoxStyle.DropDownList, AccessibleName = "Cách mở client" };
    readonly RobloxApi api = new();
    readonly List<SavedAccount> accounts;
    readonly ListBox list = new() { Dock = DockStyle.Fill, AccessibleName = "Tài khoản đã lưu" };
    readonly TextBox place = new() { PlaceholderText = "Place ID hoặc https://www.roblox.com/games/...", Dock = DockStyle.Fill, AccessibleName = "Game cần mở" };
    readonly Label message = new() { Dock = DockStyle.Fill, AutoSize = false, ForeColor = Color.FromArgb(58, 76, 103) };
    readonly FlowLayoutPanel buttons = new() { Dock = DockStyle.Fill };
    readonly Button launch = new() { Text = "Mở game bằng tài khoản đã chọn", Dock = DockStyle.Fill, Height = 40 };
    readonly Button cancel = new() { Text = "Hủy thao tác", Dock = DockStyle.Fill };
    readonly Button finishLogin = new() { Text = "Đã đăng nhập xong", Dock = DockStyle.Fill, Enabled = false };
    readonly bool allowLaunch;
    bool captureRequested;
    readonly Func<RunState> guardState;
    readonly Action<string> log;
    readonly CancellationTokenSource closing = new();
    CancellationTokenSource? current;
    bool busy;

    public AccountsForm(string path, Func<RunState> guardState, Action<string> log, bool allowLaunch = true)
    {
        this.guardState = guardState; this.log = log; this.allowLaunch = allowLaunch; store = new AccountStore(path);
        lastPlace = new LastPlaceStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "last-place.txt"));
        gameLibrary = new GameLibrary(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(path))!, "games.json"));
        place.Text = lastPlace.Load();
        // If loading fails, the dialog does not open and cannot overwrite the original file.
        accounts = store.Load();
        Text = "Tài khoản & mở thẳng Roblox"; Font = new Font("Segoe UI", 10);
        StartPosition = FormStartPosition.CenterParent; ClientSize = new Size(840, 782); MinimumSize = new Size(850, 792);
        BackColor = Color.FromArgb(242, 245, 249);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), ColumnCount = 1, RowCount = 9 };
        foreach (float size in new float[] { 62, 0, 88, 66, 58, 60, 46, 64, 34 })
            layout.RowStyles.Add(new RowStyle(size == 0 ? SizeType.Percent : SizeType.Absolute, size == 0 ? 100 : size));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Dock = DockStyle.Fill, Text = "TÀI KHOẢN ROBLOX\nPhiên đăng nhập được mã hóa cho tài khoản Windows hiện tại. Không lưu mật khẩu.", Font = new Font("Segoe UI", 11) });
        layout.Controls.Add(list);
        AddButton("Đăng nhập trình duyệt", LoginBrowser);
        AddButton("Mở Roblox để đăng nhập", OpenNativeLogin);
        AddButton("Dán cookie trong app", ImportCookie);
        AddButton("Kiểm tra phiên", ValidateSelected);
        AddButton("Lấy thử vé", ProbeTicket);
        AddButton("Xóa tài khoản", DeleteSelected);
        layout.Controls.Add(buttons);
        var savedInput = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 2, Margin = Padding.Empty };
        savedInput.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100)); savedInput.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150));
        savedInput.RowStyles.Add(new RowStyle(SizeType.Absolute, 23)); savedInput.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var savedLabel = new Label { Text = "Game đã lưu • chọn tên game để điền Place ID", Dock = DockStyle.Fill };
        savedInput.Controls.Add(savedLabel, 0, 0); savedInput.SetColumnSpan(savedLabel, 2);
        savedInput.Controls.Add(savedGames, 0, 1); savedInput.Controls.Add(manageGames, 1, 1); layout.Controls.Add(savedInput);
        savedGames.SelectedIndexChanged += (_, _) =>
        {
            if (savedGames.SelectedItem is SavedGame game) { place.Text = game.PlaceId.ToString(); Note("Đã chọn " + game.Name + ". Bấm Mở game để vào bằng tài khoản đã chọn."); }
            else Note("Chọn game đã lưu hoặc nhập Place ID/link game ở ô bên dưới.");
        };
        place.TextChanged += (_, _) =>
        {
            if (savedGames.Items.Count == 0) return;
            int selected = 0;
            if (long.TryParse(place.Text, out long id))
                for (int i = 1; i < savedGames.Items.Count; i++) if (((SavedGame)savedGames.Items[i]!).PlaceId == id) selected = i;
            if (savedGames.SelectedIndex != selected) savedGames.SelectedIndex = selected;
        };
        manageGames.Click += (_, _) => ManageGames();
        var gameInput = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty };
        gameInput.RowStyles.Add(new RowStyle(SizeType.Absolute, 19));
        gameInput.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        gameInput.Controls.Add(new Label { Text = "Game cần mở • nhập Place ID hoặc link game", Dock = DockStyle.Fill });
        gameInput.Controls.Add(place); layout.Controls.Add(gameInput);
        var modeInput = new TableLayoutPanel { Dock = DockStyle.Fill, RowCount = 2, ColumnCount = 1, Margin = Padding.Empty };
        modeInput.RowStyles.Add(new RowStyle(SizeType.Absolute, 23)); modeInput.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        var modeCaption = new Label { Dock = DockStyle.Fill };
        modeInput.Controls.Add(modeCaption);
        launchMode.Items.AddRange(["Chỉ vé — không giữ Mutex", "Vé + Mutex đang giữ"]);
        launchMode.SelectedIndexChanged += (_, _) => modeCaption.Text = launchMode.SelectedIndex == 0
            ? "Chỉ vé • có thể thay thế client đang chạy, chưa đạt multi trong lần thử này"
            : "Vé + Mutex • cần trạng thái Đã giữ Mutex";
        launchMode.SelectedIndex = guardState() == RunState.Holding ? 1 : 0;
        modeInput.Controls.Add(launchMode); layout.Controls.Add(modeInput);
        launch.Click += async (_, _) => await LaunchSelected(); layout.Controls.Add(launch);
        launch.Enabled = allowLaunch;
        if (!allowLaunch) { launch.Text = "Cửa sổ đăng nhập riêng • mở game ở app chính"; Text = "Đăng nhập tài khoản • giữ nguyên game"; }
        layout.Controls.Add(message);
        cancel.Click += (_, _) => current?.Cancel(); cancel.Enabled = false;
        finishLogin.Click += (_, _) => { captureRequested = true; Note("Đang yêu cầu kiểm tra phiên. Bạn có thể tiếp tục xác minh trong trình duyệt nếu chưa hoàn tất."); };
        var completionButtons = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        completionButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50)); completionButtons.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        completionButtons.Controls.Add(finishLogin); completionButtons.Controls.Add(cancel); layout.Controls.Add(completionButtons);
        FormClosing += (_, _) => { closing.Cancel(); current?.Cancel(); };
        FormClosed += (_, _) => { api.Dispose(); closing.Dispose(); };
        Reload();
        message.Text = "Chọn tài khoản và game để mở client. Vé đăng nhập không được lưu hoặc ghi log.\nChưa xác nhận chạy được nhiều client đồng thời.";
        ReloadGames();
        if (!allowLaunch)
        {
            for (int row = 0; row < layout.Controls.Count; row++)
                layout.SetCellPosition(layout.Controls[row], new TableLayoutPanelCellPosition(0, row));
            savedInput.Visible = gameInput.Visible = modeInput.Visible = launch.Visible = false;
            foreach (int row in new[] { 3, 4, 5, 6 }) layout.RowStyles[row].Height = 0;
            ClientSize = new Size(840, 602); MinimumSize = new Size(850, 632);
            Note("Bấm Đăng nhập trình duyệt, tự hoàn tất đăng nhập/CAPTCHA rồi quay lại bấm Đã đăng nhập xong. Sau khi lưu thành công, mở lại bảng tài khoản ở app chính để đọc phiên mới.");
        }
    }

    void ReloadGames(long select = 0)
    {
        try
        {
            var games = gameLibrary.Load();
            savedGames.Items.Clear(); savedGames.Items.Add("Chọn game đã lưu…");
            foreach (var game in games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)) savedGames.Items.Add(game);
            if (select == 0) long.TryParse(place.Text, out select);
            savedGames.SelectedIndex = 0;
            for (int i = 1; i < savedGames.Items.Count; i++) if (((SavedGame)savedGames.Items[i]!).PlaceId == select) savedGames.SelectedIndex = i;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or AccountException)
        { savedGames.Items.Clear(); Note("Không đọc được danh sách game. File được giữ nguyên. Bạn vẫn có thể nhập Place ID bên dưới."); log("GAME_LIBRARY_LOAD_FAILED type=" + ex.GetType().Name); }
    }
    void ManageGames()
    {
        if (busy) return;
        try
        {
            using var dialog = new GameLibraryForm(gameLibrary, place.Text); dialog.ShowDialog(this);
            ReloadGames(dialog.SelectedPlaceId);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException or AccountException)
        { Note("Không mở được danh sách game. File cũ được giữ nguyên. Bạn vẫn có thể nhập Place ID bên dưới."); log("GAME_LIBRARY_OPEN_FAILED type=" + ex.GetType().Name); }
    }

    void AddButton(string text, Func<Task> handler)
    {
        var button = new Button { Text = text, AutoSize = true, Height = 34, Padding = new Padding(5) };
        button.Click += async (_, _) => await handler(); buttons.Controls.Add(button);
    }
    void Reload(long select = 0)
    {
        list.Items.Clear(); foreach (var account in accounts.OrderBy(a => a.Username)) list.Items.Add(account);
        for (int i = 0; i < list.Items.Count; i++) if (((SavedAccount)list.Items[i]!).UserId == select) list.SelectedIndex = i;
        if (list.SelectedIndex < 0 && list.Items.Count > 0) list.SelectedIndex = 0;
    }
    SavedAccount Selected() => list.SelectedItem as SavedAccount ?? throw new AccountException("Bạn chưa chọn tài khoản.");
    void Note(string text) { if (!IsDisposed && !Disposing) message.Text = text; }
    Task OpenNativeLogin() => Operation("NATIVE_LOGIN", _ =>
    {
        if (guardState() == RunState.Holding)
        {
            using var check = new ClientMonitor(_ => { });
            if (check.ScanRoblox().Count > 0 && MessageBox.Show(this,
                "Thử mở thêm giao diện Roblox bằng -app, không truyền vé/cookie. Cửa sổ mới có thể dùng lại account cũ. Chưa xác nhận nó sẽ hiện màn hình đăng nhập hoặc giữ được hai client. Tiếp tục phép thử?",
                "Thử client native thứ hai", MessageBoxButtons.YesNo, MessageBoxIcon.Information,
                MessageBoxDefaultButton.Button2) != DialogResult.Yes) return Task.CompletedTask;
        }
        int pid = NativeClientLogin.Open(guardState);
        log("NATIVE_LOGIN_REQUESTED pid=" + pid + " ticket=false guard=" + guardState());
        Note("Đã mở ứng dụng Roblox. Bạn tự đăng nhập trong Roblox. Nếu có phiên cũ, Roblox có thể dùng lại; tool không ép đăng xuất. Phiên trong client chưa được tự lưu vào kho account của tool.");
        return Task.CompletedTask;
    });
    async Task Operation(string name, Func<CancellationToken, Task> action)
    {
        if (busy) return;
        busy = true; buttons.Enabled = launch.Enabled = list.Enabled = place.Enabled = savedGames.Enabled = manageGames.Enabled = launchMode.Enabled = false; cancel.Enabled = true;
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(closing.Token);
        current = cancellation;
        bool focusPlace = false;
        try { await action(cancellation.Token); }
        catch (AccountException ex)
        {
            Note(ex.Message); log(name + " từ chối reason=" + ex.Code + ". Không ghi dữ liệu xác thực.");
            focusPlace = ex.Code is "PLACE_REQUIRED" or "PLACE_INVALID";
        }
        catch (OperationCanceledException) { Note("Đã hủy hoặc hết thời gian chờ."); log(name + " đã hủy hoặc timeout."); }
        catch (Exception ex)
        { Note("Thao tác chưa hoàn tất. Kiểm tra kết nối hoặc quyền lưu file rồi thử lại. Không tự mở lại client."); log(name + " lỗi loại " + ex.GetType().Name + ". Không ghi thông tin nhạy cảm."); }
        finally
        {
            current = null; busy = false;
            if (!IsDisposed && !Disposing)
            {
                buttons.Enabled = launch.Enabled = list.Enabled = place.Enabled = savedGames.Enabled = manageGames.Enabled = launchMode.Enabled = true; cancel.Enabled = false;
                launch.Enabled = allowLaunch;
                if (focusPlace) { place.Focus(); place.SelectAll(); }
            }
        }
    }
    long ReadPlace()
    {
        long id = GameLauncher.ParsePlace(place.Text);
        try { lastPlace.Save(id); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        { log("LAST_PLACE_SAVE_FAILED type=" + ex.GetType().Name); }
        return id;
    }
    async Task SaveCookie(string cookie, CancellationToken token)
    {
        Note("Đang kiểm tra phiên trực tiếp với Roblox...");
        var account = await api.Authenticate(cookie, token);
        token.ThrowIfCancellationRequested();
        var next = accounts.Where(a => a.UserId != account.UserId).Append(account).ToList();
        store.Save(next); accounts.Clear(); accounts.AddRange(next); Reload(account.UserId);
        Note("Đã xác thực và lưu mã hóa tài khoản " + account.Username + ".");
        log("ACCOUNT_SAVED userId=" + account.UserId);
    }
    async Task LoginBrowser()
    {
        if (MessageBox.Show(this,
            "App sẽ mở một profile Edge/Chrome riêng để bạn đăng nhập trên roblox.com. App đọc cookie phiên của profile này qua debugging cục bộ rồi lưu mã hóa bằng Windows.\n\nCookie cho phép đăng nhập tài khoản. Không gửi nó vào chat. Bạn đồng ý để app đọc và lưu phiên này?",
            "Thêm tài khoản", MessageBoxButtons.YesNo, MessageBoxIcon.Information, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
        await Operation("LOGIN", async token =>
        {
            captureRequested = false; finishLogin.Enabled = true;
            try
            {
                string cookie = await BrowserLogin.Login(token, Note, () =>
                { bool requested = captureRequested; captureRequested = false; return requested; });
                await SaveCookie(cookie, token);
            }
            finally { captureRequested = false; if (!IsDisposed && !Disposing) finishLogin.Enabled = false; }
        });
    }
    async Task ImportCookie()
    {
        using var input = new Form { Text = "Thêm phiên đăng nhập", StartPosition = FormStartPosition.CenterParent,
            ClientSize = new Size(650, 235), FormBorderStyle = FormBorderStyle.FixedDialog, MinimizeBox = false, MaximizeBox = false, Font = Font };
        var description = new Label { Text = "Dán giá trị .ROBLOSECURITY của tài khoản bạn sở hữu.\nApp gửi nó tới Roblox để xác thực và lưu mã hóa trên máy này.\nKhông dán mật khẩu hoặc toàn bộ header.", Location = new Point(18, 15), Size = new Size(610, 75) };
        var secret = new TextBox { UseSystemPasswordChar = true, Location = new Point(18, 100), Width = 610, MaxLength = 16400, AccessibleName = "Cookie phiên Roblox" };
        var ok = new Button { Text = "Xác thực và lưu", DialogResult = DialogResult.OK, Location = new Point(415, 160), Size = new Size(210, 36) };
        var back = new Button { Text = "Hủy", DialogResult = DialogResult.Cancel, Location = new Point(290, 160), Size = new Size(110, 36) };
        input.Controls.AddRange([description, secret, ok, back]); input.AcceptButton = ok; input.CancelButton = back;
        if (input.ShowDialog(this) != DialogResult.OK) return;
        string cookie = secret.Text; secret.Clear();
        await Operation("IMPORT", token => SaveCookie(cookie, token));
    }
    async Task ValidateSelected()
    {
        await Operation("VALIDATE", async token =>
        {
            var old = Selected();
            var verified = await api.Authenticate(old.Cookie, token);
            if (verified.UserId != old.UserId) throw new AccountException("Phiên không khớp tài khoản đã lưu. Hãy thêm lại tài khoản.");
            Note("Phiên của " + verified.Username + " còn hợp lệ."); log("ACCOUNT_VALID userId=" + verified.UserId);
        });
    }
    async Task ProbeTicket()
    {
        await Operation("TICKET_PROBE", async token =>
        {
            var account = Selected(); long placeId = ReadPlace();
            Note("Đang xác thực và xin vé thử. Không mở client...");
            var verified = await api.Authenticate(account.Cookie, token);
            if (verified.UserId != account.UserId) throw new AccountException("Phiên không khớp tài khoản đã lưu.");
            _ = await api.Ticket(account.Cookie, placeId, token);
            token.ThrowIfCancellationRequested();
            Note("Roblox đã cấp vé cho tài khoản này. Vé được bỏ sau phép thử, không mở client và không ghi log giá trị vé.");
            log($"TICKET_READY userId={account.UserId} placeId={placeId} launch=false");
        });
    }
    Task DeleteSelected()
    {
        return Operation("DELETE_ACCOUNT", _ =>
        {
            var account = Selected();
            if (MessageBox.Show(this, "Xóa phiên đã lưu của " + account.Username + " khỏi tool? Không đăng xuất Roblox trên thiết bị khác.",
                "Xóa tài khoản", MessageBoxButtons.YesNo) != DialogResult.Yes) return Task.CompletedTask;
            var next = accounts.Where(a => a.UserId != account.UserId).ToList();
            store.Save(next); accounts.Clear(); accounts.AddRange(next); Reload(); Note("Đã xóa phiên khỏi tool.");
            log("ACCOUNT_REMOVED userId=" + account.UserId); return Task.CompletedTask;
        });
    }
    async Task LaunchSelected()
    {
        if (!allowLaunch) return;
        await Operation("LAUNCH", async token =>
        {
            var account = Selected(); long placeId = ReadPlace();
            var mode = launchMode.SelectedIndex == 0 ? LaunchMode.TicketOnly : LaunchMode.TicketWithMutex;
            LaunchPolicy.Validate(mode, guardState());
            // An existing game may be replaced despite holding a Mutex. Ask before requesting a ticket.
            using var check = new ClientMonitor(_ => { });
            var before = check.ScanRoblox().Select(row => row.Pid).ToHashSet();
            if (before.Count > 0 && MessageBox.Show(this,
                mode == LaunchMode.TicketOnly
                    ? "Chỉ vé đã làm client trước thoát trong phép thử trên máy này. Mở tiếp có thể thay thế game đang chơi. Vẫn thử mở bằng vé?"
                    : "Đang có Roblox chạy. Lần mở này có thể ảnh hưởng phiên đang chơi. Bạn có muốn thử mở thêm client ngay không?",
                "Thử multi-client", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            log($"LAUNCH_ATTEMPT userId={account.UserId} placeId={placeId} mode={mode} guard={guardState()} existing=[{string.Join(",", before.Order())}]");
            Note("Đang xác thực tài khoản và xin vé đăng nhập...");
            var verified = await api.Authenticate(account.Cookie, token);
            if (verified.UserId != account.UserId) throw new AccountException("Phiên không khớp tài khoản. Không mở client.");
            var ticket = await api.Ticket(account.Cookie, placeId, token);
            token.ThrowIfCancellationRequested();
            LaunchPolicy.Validate(mode, guardState());
            var now = check.ScanRoblox().Select(row => row.Pid).ToHashSet();
            if (now.Except(before).Any() && MessageBox.Show(this,
                "Có phiên Roblox mới xuất hiện trong lúc lấy vé. Mở client có thể ảnh hưởng phiên đó. Vẫn thử mở?",
                "Phiên game thay đổi", MessageBoxButtons.YesNo, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            LaunchPolicy.Validate(mode, guardState());
            GameLauncher.Launch(ticket, placeId);
            log($"LAUNCH_REQUESTED userId={account.UserId} placeId={placeId} mode={mode} guard={guardState()}");
            Note("Đã gửi lệnh mở Roblox. Xem PID/cửa sổ ở giao diện chính. Chưa xác nhận tài khoản đã vào game.");
        });
    }
}
