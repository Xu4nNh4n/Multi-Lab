using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed class SavedAccount
{
    public long UserId { get; set; }
    public string Username { get; set; } = "";
    public string DisplayName { get; set; } = "";
    public string Cookie { get; set; } = "";
    public override string ToString() => Username + " (" + UserId + ")";
}

internal static class SessionCookie
{
    internal static string Validate(string raw)
    {
        if (string.IsNullOrWhiteSpace(raw)) throw new AccountException("Chưa nhập cookie phiên Roblox.");
        string value = raw.Trim();
        if (value.StartsWith(".ROBLOSECURITY=", StringComparison.Ordinal)) value = value[15..];
        if (value.Length < 40 || value.Length > 16384 || value.Any(c => c < 33 || c > 126 || c is ';' or '"' or ','))
            throw new AccountException("Cookie không đúng định dạng. Chỉ nhập giá trị .ROBLOSECURITY, không nhập toàn bộ header.");
        return value;
    }
}

internal sealed class AccountException(string message, string code = "ACCOUNT_REJECTED") : Exception(message)
{
    public string Code { get; } = code;
}

internal sealed class AccountStore(string path)
{
    sealed class Envelope
    {
        public int Version { get; set; } = 1;
        public List<SavedAccount> Accounts { get; set; } = [];
    }
    static readonly byte[] Entropy = Encoding.UTF8.GetBytes("RobloxMultiLabCSharp.accounts.v1");
    public List<SavedAccount> Load()
    {
        if (!File.Exists(path)) return [];
        if (new FileInfo(path).Length > 4 * 1024 * 1024) throw new AccountException("File tài khoản quá lớn. Không tự ghi đè file này.");
        byte[] clear = ProtectedData.Unprotect(File.ReadAllBytes(path), Entropy, DataProtectionScope.CurrentUser);
        try
        {
            var envelope = JsonSerializer.Deserialize<Envelope>(clear) ?? throw new AccountException("File tài khoản không hợp lệ.");
            if (envelope.Version != 1 || envelope.Accounts is null || envelope.Accounts.Count > 200)
                throw new AccountException("Không hỗ trợ định dạng file tài khoản này.");
            var ids = new HashSet<long>();
            foreach (var account in envelope.Accounts)
            {
                if (account is null || account.UserId <= 0 || !ids.Add(account.UserId) || string.IsNullOrWhiteSpace(account.Username))
                    throw new AccountException("Dữ liệu tài khoản không hợp lệ.");
                account.Cookie = SessionCookie.Validate(account.Cookie);
            }
            return envelope.Accounts;
        }
        finally { CryptographicOperations.ZeroMemory(clear); }
    }
    public void Save(IReadOnlyCollection<SavedAccount> accounts)
    {
        if (accounts.Count > 200 || accounts.Any(a => a.UserId <= 0) || accounts.Select(a => a.UserId).Distinct().Count() != accounts.Count)
            throw new AccountException("Danh sách tài khoản không hợp lệ.");
        foreach (var account in accounts) SessionCookie.Validate(account.Cookie);
        byte[] clear = JsonSerializer.SerializeToUtf8Bytes(new Envelope { Accounts = accounts.ToList() });
        byte[] encrypted;
        try { encrypted = ProtectedData.Protect(clear, Entropy, DataProtectionScope.CurrentUser); }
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
}
