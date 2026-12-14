namespace RobloxMultiLab;

internal sealed class CookieImportForm : Form
{
    readonly TextBox cookie = new() { UseSystemPasswordChar = true, MaxLength = 33000, AccessibleName = "Giá trị cookie .ROBLOSECURITY" };
    readonly TextBox label = new() { MaxLength = 64, AccessibleName = "Tên gợi nhớ account" };
    readonly TextBox game = new() { AccessibleName = "Place ID hoặc link game, để trống mở Home" };
    readonly Label result = LabTheme.Label("Cookie được mã hóa cho user Windows hiện tại. Không ghi cookie vào log. Không tự mở game khi lưu hoặc khi bật tool.", LabTheme.Small, LabTheme.Muted);
    readonly LabButton save = LabTheme.Button("Kiểm tra và lưu tài khoản", true, 250), cancel = LabTheme.Button("Đóng", false, 100);
    readonly CookieAccountVault vault;
    readonly CookieAccount? existing;
    CancellationTokenSource? cancellation;
    bool running, closing;
    internal CookieAccount? Saved { get; private set; }
    internal CookieImportForm(CookieAccountVault vault, CookieAccount? existing = null)
    {
        this.vault = vault; this.existing = existing;
        Text = existing == null ? "Thêm tài khoản bằng cookie" : "Cập nhật cookie · @" + existing.Username;
        ClientSize = new(740, 440); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        Font = LabTheme.Body; BackColor = LabTheme.Background; ForeColor = LabTheme.Text;
        var title = LabTheme.Label(existing == null ? "Lưu phiên Roblox vào kho" : "Thay cookie cho @" + existing.Username, LabTheme.Bold); title.SetBounds(24, 17, 690, 30);
        Field("Tên gợi nhớ · có thể bỏ trống", label, 57); label.Text = existing?.Label ?? "";
        Field("Dán .ROBLOSECURITY hoặc .ROBLOSECURITY=giá_trị của chính bạn", cookie, 134);
        Field("Place ID / link game · bỏ trống để mở Home", game, 211); game.Text = existing?.PlaceId?.ToString(System.Globalization.CultureInfo.InvariantCulture) ?? "";
        save.SetBounds(24, 300, 250, 40); cancel.SetBounds(288, 300, 100, 40);
        result.SetBounds(24, 355, 688, 68); result.AutoEllipsis = false;
        Controls.AddRange([title, save, cancel, result]);
        save.Click += async (_, _) => await SaveAsync(); cancel.Click += (_, _) => { cancellation?.Cancel(); if (!running) Close(); };
        FormClosing += (_, e) => { closing = true; cancellation?.Cancel(); cookie.Clear(); if (running) e.Cancel = true; };
        UiRendering.BufferTree(this);
    }
    void Field(string caption, TextBox box, int top)
    {
        var hint = LabTheme.Label(caption, LabTheme.Small, LabTheme.Muted); hint.SetBounds(24, top, 690, 24);
        box.Dock = DockStyle.Fill; box.BorderStyle = BorderStyle.None; box.BackColor = LabTheme.Surface; box.ForeColor = LabTheme.Text;
        var frame = new LabPanel { Padding = new(12, 7, 12, 6) }; frame.SetBounds(24, top + 28, 688, 36); frame.Controls.Add(box);
        Controls.AddRange([hint, frame]);
    }
    async Task SaveAsync()
    {
        if (running) return;
        try
        {
            var pasted = PastedCookie.Parse(cookie.Text);
            long? place = string.IsNullOrWhiteSpace(game.Text) ? null : GamePlace.Parse(game.Text);
            string nickname = label.Text.Trim();
            if (nickname.Length > 64 || nickname.Any(char.IsControl)) throw new AccountException("Tên gợi nhớ tối đa 64 ký tự, không xuống dòng.");
            cookie.Clear(); cancellation?.Dispose(); cancellation = new(); running = true;
            save.Enabled = cookie.Enabled = label.Enabled = game.Enabled = false; cancel.Text = "Hủy";
            result.Text = "Đang kiểm tra account với Roblox trước khi mã hóa và lưu…";
            using var api = new CookieImportClient(); var user = await api.GetUser(pasted, cancellation.Token);
            cancellation.Token.ThrowIfCancellationRequested();
            Saved = vault.Upsert(user, pasted, nickname, place, existing?.Id);
            closing = true;
        }
        catch (OperationCanceledException) { result.Text = "Đã hủy. Chưa lưu account."; }
        catch (AccountException ex) { result.Text = ex.Message; }
        catch (Exception) { result.Text = "Chưa lưu được account. Kiểm tra kết nối hoặc quyền đọc/ghi kho; không ghi dữ liệu xác thực vào log."; }
        finally
        {
            running = false; save.Enabled = cookie.Enabled = label.Enabled = game.Enabled = true; cancel.Text = "Đóng";
            if (closing && !IsDisposed) BeginInvoke(() => { if (Saved != null) DialogResult = DialogResult.OK; Close(); });
        }
    }
    protected override void Dispose(bool disposing) { if (disposing) { cancellation?.Cancel(); cancellation?.Dispose(); } base.Dispose(disposing); }
}
