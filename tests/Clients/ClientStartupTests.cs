using System.Net;
using System.Net.Http;

namespace RobloxMultiLab;

internal static class ClientStartupTests
{
    internal static (string Name, Action Run)[] All =>
    [
        ("Launch preflight pairs production URI with its exact installed version, not the registered beta", ProductionBuild),
        ("Version check is public, bounded and refuses redirects, malformed data and a running installer", PublicVersion),
        ("Startup waits for a sustained window and minimum observation before continuing the queue", WindowWait),
        ("Startup stops on an updater, old client loss, PID reuse or a child-process handoff without relaunching", StartupFailures),
        ("Startup timeout and cancellation preserve existing processes", TimeoutAndCancel),
        ("Batch detects a prior client disappearing between launches and stops before the next account", FleetLoss),
        ("Shared login locks survive zero-client startup snapshots and a brief process handoff", StartupLockLifetime)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new Exception(why); }
    static string Refused(Action action)
    {
        try { action(); } catch (AccountException ex) { return ex.Code; }
        throw new Exception("Expected refusal");
    }
    static T Run<T>(Func<Task<T>> action) => Task.Run(action).GetAwaiter().GetResult();
    static void Run(Func<Task> action) => Task.Run(action).GetAwaiter().GetResult();
    const string Live = "version-1111111111111111", Beta = "version-2222222222222222";
    static void ProductionBuild()
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-Synthetic-Versions");
        string expected = Path.Combine(root, Live, "RobloxPlayerBeta.exe");
        var chosen = RobloxLaunchPreflight.Select(Live, [root], p => p == expected || p.Contains(Beta));
        Check(chosen.Path == expected && chosen.Version == Live, "exact production build chosen");
        Check(Refused(() => RobloxLaunchPreflight.Select(Live, [root], p => p.Contains(Beta))) == "COOKIE_UPDATE_REQUIRED_INSTALL", "beta-only install never launched with a production URI");
        foreach (string value in new[] { "../outside", "version-../../outside", "version-111111111111111g", "version-11111111111111111", "" })
            Check(Refused(() => RobloxLaunchPreflight.Select(value, [root], _ => true)) == "COOKIE_VERSION_UNKNOWN", "untrusted path/version rejected");
        string uri = CookieTicketLaunch.BuildUri("synthetic-ticket", null, "123456789012", 1);
        Check(uri.Contains("+channel:+"), "production version selection must pair with explicit production URI");
    }
    sealed class Http(Func<HttpRequestMessage, HttpResponseMessage> reply) : HttpMessageHandler
    {
        internal int Calls;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        { Calls++; return Task.FromResult(reply(request)); }
    }
    static void PublicVersion()
    {
        using var handler = new Http(request =>
        {
            Check(request.Method == HttpMethod.Get && request.RequestUri!.AbsoluteUri == "https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer", "fixed public version endpoint");
            Check(!request.Headers.Contains("Cookie") && !request.Headers.Contains("Authorization") && request.Headers.CacheControl?.NoCache == true, "no credentials, request fresh deployment metadata");
            return new(HttpStatusCode.OK) { Content = new StringContent("{\"clientVersionUpload\":\"" + Live + "\"}") };
        });
        var result = Run(() => RobloxLaunchPreflight.Resolve(CancellationToken.None, handler, ["synthetic"], _ => true, () => false));
        Check(result.Version == Live && handler.Calls == 1, "one bounded read, no installers executed");
        foreach (var response in new[]
        {
            new HttpResponseMessage(HttpStatusCode.Redirect) { Content = new StringContent("redirect") },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("invalid JSON") },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent("{\"clientVersionUpload\":false}") },
            new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(new string('x', 16385)) }
        })
        {
            using var bad = new Http(_ => response);
            Check(Refused(() => Run(() => RobloxLaunchPreflight.Resolve(CancellationToken.None, bad, ["synthetic"], _ => true, () => false))) == "COOKIE_VERSION_UNKNOWN", "bad deployment response refused");
            Check(bad.Calls == 1, "no automatic retry or redirect");
        }
        using var blocked = new Http(_ => throw new Exception("must not access network"));
        Check(Refused(() => Run(() => RobloxLaunchPreflight.Resolve(CancellationToken.None, blocked, installer: () => true))) == "COOKIE_INSTALLER_RUNNING" && blocked.Calls == 0, "updater blocks before network or ticket");
    }
    static readonly StartupProcess Old = new(1, 100, true), Target = new(2, 200, true);
    static void WindowWait()
    {
        long now = 0; int reads = 0;
        Run(() => ClientStartup.Wait(Target, [Old], () =>
        {
            reads++; return new(false, [Old, Target with { HasWindow = now >= 15000 }]);
        }, CancellationToken.None, _ => { now += 1000; return Task.CompletedTask; }, () => now));
        Check(now == 25000 && reads == 26, "minimum duration plus sustained window, no early success on process creation");
    }
    static void StartupFailures()
    {
        foreach (var (snapshot, code) in new (StartupSnapshot, string)[]
        {
            (new(true, [Old, Target]), "COOKIE_INSTALLER_RUNNING"),
            (new(false, [Target]), "COOKIE_EXISTING_CLIENT_EXITED"),
            (new(false, [Old with { Started = 101 }, Target]), "COOKIE_EXISTING_CLIENT_EXITED"),
            (new(false, [Old, Target with { Started = 201 }]), "COOKIE_CLIENT_EXITED"),
            (new(false, [Old, new(3, 300, true)]), "COOKIE_CLIENT_EXITED")
        })
            Check(Refused(() => Run(() => ClientStartup.Wait(Target, [Old], () => snapshot, CancellationToken.None))) == code, "unsafe startup stops without adopting unrelated clients");
        long now = 0;
        Check(Refused(() => Run(() => ClientStartup.Wait(Target, [Old], () => now >= 8000 ? new(true, [Old, Target]) : new(false, [Old, Target]), CancellationToken.None,
            _ => { now += 1000; return Task.CompletedTask; }, () => now))) == "COOKIE_INSTALLER_RUNNING" && now == 8000, "late installer is observed before startup completes");
    }
    static void TimeoutAndCancel()
    {
        long now = 0;
        Check(Refused(() => Run(() => ClientStartup.Wait(Target, [Old], () => new(false, [Old, Target with { HasWindow = false }]), CancellationToken.None,
            _ => { now += 1000; return Task.CompletedTask; }, () => now))) == "COOKIE_START_TIMEOUT" && now == 75000, "bounded startup wait");
        using var cancel = new CancellationTokenSource(); int reads = 0;
        try
        {
            Run(() => ClientStartup.Wait(Target, [Old], () => { reads++; return new(false, [Old, Target]); }, cancel.Token,
                _ => { cancel.Cancel(); return Task.CompletedTask; }));
            throw new Exception("Expected cancellation");
        }
        catch (OperationCanceledException) { }
        Check(reads == 1, "cancel stops observation without another launch or close");
    }
    static void FleetLoss()
    {
        var accounts = Enumerable.Range(1, 3).Select(i => new CookieAccount(Guid.NewGuid(), i, "Synthetic" + i, "Synthetic", "opaque-cipher", null, "ready")).ToArray();
        int starts = 0; bool lost = false;
        var result = Run(() => CookieBatchLogin.Run(accounts, (_, _) => Task.FromResult((++starts, "Synthetic")), _ => { }, CancellationToken.None,
            _ => { lost = true; return Task.CompletedTask; }, pids =>
            {
                if (lost && pids.Count != 0) throw new AccountException("Synthetic disappearance", "COOKIE_EXISTING_CLIENT_EXITED");
            }));
        Check(starts == 1 && result.Opened == 1 && result.Failed == 1 && result.Completed == 2, "first client lost in inter-account pause stops the next launch");
    }
    static void StartupLockLifetime()
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-Startup-Locks-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root); long now = 0;
        try
        {
            using var session = new GuestClientSession(() => now);
            using (session.KeepDuringLaunch())
            {
                session.Open(() => RunState.Holding, () => SharedLoginProtection.Acquire(root), _ => 123);
                session.ReleaseWhenEmpty(0); now += 30000; session.ReleaseWhenEmpty(0);
                Check(session.Active, "zero during pending startup must not release shared locks");
            }
            session.ReleaseWhenEmpty(1); session.ReleaseWhenEmpty(0); now += 9000; session.ReleaseWhenEmpty(0);
            Check(session.Active, "short handoff gap retains protection");
            session.ReleaseWhenEmpty(1); now += 10000; session.ReleaseWhenEmpty(0);
            Check(session.Active, "a reappearing client resets the empty grace");
            now += 10000; session.ReleaseWhenEmpty(0);
            Check(!session.Active && !Directory.EnumerateFiles(root).Any(), "genuinely empty session eventually releases only its placeholders");
        }
        finally { Directory.Delete(root, true); }
    }
}
