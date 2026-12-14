using System.Security.Cryptography;

namespace RobloxMultiLab;

internal sealed class NativeAccountsPanel : UserControl
{
    readonly NativeAccountVault vault = new(NativeAccountVault.DefaultPath);
    readonly ListBox list = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false, Font = LabTheme.Body, ItemHeight = 32 };
    readonly Label result = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly LabButton edit = LabTheme.Button("Sửa", false, 80), remove = LabTheme.Button("Xóa", false, 80);
    readonly LabButton copyUser = LabTheme.Button("Chép username", true, 180), copyPass = LabTheme.Button("Chép mật khẩu", false, 180);
    readonly System.Windows.Forms.Timer clipboardTimer = new() { Interval = 30000 };
    readonly bool preview;
    List<NativeAccount> accounts = [];
    string? clipboardMarker;
    bool available;
    internal NativeAccountsPanel(bool preview)
    {
        this.preview = preview;
        Dock = DockStyle.Fill; BackColor = LabTheme.Background;
        var root = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
        root.RowStyles.Add(new(SizeType.Absolute, 126)); root.RowStyles.Add(new(SizeType.Absolute, 52));
        root.RowStyles.Add(new(SizeType.Percent, 100)); root.RowStyles.Add(new(SizeType.Absolute, 56)); root.RowStyles.Add(new(SizeType.Absolute, 95)); Controls.Add(root);
        var intro = new LabPanel { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 12), Padding = new(18) };
        var title = LabTheme.Label("Tài khoản lưu trên máy", LabTheme.Bold); title.Dock = DockStyle.Top; title.Height = 30;
        var note = LabTheme.Label("Kho này hỗ trợ chép username/mật khẩu để bạn tự đăng nhập trong Roblox.\nMuốn lưu phiên đăng nhập bằng cookie, chọn tab Phiên cookie phía trên.", LabTheme.Small, LabTheme.Muted);
        note.Dock = DockStyle.Fill; note.AutoEllipsis = false; intro.Controls.Add(note); intro.Controls.Add(title); root.Controls.Add(intro);
        var tools = new FlowLayoutPanel { Dock = DockStyle.Fill, WrapContents = false };
        var add = LabTheme.Button("+ Thêm tài khoản", true, 185); var reload = LabTheme.Button("Tải lại", false, 110);
        tools.Controls.AddRange([add, edit, remove, reload]); root.Controls.Add(tools);
        list.BackColor = LabTheme.Surface; list.ForeColor = LabTheme.Text; list.AccessibleName = "Tài khoản đã lưu"; root.Controls.Add(list);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Fill, Padding = new(0, 8, 0, 0), WrapContents = false };
        actions.Controls.AddRange([copyUser, copyPass]); root.Controls.Add(actions);
        result.Dock = DockStyle.Fill; result.AutoEllipsis = false; result.Padding = new(2, 8, 2, 0); root.Controls.Add(result);
        add.Enabled = reload.Enabled = !preview;
        add.Click += (_, _) => EditAccount(null); edit.Click += (_, _) => { if (Selected is { } a) EditAccount(a); };
        remove.Click += (_, _) => DeleteSelected(); reload.Click += (_, _) => Reload();
        list.SelectedIndexChanged += (_, _) => UpdateSelection();
        copyUser.Click += (_, _) => { if (Selected is { } a) Copy(a.Username, false); };
        copyPass.Click += (_, _) => { if (Selected is { } a) Run(() => Copy(NativeAccountVault.ReadPassword(a), true)); };
        clipboardTimer.Tick += (_, _) => ClearOwnClipboard();
        UpdateSelection();
    }
    internal void Reload()
    {
        if (preview) { result.Text = "Bản xem trước không đọc kho tài khoản."; return; }
        Run(() =>
        {
            Guid? selectedId = Selected?.Id;
            available = false; accounts = vault.Load(); available = true; RefreshList(selectedId);
            result.Text = $"Đã lưu {accounts.Count} tài khoản · dữ liệu mã hóa cho tài khoản Windows hiện tại. Mật khẩu chỉ được chép khi bạn bấm nút; clipboard xóa sau 30 giây nếu chưa bị thay đổi.";
        });
    }
    NativeAccount? Selected => list.SelectedItem as NativeAccount;
    void UpdateSelection()
    {
        edit.Enabled = remove.Enabled = copyUser.Enabled = !preview && available && Selected != null;
        copyPass.Enabled = copyUser.Enabled && Selected!.PasswordCipher.Length != 0;
    }
    void RefreshList(Guid? id = null)
    {
        list.BeginUpdate(); list.Items.Clear(); foreach (var a in accounts) list.Items.Add(a);
        if (id is { } target) list.SelectedItem = accounts.Find(a => a.Id == target);
        list.EndUpdate(); UpdateSelection();
    }
    void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) when (ex is AccountException or CryptographicException or IOException or UnauthorizedAccessException or System.Text.Json.JsonException or System.Runtime.InteropServices.ExternalException)
        {
            result.Text = ex is AccountException ? ex.Message : "Chưa đọc/ghi được kho hoặc clipboard. Dữ liệu cũ được giữ nguyên. Hãy tải lại kho trước khi thử tiếp.";
            UpdateSelection();
        }
    }
    void EditAccount(NativeAccount? existing)
    {
        if (preview) return;
        Run(() =>
        {
            // Reload on every mutation. Never migrate or overwrite the legacy cookie vault.
            accounts = vault.Load(); available = true;
            if (existing != null) existing = accounts.SingleOrDefault(a => a.Id == existing.Id) ?? throw new AccountException("Tài khoản đã thay đổi. Hãy tải lại.");
            using var dialog = new NativeAccountEditor(existing);
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK || dialog.Value is not { } saved) return;
            var next = accounts.Where(a => a.Id != saved.Id).Append(saved).OrderBy(a => a.Label, StringComparer.OrdinalIgnoreCase).ToList();
            vault.Save(next); accounts = next; RefreshList(saved.Id);
            result.Text = "Đã lưu @" + saved.Username + ". Chọn Chép username hoặc Chép mật khẩu để tự đăng nhập trong Roblox.";
        });
    }
    void DeleteSelected()
    {
        if (preview || Selected is not { } selected) return;
        if (MessageBox.Show(this, "Xóa @" + selected.Username + " khỏi kho? Không đăng xuất hoặc đóng Roblox.", "Xóa tài khoản đã lưu", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
        Run(() => { var next = vault.Load().Where(a => a.Id != selected.Id).ToList(); vault.Save(next); accounts = next; RefreshList(); result.Text = "Đã xóa khỏi kho. Không đăng xuất hoặc đóng game."; });
    }
    void Copy(string text, bool password)
    {
        Run(() =>
        {
            if (text.Length == 0) return;
            string marker = Guid.NewGuid().ToString("N"); var data = new DataObject(); data.SetText(text);
            // Windows honors these formats to opt sensitive clipboard content out
            // of history and cloud sync. Other clipboard tools may still read it.
            data.SetData("CanIncludeInClipboardHistory", new MemoryStream(BitConverter.GetBytes(0)));
            data.SetData("CanUploadToCloudClipboard", new MemoryStream(BitConverter.GetBytes(0)));
            data.SetData("ExcludeClipboardContentFromMonitorProcessing", new MemoryStream([0]));
            data.SetData("MultiLab.NativeVault.Marker", marker);
            Clipboard.SetDataObject(data, true); clipboardMarker = marker; clipboardTimer.Stop(); clipboardTimer.Start();
            result.Text = password ? "Đã chép mật khẩu · bạn tự dán vào Roblox. Clipboard sẽ xóa sau 30 giây nếu vẫn là nội dung này." : "Đã chép username · bạn tự dán vào Roblox. Chép mật khẩu sau khi đã dán username.";
        });
    }
    void ClearOwnClipboard()
    {
        clipboardTimer.Stop();
        if (clipboardMarker is not { } marker) return;
        try { if (Clipboard.TryGetData<string>("MultiLab.NativeVault.Marker", out var current) && current == marker) Clipboard.Clear(); clipboardMarker = null; }
        catch (System.Runtime.InteropServices.ExternalException) { clipboardTimer.Start(); }
    }
    protected override void Dispose(bool disposing)
    { if (disposing) { ClearOwnClipboard(); clipboardTimer.Stop(); clipboardTimer.Dispose(); } base.Dispose(disposing); }
}

internal sealed class NativeAccountEditor : Form
{
    internal NativeAccount? Value { get; private set; }
    internal NativeAccountEditor(NativeAccount? existing)
    {
        Text = existing == null ? "Thêm tài khoản" : "Sửa tài khoản"; Font = LabTheme.Body; BackColor = LabTheme.Background; ForeColor = LabTheme.Text;
        ClientSize = new(520, 415); FormBorderStyle = FormBorderStyle.FixedDialog; MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent; ShowInTaskbar = false;
        var label = Field("Tên gợi nhớ", 24, existing?.Label ?? "", 64);
        var user = Field("Username Roblox", 100, existing?.Username ?? "", 20);
        var password = Field(existing == null ? "Mật khẩu · có thể để trống" : "Mật khẩu mới · để trống để giữ mật khẩu cũ", 176, "", 512); password.UseSystemPasswordChar = true;
        var erase = new LabCheckBox { Text = "Chỉ lưu tên acc, bỏ mật khẩu đã lưu", AutoSize = true, Left = 24, Top = 260 }; Controls.Add(erase);
        var note = LabTheme.Label("Lưu vào kho không đăng nhập Roblox. Không gửi mật khẩu qua chat. DPAPI không bảo vệ trước mã độc chạy cùng tài khoản Windows.", LabTheme.Small, LabTheme.Muted);
        note.SetBounds(24, 291, 470, 48); note.AutoEllipsis = false; Controls.Add(note);
        var save = LabTheme.Button("Lưu tài khoản", true, 160); save.SetBounds(178, 357, 160, 38);
        var cancel = LabTheme.Button("Hủy", false, 140); cancel.SetBounds(354, 357, 140, 38); cancel.DialogResult = DialogResult.Cancel;
        Controls.AddRange([save, cancel]); AcceptButton = save; CancelButton = cancel;
        save.Click += (_, _) =>
        {
            try { Value = NativeAccountVault.Create(label.Text, user.Text, password.Text, existing, erase.Checked); password.Clear(); DialogResult = DialogResult.OK; }
            catch (AccountException ex) { MessageBox.Show(this, ex.Message, "Chưa lưu được", MessageBoxButtons.OK, MessageBoxIcon.Information); }
        };
        FormClosed += (_, _) => password.Clear();
    }
    TextBox Field(string caption, int top, string value, int length)
    {
        var label = LabTheme.Label(caption, LabTheme.Small, LabTheme.Muted); label.SetBounds(24, top, 470, 23);
        var box = new TextBox { Text = value, MaxLength = length, Font = LabTheme.Body, BackColor = LabTheme.Surface, ForeColor = LabTheme.Text, BorderStyle = BorderStyle.FixedSingle };
        box.SetBounds(24, top + 27, 470, 30); Controls.AddRange([label, box]); return box;
    }
}
