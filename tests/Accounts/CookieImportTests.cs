using System.Net;
using System.Net.Http;

namespace RobloxMultiLab;

// All HTTP replies and credentials in these tests are synthetic.
internal static class CookieImportTests
{
    static readonly string FakeValue = new('X', 80);
    const string FakeTicket = "SYNTHETIC_TICKET_123456";
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static (string Name, Action Run)[] All =>
    [
        ("Cookie import accepts explicit value/pair and rejects multi-cookie headers and control characters", Parsing),
        ("Explicit import sends secrets only to fixed Roblox HTTPS endpoints and retries CSRF once", Success),
        ("Client assertion supports GET-to-POST fallback and missing assertion endpoint", AssertionFallback),
        ("Expired, challenged, rate-limited or redirected cookies stop without a launch", Refusals),
        ("Challenge response on ticket POST cannot trigger a CSRF retry", TicketChallenge),
        ("Repeated CSRF refusal stops after one retry", CsrfBound),
        ("Invalid identity, assertion, missing ticket and network errors produce secret-free messages", InvalidResponses),
        ("Import cancellation before requests or during HTTP prevents further work", Cancellation),
        ("Existing game without owned guard and late appearing clients block ticket launch", LaunchGuard),
        ("Ticket launch rechecks guard and cancellation after graphics preparation", LaunchChanges),
        ("Ticket launch uses one escaped native argument, no raw cookie or shell", LaunchArgument)
    ];
    sealed class FakeHttp(Func<HttpRequestMessage, int, CancellationToken, Task<HttpResponseMessage>> respond) : HttpMessageHandler
    {
        internal int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
            => respond(request, ++Count, token);
    }
    static FakeHttp Http(Func<HttpRequestMessage, int, HttpResponseMessage> respond)
        => new((request, n, _) => Task.FromResult(respond(request, n)));
    static HttpResponseMessage Reply(HttpStatusCode code = HttpStatusCode.OK, string body = "{}", string? header = null, string? value = null)
    {
        var reply = new HttpResponseMessage(code) { Content = new StringContent(body) };
        if (header != null) reply.Headers.Add(header, value); return reply;
    }
    static HttpResponseMessage Identity(string body = "{\"id\":123,\"name\":\"Synthetic_User\"}") => Reply(body: body);
    static CookieLaunchGrant Grant(CookieImportClient client, CancellationToken token = default)
        => Task.Run(() => client.GetGrant(PastedCookie.Parse(FakeValue), token)).GetAwaiter().GetResult();
    static string Refused(Action action)
    {
        try { action(); } catch (AccountException ex)
        {
            Check(!ex.ToString().Contains(FakeValue) && !ex.ToString().Contains(FakeTicket), "exception must not expose synthetic secret"); return ex.Code;
        }
        throw new Exception("expected refusal");
    }
    static void Parsing()
    {
        Check(PastedCookie.Parse("  .ROBLOSECURITY=" + FakeValue + "  ").Value == FakeValue, "explicit cookie name accepted");
        Check(PastedCookie.Parse(FakeValue).Value == FakeValue, "bare value accepted");
        Check(!PastedCookie.Parse(FakeValue).ToString().Contains(FakeValue), "redacted representation");
        foreach (string input in new[] { "", "short", FakeValue + "; other=secret", FakeValue + "\r\nInjected:yes", "Cookie: .ROBLOSECURITY=" + FakeValue, "\"" + FakeValue + "\"", new string('X', 32769) })
            Check(Refused(() => PastedCookie.Parse(input)) == "COOKIE_FORMAT", "unsafe paste must be refused");
    }
    static void Success()
    {
        using var handler = Http((request, n) =>
        {
            string endpoint = request.RequestUri!.AbsoluteUri;
            string expected = n switch { 1 => "https://users.roblox.com/v1/users/authenticated", 2 => "https://auth.roblox.com/v1/client-assertion/", _ => "https://auth.roblox.com/v1/authentication-ticket/" };
            Check(endpoint == expected && request.RequestUri.Scheme == "https", "fixed official HTTPS hosts only");
            Check(request.Headers.GetValues("Cookie").Single() == ".ROBLOSECURITY=" + FakeValue, "explicit cookie attached only as header");
            Check(!endpoint.Contains(FakeValue), "no query string secret");
            if (n == 1) return Identity();
            if (n == 2) return Reply(body: "{\"clientAssertion\":\"synthetic-assertion\"}");
            Check(request.Method == HttpMethod.Post && request.Headers.GetValues("RBXAuthenticationNegotiation").Single() == "1", "ticket negotiation");
            string body = request.Content!.ReadAsStringAsync().GetAwaiter().GetResult();
            Check(body.Contains("synthetic-assertion") && !body.Contains(FakeValue), "assertion body without cookie");
            if (n == 3) return Reply(HttpStatusCode.Forbidden, header: "x-csrf-token", value: "synthetic-csrf");
            Check(n == 4 && request.Headers.GetValues("x-csrf-token").Single() == "synthetic-csrf", "one CSRF retry");
            return Reply(header: "rbx-authentication-ticket", value: FakeTicket);
        });
        using var api = new CookieImportClient(handler); var grant = Grant(api);
        Check(grant.User.Id == 123 && grant.User.Name == "Synthetic_User" && grant.Ticket == FakeTicket && handler.Count == 4, "verified identity and returned grant");
        Check(!grant.ToString().Contains(FakeTicket), "grant representation redacted");
    }
    static void AssertionFallback()
    {
        foreach (bool missing in new[] { false, true })
        {
            using var handler = Http((request, n) =>
            {
                if (n == 1) return Identity();
                if (n == 2) return Reply(missing ? HttpStatusCode.NotFound : HttpStatusCode.MethodNotAllowed);
                if (!missing && n == 3)
                { Check(request.Method == HttpMethod.Post && request.RequestUri!.AbsolutePath.Contains("client-assertion"), "405 fallback uses POST"); return Reply(body: "{\"clientAssertion\":\"synthetic\"}"); }
                Check(request.RequestUri!.AbsolutePath.Contains("authentication-ticket"), "only ticket requested after assertion");
                if (missing) Check(request.Content!.ReadAsStringAsync().Result == "{}", "404 uses empty JSON fallback");
                return Reply(header: "rbx-authentication-ticket", value: FakeTicket);
            });
            using var api = new CookieImportClient(handler); Check(Grant(api).Ticket == FakeTicket && handler.Count == (missing ? 3 : 4), "bounded fallback");
        }
    }
    static void Refusals()
    {
        foreach (var item in new[] { (HttpStatusCode.Unauthorized, "COOKIE_EXPIRED"), (HttpStatusCode.TooManyRequests, "COOKIE_RATE_LIMIT"), (HttpStatusCode.Redirect, "COOKIE_REDIRECT"), (HttpStatusCode.Forbidden, "COOKIE_CHALLENGE") })
        {
            using var handler = Http((_, _) => item.Item1 == HttpStatusCode.Forbidden ? Reply(item.Item1, FakeValue, "rblx-challenge-id", "synthetic-challenge") : Reply(item.Item1, FakeValue));
            using var api = new CookieImportClient(handler);
            Check(Refused(() => Grant(api)) == item.Item2 && handler.Count == 1, "must stop on identity refusal, no further requests");
        }
    }
    static void TicketChallenge()
    {
        using var handler = Http((_, n) =>
        {
            if (n == 1) return Identity(); if (n == 2) return Reply();
            var response = Reply(HttpStatusCode.Forbidden, FakeValue, "x-csrf-token", "synthetic-csrf"); response.Headers.Add("rblx-challenge-type", "captcha"); return response;
        });
        using var api = new CookieImportClient(handler);
        Check(Refused(() => Grant(api)) == "COOKIE_CHALLENGE" && handler.Count == 3, "challenge must not be retried");
    }
    static void CsrfBound()
    {
        using var handler = Http((_, n) => n == 1 ? Identity() : n == 2 ? Reply() : Reply(HttpStatusCode.Forbidden, FakeValue, "x-csrf-token", "synthetic-csrf"));
        using var api = new CookieImportClient(handler);
        Check(Refused(() => Grant(api)) == "COOKIE_TICKET_REFUSED" && handler.Count == 4, "no unbounded retry");
    }
    static void InvalidResponses()
    {
        foreach (string body in new[] { "not json " + FakeValue, "[]", "{\"id\":123}", "{\"id\":-1,\"name\":\"Synthetic_User\"}" })
        {
            using var handler = Http((_, _) => Identity(body)); using var api = new CookieImportClient(handler);
            Check(Refused(() => Grant(api)) == "COOKIE_IDENTITY_INVALID" && handler.Count == 1, "invalid identity stops early");
        }
        using (var handler = Http((_, n) => n == 1 ? Identity() : Reply(body: "[\"" + FakeValue + "\"]")))
        using (var api = new CookieImportClient(handler)) Check(Refused(() => Grant(api)) == "COOKIE_ASSERTION_INVALID", "invalid assertion rejected");
        using (var handler = Http((_, n) => n == 1 ? Identity() : Reply()))
        using (var api = new CookieImportClient(handler)) Check(Refused(() => Grant(api)) == "COOKIE_TICKET_INVALID", "missing ticket rejected");
        using (var handler = new FakeHttp((_, _, _) => throw new HttpRequestException(FakeValue)))
        using (var api = new CookieImportClient(handler)) Check(Refused(() => Grant(api)) == "COOKIE_NETWORK", "network exception text never propagated");
    }
    static void Cancellation()
    {
        using var cancellation = new CancellationTokenSource(); cancellation.Cancel();
        using var handler = Http((_, _) => throw new Exception("must not send")); using var api = new CookieImportClient(handler);
        try { Grant(api, cancellation.Token); throw new Exception("expected cancellation"); } catch (OperationCanceledException) { }
        Check(handler.Count == 0, "pre-cancelled token sends nothing");
        using var during = new CancellationTokenSource();
        using var activeHandler = new FakeHttp(async (_, _, token) => { during.Cancel(); await Task.Delay(100, token); return Identity(); });
        using var activeApi = new CookieImportClient(activeHandler);
        try { Grant(activeApi, during.Token); throw new Exception("expected cancellation"); } catch (OperationCanceledException) { }
        Check(activeHandler.Count == 1, "cancelled HTTP cannot progress to assertion or ticket");
    }
    static CookieLaunchGrant SyntheticGrant() => new(new(123, "Synthetic_User"), FakeTicket);
    static void LaunchGuard()
    {
        int resolved = 0, started = 0;
        Check(Refused(() => CookieTicketLaunch.OpenChecked(SyntheticGrant(), null, () => RunState.Off, () => 1, () => { resolved++; return "unused"; }, _ => ++started)) == "COOKIE_GUARD_REQUIRED", "existing game protected");
        Check(resolved == 0 && started == 0, "no resolution or launch while unguarded client exists");
        foreach (RunState state in new[] { RunState.Waiting, RunState.Error })
            Check(Refused(() => CookieTicketLaunch.RequireReady(0, state)) == "COOKIE_GUARD_REQUIRED", "unready guard refused even with no game");
        int scans = 0;
        Check(Refused(() => CookieTicketLaunch.OpenChecked(SyntheticGrant(), null, () => RunState.Off, () => scans++ == 0 ? 0 : 1, () => @"C:\Synthetic\RobloxPlayerBeta.exe", _ => ++started)) == "COOKIE_GUARD_REQUIRED" && started == 0, "late client blocks launch");
    }
    static void LaunchChanges()
    {
        int started = 0; RunState state = RunState.Holding;
        Check(Refused(() => CookieTicketLaunch.OpenChecked(SyntheticGrant(), null, () => state, () => 2, () => @"C:\Synthetic\RobloxPlayerBeta.exe", _ => ++started, () => state = RunState.Off)) == "COOKIE_GUARD_CHANGED" && started == 0, "lost guard stops after preparation");
        using var cancel = new CancellationTokenSource();
        try { CookieTicketLaunch.OpenChecked(SyntheticGrant(), null, () => RunState.Holding, () => 2, () => @"C:\Synthetic\RobloxPlayerBeta.exe", _ => ++started, () => cancel.Cancel(), cancel.Token); throw new Exception("expected cancellation"); }
        catch (OperationCanceledException) { }
        Check(started == 0, "no startup after cancellation");
    }
    static void LaunchArgument()
    {
        int pid = CookieTicketLaunch.OpenChecked(SyntheticGrant(), 1234, () => RunState.Holding, () => 2, () => @"C:\Synthetic\RobloxPlayerBeta.exe", info =>
        {
            Check(!info.UseShellExecute && info.ArgumentList.Count == 1 && info.FileName == @"C:\Synthetic\RobloxPlayerBeta.exe", "only resolved exe, one native URI, no shell");
            string arg = info.ArgumentList[0];
            Check(arg.StartsWith("roblox-player:1+launchmode:play+gameinfo:" + FakeTicket) && !arg.Contains(FakeValue), "contains only temporary ticket");
            Check(Uri.UnescapeDataString(arg).Contains("placeId=1234"), "public game ID is correctly encoded"); return 12345;
        });
        Check(pid == 12345, "returns process id without claiming account logged in");
        string home = CookieTicketLaunch.BuildUri("synthetic+ticket:with/characters", null, "123456789012", 1);
        Check(home.Contains("launchmode:app") && home.Contains("synthetic%2Bticket%3Awith%2Fcharacters") && !home.Contains("placelauncherurl"), "home protocol and escaped ticket");
        Check(Refused(() => CookieTicketLaunch.BuildUri(FakeTicket, -1, "123456789012", 1)) == "COOKIE_LAUNCH_INVALID", "invalid place refused");
    }
}
