using System.Net;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal static class AccountTests
{
    const string Dummy = "SYNTHETIC-TEST-SESSION-NOT-A-REAL-COOKIE-123456789";
    sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> responder) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => Task.FromResult(responder(request));
    }
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    static void Reject(Action action)
    {
        bool rejected = false;
        try { action(); } catch (AccountException) { rejected = true; }
        Check(rejected, "expected validation refusal");
    }
    internal static (string Name, Action Run)[] All =>
    [
        ("Reject cookie header injection and accept cookie value prefix", Cookie),
        ("DPAPI encrypted save/load/update and corrupt-file refusal", Store),
        ("Authenticated account must come from exact Roblox endpoint", Authenticate),
        ("CSRF handshake followed by authentication ticket", Ticket),
        ("No ticket means no usable launch credential", MissingTicket),
        ("403/401 errors do not expose response bodies or infer bans", Failures),
        ("Public game link allowlist and protocol parameter escaping", Protocol),
        ("Browser cookie selection rejects lookalike domains", BrowserCookie),
        ("Invalid cookie never reaches HTTP handler", NoInvalidRequest),
        ("Missing game is explicit and last valid place survives reopening", LastPlace),
        ("Ticket-only permits Off and refuses armed guard; Mutex mode still requires Holding", LaunchModes)
    ];
    static void Cookie()
    {
        Check(SessionCookie.Validate(".ROBLOSECURITY=" + Dummy) == Dummy, "prefix");
        Reject(() => SessionCookie.Validate(Dummy + "; other=secret"));
        Reject(() => SessionCookie.Validate(Dummy + "\r\nX-Injected: x"));
        Reject(() => SessionCookie.Validate("short"));
    }
    static void LaunchModes()
    {
        LaunchPolicy.Validate(LaunchMode.TicketOnly, RunState.Off);
        LaunchPolicy.Validate(LaunchMode.TicketWithMutex, RunState.Holding);
        foreach (RunState state in Enum.GetValues<RunState>())
        {
            if (state != RunState.Off) Reject(() => LaunchPolicy.Validate(LaunchMode.TicketOnly, state));
            if (state != RunState.Holding) Reject(() => LaunchPolicy.Validate(LaunchMode.TicketWithMutex, state));
        }
        // Recheck after an asynchronous ticket request must refuse a changed mode state.
        LaunchPolicy.Validate(LaunchMode.TicketOnly, RunState.Off);
        Reject(() => LaunchPolicy.Validate(LaunchMode.TicketOnly, RunState.Waiting));
    }
    static void Store()
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-Account-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string path = Path.Combine(root, "accounts.dat"); var store = new AccountStore(path);
            var account = new SavedAccount { UserId = 123, Username = "SyntheticAccount", Cookie = Dummy };
            Check(store.Load().Count == 0, "new store"); store.Save([account]);
            byte[] encrypted = File.ReadAllBytes(path);
            Check(!Encoding.UTF8.GetString(encrypted).Contains(Dummy), "cookie must not be plaintext");
            var loaded = store.Load(); Check(loaded.Count == 1 && loaded[0].Cookie == Dummy && loaded[0].UserId == 123, "round trip");
            account.Username = "Updated"; store.Save([account]); Check(store.Load()[0].Username == "Updated", "atomic replacement");
            Reject(() => store.Save([account, account]));
            encrypted[encrypted.Length / 2] ^= 0x42; File.WriteAllBytes(path, encrypted);
            bool refused = false;
            try { store.Load(); } catch (CryptographicException) { refused = true; }
            Check(refused && File.ReadAllBytes(path).SequenceEqual(encrypted), "corrupt file must not be overwritten on load");
        }
        finally { Directory.Delete(root, true); }
    }
    static void Authenticate()
    {
        using var api = new RobloxApi(new Handler(request =>
        {
            Check(request.RequestUri == RobloxApi.UserEndpoint && request.Method == HttpMethod.Get, "exact user endpoint");
            Check(request.Headers.GetValues("Cookie").Single() == ".ROBLOSECURITY=" + Dummy, "explicit session");
            return new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"id\":123,\"name\":\"SyntheticAccount\"}") };
        }));
        var account = api.Authenticate(Dummy, CancellationToken.None).GetAwaiter().GetResult();
        Check(account.UserId == 123 && account.Username == "SyntheticAccount" && !account.ToString().Contains(Dummy), "identity and safe display");
    }
    static void Ticket()
    {
        int calls = 0;
        using var api = new RobloxApi(new Handler(request =>
        {
            Check(request.RequestUri == RobloxApi.TicketEndpoint && request.Method == HttpMethod.Post, "exact ticket endpoint");
            Check(request.Headers.Referrer?.Host == "www.roblox.com", "official referer");
            calls++;
            if (calls == 1)
            {
                var response = new HttpResponseMessage(HttpStatusCode.Forbidden);
                response.Headers.Add("x-csrf-token", "synthetic-csrf"); return response;
            }
            Check(request.Headers.GetValues("X-CSRF-TOKEN").Single() == "synthetic-csrf", "CSRF retry");
            var success = new HttpResponseMessage(HttpStatusCode.OK);
            success.Headers.Add("rbx-authentication-ticket", "synthetic-ticket-value"); return success;
        }));
        var ticket = api.Ticket(Dummy, 1234, CancellationToken.None).GetAwaiter().GetResult();
        Check(calls == 2 && ticket.Value == "synthetic-ticket-value" && !ticket.ToString().Contains(ticket.Value), "ticket flow/redaction");
    }
    static void MissingTicket()
    {
        using var api = new RobloxApi(new Handler(_ => new HttpResponseMessage(HttpStatusCode.OK)));
        Reject(() => api.Ticket(Dummy, 1234, CancellationToken.None).GetAwaiter().GetResult());
    }
    static void Failures()
    {
        foreach (var status in new[] { HttpStatusCode.Unauthorized, HttpStatusCode.Forbidden, HttpStatusCode.TooManyRequests, HttpStatusCode.Redirect })
        {
            int calls = 0;
            using var api = new RobloxApi(new Handler(_ => { calls++; return new HttpResponseMessage(status) { Content = new StringContent(Dummy) }; }));
            try { api.Ticket(Dummy, 1234, CancellationToken.None).GetAwaiter().GetResult(); throw new Exception("expected error"); }
            catch (AccountException ex) { Check(!ex.Message.Contains(Dummy) && calls == 1, "no secrets or retry without CSRF"); }
        }
    }
    static void Protocol()
    {
        Check(GameLauncher.ParsePlace("https://www.roblox.com/games/1234/Game") == 1234, "valid game");
        Check(GameLauncher.ParsePlace("1234") == 1234, "valid ID");
        foreach (string value in new[] { "https://roblox.com.evil.test/games/1234", "https://evil.test/games/1234", "http://www.roblox.com/games/1234", "roblox-player:any", "-1", "https://www.roblox.com/share?code=abc" })
            Reject(() => GameLauncher.ParsePlace(value));
        string uri = GameLauncher.BuildProtocol(new LoginTicket("dummy+ticket:value"), 1234, 5678, 123456);
        Check(uri.StartsWith("roblox-player:1+launchmode:play+gameinfo:dummy%2Bticket%3Avalue+"), "ticket must not inject protocol separators");
        string encoded = uri.Split("+placelauncherurl:")[1].Split('+')[0];
        var launcher = new Uri(Uri.UnescapeDataString(encoded));
        Check(launcher.Scheme == "https" && launcher.Host == "assetgame.roblox.com" && launcher.Query.Contains("placeId=1234"), "fixed official launcher");
    }
    static void LastPlace()
    {
        try { GameLauncher.ParsePlace("  "); throw new Exception("expected missing place"); }
        catch (AccountException ex) { Check(ex.Code == "PLACE_REQUIRED", "missing field must have a specific reason"); }
        string folder = Path.Combine(Path.GetTempPath(), "MultiLab-Place-Test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "last-place.txt");
        try
        {
            Check(new LastPlaceStore(path).Load() == "", "fresh start should not choose a game silently");
            new LastPlaceStore(path).Save(GameLauncher.ParsePlace("https://www.roblox.com/games/1234/Test?ignored=value"));
            Check(File.ReadAllText(path) == "1234" && new LastPlaceStore(path).Load() == "1234", "reopen remembers only public numeric ID");
            File.WriteAllText(path, "roblox-player:unexpected");
            Check(new LastPlaceStore(path).Load() == "", "unexpected data is not loaded into game field");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
    static void BrowserCookie()
    {
        using var wrong = JsonDocument.Parse(JsonSerializer.Serialize(new { result = new { cookies = new[] { new { name = ".ROBLOSECURITY", domain = "roblox.com.evil.test", value = Dummy } } } }));
        Check(BrowserLogin.ReadCookie(wrong.RootElement) == null, "must reject suffix lookalike");
        using var good = JsonDocument.Parse(JsonSerializer.Serialize(new { result = new { cookies = new[] { new { name = ".ROBLOSECURITY", domain = ".roblox.com", value = Dummy } } } }));
        Check(BrowserLogin.ReadCookie(good.RootElement) == Dummy, "exact cookie domain");
    }
    static void NoInvalidRequest()
    {
        int calls = 0;
        using var api = new RobloxApi(new Handler(_ => { calls++; return new HttpResponseMessage(HttpStatusCode.OK); }));
        Reject(() => api.Authenticate("bad", CancellationToken.None).GetAwaiter().GetResult());
        Check(calls == 0, "invalid credential must stay local");
    }
}
