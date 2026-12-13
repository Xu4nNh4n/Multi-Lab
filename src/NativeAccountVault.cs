using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record NativeAccount(Guid Id, string Label, string Username, string PasswordCipher)
{
    public override string ToString() => Label + " · @" + Username;
}

// Independent from the legacy cookie store. No requests, cookies, launch tickets
// or native Roblox session files are read or written by this vault.
internal sealed class NativeAccountVault(string path)
{
    sealed record Envelope(int Version, List<NativeAccount> Accounts);
    static readonly byte[] FileEntropy = Encoding.UTF8.GetBytes("MultiLab.NativeAccounts.File.v1");
    static readonly byte[] PasswordEntropy = Encoding.UTF8.GetBytes("MultiLab.NativeAccounts.Password.v1");
    internal static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "native-accounts.dat");
    internal List<NativeAccount> Load()
    {
        if (!File.Exists(path)) return [];
        if (new FileInfo(path).Length > 2 * 1024 * 1024) throw new AccountException("Kho tài khoản quá lớn. Chưa thay đổi file.");
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(path), FileEntropy, DataProtectionScope.CurrentUser);
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(clear) ?? throw new AccountException("Kho tài khoản không hợp lệ.");
            if (envelope.Version != 1 || envelope.Accounts is null) throw new AccountException("Định dạng kho chưa được hỗ trợ.");
            Validate(envelope.Accounts); return envelope.Accounts;
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    internal void Save(IReadOnlyCollection<NativeAccount> accounts)
    {
        // Refuse to replace a corrupt or inaccessible existing vault, even when
        // the caller still has an older in-memory list.
        if (File.Exists(path)) Load();
        Validate(accounts);
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, accounts.ToList()));
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(clear, FileEntropy, DataProtectionScope.CurrentUser); }
        finally { CryptographicOperations.ZeroMemory(clear); }
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { stream.Write(encrypted); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    internal static NativeAccount Create(string label, string username, string password, NativeAccount? existing = null, bool removePassword = false)
    {
        label = label.Trim(); username = username.Trim();
        if (password.Length > 512 || password.Contains('\0')) throw new AccountException("Mật khẩu vượt giới hạn lưu trữ.");
        string cipher = removePassword ? "" : password.Length == 0 ? existing?.PasswordCipher ?? "" : ProtectPassword(password);
        var entry = new NativeAccount(existing?.Id ?? Guid.NewGuid(), label.Length == 0 ? username : label, username, cipher);
        Validate([entry]); return entry;
    }
    internal static string ReadPassword(NativeAccount account)
    {
        if (account.PasswordCipher.Length == 0) return "";
        byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(account.PasswordCipher), PasswordEntropy, DataProtectionScope.CurrentUser);
        try { return Encoding.UTF8.GetString(clear); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    static string ProtectPassword(string password)
    {
        byte[] clear = Encoding.UTF8.GetBytes(password);
        try { return Convert.ToBase64String(ProtectedData.Protect(clear, PasswordEntropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    static void Validate(IReadOnlyCollection<NativeAccount> accounts)
    {
        if (accounts.Count > 200) throw new AccountException("Kho tối đa 200 tài khoản.");
        var ids = new HashSet<Guid>(); var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var a in accounts)
        {
            if (a is null || a.Id == Guid.Empty || !ids.Add(a.Id) || a.Username is null || a.Username.Length is < 3 or > 20 ||
                a.Username.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') || !names.Add(a.Username) ||
                string.IsNullOrWhiteSpace(a.Label) || a.Label.Length > 64 || a.Label.Any(char.IsControl) || a.PasswordCipher is null || a.PasswordCipher.Length > 8192)
                throw new AccountException("Tên tài khoản cần 3–20 ký tự chữ, số hoặc _. Tên gợi nhớ tối đa 64 ký tự; không thêm trùng acc.");
            if (a.PasswordCipher.Length != 0)
            {
                byte[] encrypted;
                try { encrypted = Convert.FromBase64String(a.PasswordCipher); }
                catch (FormatException) { throw new AccountException("Dữ liệu mật khẩu đã lưu không hợp lệ."); }
                byte[] clear = ProtectedData.Unprotect(encrypted, PasswordEntropy, DataProtectionScope.CurrentUser);
                try { if (clear.Length is 0 or > 2048) throw new AccountException("Dữ liệu mật khẩu đã lưu không hợp lệ."); }
                finally { CryptographicOperations.ZeroMemory(clear); }
            }
        }
    }
}
