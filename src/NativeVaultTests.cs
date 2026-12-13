using System.Security.Cryptography;
using System.Text;

namespace RobloxMultiLab;

internal static class NativeVaultTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Native vault DPAPI round trip encrypts metadata and individual passwords", RoundTrip),
        ("Native vault edits preserve, replace or explicitly remove passwords", Edit),
        ("Native vault rejects duplicate identities and unsafe user labels", Validation),
        ("Native vault refuses corrupt file save without overwriting evidence", Corrupt),
        ("Native vault never migrates or changes the legacy cookie file", Independent)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static void WithStore(Action<string, NativeAccountVault> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-NativeVault-Test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { string path = Path.Combine(root, "native-accounts.dat"); action(path, new NativeAccountVault(path)); }
        finally { Directory.Delete(root, true); }
    }
    static void Reject(Action action)
    {
        bool failed = false; try { action(); } catch (Exception ex) when (ex is AccountException or CryptographicException) { failed = true; }
        Check(failed, "Invalid vault operation was accepted.");
    }
    static void RoundTrip() => WithStore((path, store) =>
    {
        const string password = "Synthetic-only-password-123-☃ ";
        var a = NativeAccountVault.Create("Synthetic label", "SyntheticAccount", password);
        Check(store.Load().Count == 0 && !a.ToString().Contains(password) && !a.PasswordCipher.Contains(password), "Unsafe display or new store.");
        store.Save([a]); string raw = Encoding.UTF8.GetString(File.ReadAllBytes(path));
        Check(!raw.Contains(password) && !raw.Contains(a.Username) && !raw.Contains(a.Label), "Plaintext vault content.");
        var loaded = store.Load().Single(); Check(loaded == a && NativeAccountVault.ReadPassword(loaded) == password, "Round trip failed.");
    });
    static void Edit()
    {
        var a = NativeAccountVault.Create("", "SyntheticAccount", "Synthetic-old");
        var same = NativeAccountVault.Create("Renamed", a.Username, "", a);
        Check(same.Id == a.Id && same.PasswordCipher == a.PasswordCipher && a.Label == a.Username, "Blank edit lost password or identity.");
        var replaced = NativeAccountVault.Create("Renamed", a.Username, "Synthetic-new", same);
        Check(NativeAccountVault.ReadPassword(replaced) == "Synthetic-new", "Password update lost.");
        var removed = NativeAccountVault.Create("Renamed", a.Username, "", replaced, true);
        Check(removed.PasswordCipher.Length == 0 && NativeAccountVault.ReadPassword(removed) == "", "Explicit removal failed.");
    }
    static void Validation() => WithStore((_, store) =>
    {
        var a = NativeAccountVault.Create("", "SyntheticAccount", "");
        Reject(() => store.Save([a, a with { Id = Guid.NewGuid(), Username = "syntheticaccount" }]));
        Reject(() => NativeAccountVault.Create("bad\nlabel", "ValidName", ""));
        Reject(() => NativeAccountVault.Create("", "user\r\nname", ""));
        Reject(() => NativeAccountVault.Create("", "ab", ""));
        Reject(() => store.Save([a with { PasswordCipher = "not base64!" }]));
    });
    static void Corrupt() => WithStore((path, store) =>
    {
        var a = NativeAccountVault.Create("", "SyntheticAccount", "Synthetic-only"); store.Save([a]);
        byte[] raw = File.ReadAllBytes(path); raw[raw.Length / 2] ^= 0x40; File.WriteAllBytes(path, raw);
        Reject(() => store.Load()); Reject(() => store.Save([a]));
        Check(File.ReadAllBytes(path).SequenceEqual(raw), "Corrupt file was overwritten.");
    });
    static void Independent() => WithStore((path, store) =>
    {
        string legacy = Path.Combine(Path.GetDirectoryName(path)!, "accounts.dat"); byte[] sentinel = [2, 4, 6, 8]; File.WriteAllBytes(legacy, sentinel);
        store.Save([NativeAccountVault.Create("", "SyntheticAccount", "")]);
        Check(File.ReadAllBytes(legacy).SequenceEqual(sentinel), "Legacy data was changed.");
    });
}
