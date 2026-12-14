using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;

namespace RobloxMultiLab;

internal static class CookieVaultTests
{
    static readonly string First = "SYNTHETIC_COOKIE_FIRST_" + new string('A', 100);
    static readonly string Second = "SYNTHETIC_COOKIE_SECOND_" + new string('B', 100);
    static readonly ImportedCookieUser User = new(123, "Synthetic_User");
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    internal static (string Name, Action Run)[] All =>
    [
        ("Saved cookie vault encrypts metadata and cookie, survives reopen and keeps display text secret-free", RoundTrip),
        ("Cookie replacement preserves account identity, refuses wrong-account update and avoids duplicate users", Replacement),
        ("Per-account game target persists and invalid targets cannot modify the vault", Targets),
        ("Corrupt cookie vault is refused without overwriting existing encrypted data", Corruption),
        ("New cookie vault never reads or changes legacy cookie or username/password stores", Independent),
        ("Unauthorized saved sessions mark only that account and stop launches until explicitly rechecked", Expiry),
        ("A challenge does not permanently invalidate an otherwise saved cookie", ChallengeKeepsSession),
        ("Explicit session check restores the same verified cookie without issuing a ticket or opening Roblox", RecheckSession),
        ("Wrong identity or a network refusal cannot restore a flagged saved session", RecheckRefusal),
        ("Saved-account identity mismatch stops before a ticket; temporary network errors do not invalidate the cookie", IdentityAndNetwork),
        ("An older failed launch cannot invalidate a newly replaced cookie or recreate a deleted account", StaleFailure),
        ("Opening, reloading and selecting saved accounts never authenticates or starts Roblox automatically", NoAutomaticLogin)
    ];
    static void WithVault(Action<string, CookieAccountVault> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-CookieVault-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try { action(root, new CookieAccountVault(Path.Combine(root, "cookie-accounts-v1.dat"))); }
        finally { Directory.Delete(root, true); }
    }
    static CookieAccount Save(CookieAccountVault vault, string cookie = "", long id = 123, string name = "Synthetic_User")
        => vault.Upsert(new(id, name), PastedCookie.Parse(cookie.Length == 0 ? First : cookie), "Test account", null);
    static string Rejected(Action action)
    {
        try { action(); }
        catch (AccountException ex) { Check(!ex.ToString().Contains(First) && !ex.ToString().Contains(Second), "no cookie in errors"); return ex.Code; }
        catch (Exception ex) when (ex is CryptographicException or System.Text.Json.JsonException) { return "CORRUPT"; }
        throw new Exception("expected refusal");
    }
    static void RoundTrip() => WithVault((root, vault) =>
    {
        var saved = Save(vault); string path = Path.Combine(root, "cookie-accounts-v1.dat");
        byte[] raw = File.ReadAllBytes(path);
        Check(!Encoding.UTF8.GetString(raw).Contains(First) && !Encoding.UTF8.GetString(raw).Contains(User.Name), "both secret and metadata encrypted at rest");
        var reopened = new CookieAccountVault(path).Get(saved.Id);
        Check(reopened.UserId == User.Id && reopened.Username == User.Name && CookieAccountVault.ReadCookie(reopened).Value == First, "reopen decrypts chosen saved session");
        Check(!reopened.ToString().Contains(First) && !reopened.ToString().Contains(reopened.CookieCipher), "display representation contains no credentials");
    });
    static void Replacement() => WithVault((root, vault) =>
    {
        var saved = Save(vault); var refreshed = vault.Upsert(new(User.Id, "Renamed_User"), PastedCookie.Parse(Second), "", 4321, saved.Id);
        Check(refreshed.Id == saved.Id && refreshed.Label == saved.Label && vault.Load().Count == 1 && CookieAccountVault.ReadCookie(refreshed).Value == Second, "update keeps stable id and replaces only its cookie");
        byte[] before = File.ReadAllBytes(Path.Combine(root, "cookie-accounts-v1.dat"));
        Check(Rejected(() => vault.Upsert(new(999, "Other_User"), PastedCookie.Parse(First), "", null, saved.Id)) == "COOKIE_ACCOUNT_MISMATCH", "wrong account cannot replace selection");
        Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "cookie-accounts-v1.dat"))), "failed update preserves exact file");
        var again = Save(vault); Check(again.Id == saved.Id && vault.Load().Count == 1, "same verified user upserts instead of duplicating");
    });
    static void Targets() => WithVault((root, vault) =>
    {
        var account = Save(vault); vault.SetPlace(account.Id, 1234); Check(vault.Get(account.Id).PlaceId == 1234, "game id persists");
        byte[] before = File.ReadAllBytes(Path.Combine(root, "cookie-accounts-v1.dat")); Rejected(() => vault.SetPlace(account.Id, -1));
        Check(before.SequenceEqual(File.ReadAllBytes(Path.Combine(root, "cookie-accounts-v1.dat"))), "invalid game cannot change file");
        vault.SetPlace(account.Id, null); Check(vault.Get(account.Id).PlaceId == null, "blank returns target to Home");
    });
    static void Corruption() => WithVault((root, vault) =>
    {
        Save(vault); string path = Path.Combine(root, "cookie-accounts-v1.dat"); byte[] bytes = File.ReadAllBytes(path); bytes[bytes.Length / 2] ^= 0x80; File.WriteAllBytes(path, bytes);
        Rejected(() => vault.Load()); Rejected(() => Save(vault, Second));
        Check(bytes.SequenceEqual(File.ReadAllBytes(path)), "corrupt evidence preserved");
    });
    static void Independent() => WithVault((root, vault) =>
    {
        foreach (string name in new[] { "accounts.dat", "native-accounts.dat", "RobloxCookies.dat", "appStorage.json" }) File.WriteAllBytes(Path.Combine(root, name), [8, 6, 4, 2]);
        var account = Save(vault); vault.MarkNeedsUpdate(account); vault.Remove(account.Id);
        foreach (string name in new[] { "accounts.dat", "native-accounts.dat", "RobloxCookies.dat", "appStorage.json" }) Check(File.ReadAllBytes(Path.Combine(root, name)).SequenceEqual(new byte[] { 8, 6, 4, 2 }), "unrelated stores unchanged");
    });
    sealed class ReplyHandler(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        internal int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) { Count++; return Task.FromResult(reply(request)); }
    }
    static HttpResponseMessage Reply(HttpStatusCode status, string body = "{}") => new(status) { Content = new StringContent(body) };
    static CookieLaunchGrant Grant(CookieAccountVault vault, Guid id, CookieImportClient api)
        => Task.Run(() => SavedCookieLogin.GetGrant(vault, id, api, CancellationToken.None)).GetAwaiter().GetResult();
    static void Expiry() => WithVault((_, vault) =>
    {
        var account = Save(vault); var other = Save(vault, Second, 456, "Other_User");
        using var handler = new ReplyHandler(_ => Reply(HttpStatusCode.Unauthorized));
        using var api = new CookieImportClient(handler);
        Check(Rejected(() => Grant(vault, account.Id, api)) == "COOKIE_EXPIRED", "specific 401 auth refusal");
        Check(vault.Get(account.Id).Status == "needs-update" && vault.Get(other.Id).Status == "ready", "only refused session marked");
        Check(Rejected(() => Grant(vault, account.Id, api)) == "COOKIE_UPDATE_REQUIRED" && handler.Count == 1, "no repeated automatic authentication");
    });
    static void ChallengeKeepsSession() => WithVault((_, vault) =>
    {
        var account = Save(vault); using var handler = new ReplyHandler(_ =>
        { var response = Reply(HttpStatusCode.Forbidden); response.Headers.Add("rblx-challenge-id", "synthetic"); return response; });
        using var api = new CookieImportClient(handler);
        Check(Rejected(() => Grant(vault, account.Id, api)) == "COOKIE_CHALLENGE" && handler.Count == 1, "challenge is surfaced without retries");
        Check(vault.Get(account.Id).Status == "ready" && CookieAccountVault.ReadCookie(vault.Get(account.Id)).Value == First, "cookie remains unchanged, not poisoned as expired");
    });
    static ImportedCookieUser Recheck(CookieAccountVault vault, Guid id, CookieImportClient api)
        => Task.Run(() => SavedCookieLogin.CheckSession(vault, id, api, CancellationToken.None)).GetAwaiter().GetResult();
    static void RecheckSession() => WithVault((_, vault) =>
    {
        var account = Save(vault); vault.SetPlace(account.Id, 1234); vault.MarkNeedsUpdate(account);
        using var handler = new ReplyHandler(request =>
        {
            Check(request.Method == HttpMethod.Get && request.RequestUri!.AbsolutePath == "/v1/users/authenticated", "recheck only asks identity, never a launch ticket");
            return Reply(HttpStatusCode.OK, "{\"id\":123,\"name\":\"Synthetic_User\"}");
        });
        using var api = new CookieImportClient(handler); var user = Recheck(vault, account.Id, api); var restored = vault.Get(account.Id);
        Check(user.Id == 123 && handler.Count == 1 && restored.Status == "ready" && restored.CookieCipher == account.CookieCipher && restored.PlaceId == 1234, "verified recheck preserves the same encrypted cookie and target");
    });
    static void RecheckRefusal() => WithVault((_, vault) =>
    {
        var account = Save(vault); vault.MarkNeedsUpdate(account);
        using (var handler = new ReplyHandler(_ => Reply(HttpStatusCode.OK, "{\"id\":999,\"name\":\"Other_User\"}")))
        using (var api = new CookieImportClient(handler)) Check(Rejected(() => Recheck(vault, account.Id, api)) == "COOKIE_ACCOUNT_MISMATCH", "wrong account cannot unlock a session");
        using (var handler = new ReplyHandler(_ => Reply(HttpStatusCode.TooManyRequests)))
        using (var api = new CookieImportClient(handler)) Check(Rejected(() => Recheck(vault, account.Id, api)) == "COOKIE_RATE_LIMIT", "temporary error preserved");
        Check(vault.Get(account.Id).Status == "needs-update" && CookieAccountVault.ReadCookie(vault.Get(account.Id)).Value == First, "refusal does not unlock, delete or replace the saved session");
    });
    static void IdentityAndNetwork() => WithVault((_, vault) =>
    {
        var account = Save(vault);
        using (var mismatch = new ReplyHandler(_ => Reply(HttpStatusCode.OK, "{\"id\":999,\"name\":\"Wrong_User\"}")))
        using (var api = new CookieImportClient(mismatch))
            Check(Rejected(() => Grant(vault, account.Id, api)) == "COOKIE_ACCOUNT_MISMATCH" && mismatch.Count == 1 && vault.Get(account.Id).Status == "needs-update", "wrong identity stops before assertion or ticket");
        account = Save(vault);
        using (var limited = new ReplyHandler(_ => Reply(HttpStatusCode.TooManyRequests)))
        using (var api = new CookieImportClient(limited))
            Check(Rejected(() => Grant(vault, account.Id, api)) == "COOKIE_RATE_LIMIT" && vault.Get(account.Id).Status == "ready", "temporary rate limit leaves session usable");
        using (var broken = new ReplyHandler(_ => throw new HttpRequestException(First)))
        using (var api = new CookieImportClient(broken))
            Check(Rejected(() => Grant(vault, account.Id, api)) == "COOKIE_NETWORK" && vault.Get(account.Id).Status == "ready", "temporary network error leaves session usable");
    });
    static void StaleFailure() => WithVault((_, vault) =>
    {
        var old = Save(vault); var current = Save(vault, Second); vault.MarkNeedsUpdate(old);
        Check(vault.Get(current.Id).Status == "ready" && CookieAccountVault.ReadCookie(vault.Get(current.Id)).Value == Second, "old failure cannot invalidate replacement");
        vault.Remove(current.Id); vault.MarkNeedsUpdate(current); Check(vault.Load().Count == 0, "old request cannot recreate removed account");
    });
    static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
    static void NoAutomaticLogin() => WithVault((_, vault) =>
    {
        var account = Save(vault); int launch = 0, prepare = 0;
        using var panel = new CookieAccountsPanel(false, vault, (_, _) => { launch++; return Task.FromResult((1, User.Name)); }, () => { prepare++; return Task.CompletedTask; });
        panel.Reload(account.Id);
        var list = Descendants(panel).OfType<ListBox>().Single(); Check(list.SelectedItem is CookieAccount, "explicitly selected saved account");
        list.SelectedIndex = -1; list.SelectedIndex = 0; panel.Reload(account.Id);
        Check(launch == 0 && prepare == 0, "construct/reload/select never opens Roblox or authenticates");
        using var preview = new CookieAccountsPanel(true, new CookieAccountVault("unused"), (_, _) => throw new Exception("preview must not launch"), () => throw new Exception("preview must not prepare"));
        preview.Reload();
    });
}
