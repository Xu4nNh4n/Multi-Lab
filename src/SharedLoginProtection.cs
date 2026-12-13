namespace RobloxMultiLab;

// Inspired by RoALT. Existing files are opened read-only but never read,
// truncated, copied or decrypted. Locks apply to this Windows user's shared
// login files; this does not create persistent per-client profiles.
internal sealed class SharedLoginProtection : IDisposable
{
    readonly List<FileStream> files = [];
    internal static string Storage => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "LocalStorage");
    internal static SharedLoginProtection Acquire(string? storage = null)
    {
        string root = Path.GetFullPath(storage ?? Storage); Directory.CreateDirectory(root);
        var protection = new SharedLoginProtection();
        try
        {
            foreach (string name in new[] { "RobloxCookies.dat", "appStorage.json" }) protection.files.Add(Open(Path.Combine(root, name)));
            return protection;
        }
        catch { protection.Dispose(); throw; }
    }
    static FileStream Open(string path)
    {
        for (int attempt = 0; ; attempt++)
        {
            try { return new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.None); }
            catch (FileNotFoundException)
            {
                try
                {
                    // Only a new empty placeholder disappears on close.
                    // Existing Roblox login files are never deleted.
                    return new FileStream(path, FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 1, FileOptions.DeleteOnClose);
                }
                catch (IOException) when (attempt == 0 && File.Exists(path)) { }
            }
        }
    }
    public void Dispose() { foreach (var file in files) file.Dispose(); files.Clear(); }
}

internal sealed class GuestClientSession : IDisposable
{
    SharedLoginProtection? protection;
    internal bool Active => protection != null;
    internal int Open(Func<RunState> guard, Func<SharedLoginProtection>? acquire = null, Func<Func<RunState>, int>? launch = null)
    {
        if (guard() != RunState.Holding)
            throw new AccountException("Bật phiên nhiều cửa sổ trước khi mở cửa sổ trống.", "GUEST_GUARD_REQUIRED");
        bool fresh = protection == null;
        protection ??= (acquire ?? (() => SharedLoginProtection.Acquire()))();
        try
        {
            if (guard() != RunState.Holding)
                throw new AccountException("Khóa phiên đã dừng; chưa mở Roblox.", "GUEST_GUARD_CHANGED");
            return (launch ?? (state => NativeClientLogin.Open(state)))(guard);
        }
        catch { if (fresh) Dispose(); throw; }
    }
    internal void ReleaseWhenEmpty(int clients) { if (clients == 0) Dispose(); }
    public void Dispose() { protection?.Dispose(); protection = null; }
}
