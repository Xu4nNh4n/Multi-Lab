using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

// Separate from native username/password storage and the retired accounts.dat.
// Only cookies explicitly pasted and verified by the user are stored here.
internal sealed class CookieAccountVault(string path) : ICookieAccountStore
{
    CookieAccount ICookieAccountStore.Get(Guid id) => Get(id);
    PastedCookie ICookieAccountStore.ReadSession(CookieAccount account) => ReadCookie(account);
    void ICookieAccountStore.MarkNeedsUpdate(CookieAccount account) => MarkNeedsUpdate(account);
    void ICookieAccountStore.RestoreVerifiedSession(CookieAccount account) => RestoreVerifiedSession(account);
    sealed record Envelope(int Version, List<CookieAccount> Accounts);
    static readonly byte[] FileEntropy = Encoding.UTF8.GetBytes("MultiLab.CookieAccounts.File.v1");
    static readonly byte[] CookieEntropy = Encoding.UTF8.GetBytes("MultiLab.CookieAccounts.Secret.v1");
    internal static string DefaultPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "cookie-accounts-v1.dat");
    internal List<CookieAccount> Load()
    {
        if (!File.Exists(path)) return [];
        if (new FileInfo(path).Length > 8 * 1024 * 1024) throw new AccountException("Kho cookie quá lớn. Chưa thay đổi file.", "COOKIE_VAULT_INVALID");
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(path), FileEntropy, DataProtectionScope.CurrentUser);
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(clear);
            if (envelope is not { Version: 1, Accounts: not null }) throw new AccountException("Kho cookie không đúng định dạng.", "COOKIE_VAULT_INVALID");
            Validate(envelope.Accounts); return envelope.Accounts;
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    void Save(List<CookieAccount> accounts)
    {
        if (File.Exists(path)) Load(); // Never overwrite corrupt or inaccessible data.
        Validate(accounts);
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(new Envelope(1, accounts)), encrypted;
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
    internal CookieAccount Upsert(ImportedCookieUser user, PastedCookie cookie, string label, long? place, Guid? expectedAccount = null)
    {
        var accounts = Load();
        var previous = expectedAccount == null ? accounts.SingleOrDefault(a => a.UserId == user.Id) : accounts.SingleOrDefault(a => a.Id == expectedAccount);
        if (expectedAccount != null && (previous == null || previous.UserId != user.Id))
            throw new AccountException("Cookie thuộc account khác. Dùng Thêm cookie để lưu account đó; account đang chọn được giữ nguyên.", "COOKIE_ACCOUNT_MISMATCH");
        byte[] bytes = Encoding.UTF8.GetBytes(cookie.Value); string cipher;
        try { cipher = Convert.ToBase64String(ProtectedData.Protect(bytes, CookieEntropy, DataProtectionScope.CurrentUser)); }
        finally { CryptographicOperations.ZeroMemory(bytes); }
        var entry = new CookieAccount(previous?.Id ?? Guid.NewGuid(), user.Id, user.Name,
            string.IsNullOrWhiteSpace(label) ? previous?.Label ?? user.Name : label.Trim(), cipher, place, "ready");
        accounts.RemoveAll(a => a.Id == entry.Id); accounts.Add(entry); Save(accounts); return entry;
    }
    internal static PastedCookie ReadCookie(CookieAccount account)
    {
        byte[] clear = ProtectedData.Unprotect(Convert.FromBase64String(account.CookieCipher), CookieEntropy, DataProtectionScope.CurrentUser);
        try { return PastedCookie.Parse(Encoding.UTF8.GetString(clear)); }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    internal CookieAccount Get(Guid id) => Load().SingleOrDefault(a => a.Id == id)
        ?? throw new AccountException("Account không còn trong kho. Hãy tải lại danh sách.", "COOKIE_ACCOUNT_MISSING");
    internal CookieAccount SetPlace(Guid id, long? place)
    {
        var accounts = Load(); int index = accounts.FindIndex(a => a.Id == id);
        if (index < 0) throw new AccountException("Account không còn trong kho.", "COOKIE_ACCOUNT_MISSING");
        accounts[index] = accounts[index] with { PlaceId = place }; Save(accounts); return accounts[index];
    }
    internal void MarkNeedsUpdate(CookieAccount expected)
    {
        var accounts = Load(); int index = accounts.FindIndex(a => a.Id == expected.Id && a.CookieCipher == expected.CookieCipher);
        if (index < 0) return; // A newly replaced cookie must not inherit an older request's failure.
        accounts[index] = accounts[index] with { Status = "needs-update" }; Save(accounts);
    }
    internal void Remove(Guid id) { var accounts = Load(); accounts.RemoveAll(a => a.Id == id); Save(accounts); }
    internal void RestoreVerifiedSession(CookieAccount expected)
    {
        var accounts = Load(); int index = accounts.FindIndex(a => a.Id == expected.Id && a.CookieCipher == expected.CookieCipher);
        if (index < 0) throw new AccountException("Account đã thay đổi trong lúc kiểm tra. Chọn lại account để tiếp tục.", "COOKIE_ACCOUNT_CHANGED");
        if (accounts[index].Status == "ready") return;
        accounts[index] = accounts[index] with { Status = "ready" }; Save(accounts);
    }
    static void Validate(IReadOnlyCollection<CookieAccount> accounts)
    {
        if (accounts.Count > 100) throw new AccountException("Kho cookie tối đa 100 account.", "COOKIE_VAULT_INVALID");
        var ids = new HashSet<Guid>(); var users = new HashSet<long>();
        foreach (var a in accounts)
        {
            if (a == null || a.Id == Guid.Empty || !ids.Add(a.Id) || a.UserId <= 0 || !users.Add(a.UserId) ||
                a.Username == null || a.Username.Length is < 3 or > 20 || a.Username.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_') ||
                string.IsNullOrWhiteSpace(a.Label) || a.Label.Length > 64 || a.Label.Any(char.IsControl) ||
                a.CookieCipher == null || a.CookieCipher.Length is < 32 or > 100000 || a.PlaceId is <= 0 || a.Status is not ("ready" or "needs-update"))
                throw new AccountException("Thông tin account cookie không hợp lệ. Chưa thay đổi kho.", "COOKIE_VAULT_INVALID");
            try { _ = Convert.FromBase64String(a.CookieCipher); }
            catch (FormatException) { throw new AccountException("Dữ liệu cookie đã lưu không hợp lệ.", "COOKIE_VAULT_INVALID"); }
        }
    }
}
