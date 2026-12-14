using System.Net;
using System.Net.Http;

namespace RobloxMultiLab;

internal static class AccountWorkflowTests
{
    internal static (string Name, Action Run)[] All =>
    [
        ("Automatic multi-client uses only Event-name reservation, waits for existing games and does not retry an error", AutomaticSession),
        ("Account page exposes cookie-only add and batch login while preview cannot acquire a session", AccountPage),
        ("Batch login uses an immutable sequential snapshot and continues past an expired account", BatchOrder),
        ("Batch login stops on global guard/rate-limit failure and cancellation without closing started clients", BatchStop),
        ("Batch login skips sessions needing an update or already running", BatchSkip),
        ("Public avatar URLs require HTTPS Roblox CDN, a matching user and completed thumbnail", AvatarBoundary),
        ("Avatar fetch sends no authentication, caches bounded PNG and does not follow redirects", AvatarHttp),
        ("Graphite appearance preset keeps custom icons while clearing wallpaper and retains light/dark support", Graphite)
    ];
    static void Check(bool value, string why) { if (!value) throw new Exception(why); }
    sealed class Lease : IDisposable { public void Dispose() { } }
    static void AutomaticSession()
    {
        int calls = 0; GuardMode? observed = null;
        using var session = new SessionController(mode => { observed = mode; calls++; return new Lease(); });
        session.ArmDefault(2); Check(session.State == RunState.Waiting && calls == 0, "existing games remain untouched");
        session.Tick(1); session.Tick(0); session.Tick(0);
        Check(observed == GuardMode.EventNameMutex && calls == 1 && session.State == RunState.Holding, "only default Event-name path acquired once");
        Check(!session.TryStop(1) && session.State == RunState.Holding, "guard is retained while games exist");
        int failedCalls = 0;
        using var failed = new SessionController(_ => { failedCalls++; throw new InvalidOperationException("synthetic collision"); });
        failed.ArmDefault(0); failed.Tick(0); failed.Tick(0);
        Check(failed.State == RunState.Error && failedCalls == 1, "no repeated automatic collision attempts");
    }
    static IEnumerable<Control> Descendants(Control root) => root.Controls.Cast<Control>().SelectMany(c => new[] { c }.Concat(Descendants(c)));
    static void AccountPage()
    {
        int acquisitions = 0; using var session = new SessionController(_ => { acquisitions++; return new Lease(); });
        using var form = new MainForm(preview: true, session: session, initialPage: "accounts", autoSession: true);
        form.Show(); Application.DoEvents();
        var controls = Descendants(form).ToArray();
        Check(controls.OfType<CookieAccountsPanel>().Count() == 1 && !controls.OfType<NativeAccountsPanel>().Any(), "account page is cookie-only");
        var actions = controls.OfType<Button>().ToArray();
        Check(actions.Any(b => b.Text == "+ Thêm tài khoản") && actions.Any(b => b.Text == "Đăng nhập tất cả"), "add and batch actions exist");
        Check(!actions.Any(b => b.Text is "Chép username" or "Chép mật khẩu" or "Thử bật khi đang chơi"), "retired actions removed");
        Check(!controls.OfType<ComboBox>().Any(c => c.Items.Cast<object>().Any(i => i.ToString() is "Mutex · chế độ cũ" or "Mutex + Event · đối chứng")), "legacy choices removed");
        Check(acquisitions == 0 && session.State == RunState.Off && !actions.Single(b => b.Text == "Đăng nhập tất cả").Enabled, "preview stays unarmed");
        form.Close(); Application.DoEvents();
    }
    static CookieAccount Account(int i, string status = "ready") => new(Guid.NewGuid(), i, "Synthetic_" + i, "Synthetic " + i, "synthetic-opaque-cipher", null, status);
    static BatchLoginProgress Run(CookieAccount[] accounts, Func<Guid, CancellationToken, Task<(int Pid, string User)>> launch, CancellationToken token = default, Action<BatchLoginProgress>? progress = null)
        => Task.Run(() => CookieBatchLogin.Run(accounts, launch, progress ?? (_ => { }), token, _ => Task.CompletedTask)).GetAwaiter().GetResult();
    static void BatchOrder()
    {
        var accounts = new[] { Account(1), Account(2), Account(3) }; var expected = accounts.Select(a => a.Id).ToArray(); var order = new List<Guid>();
        var result = Run(accounts, (id, _) =>
        {
            order.Add(id); if (order.Count == 1) accounts[1] = Account(99);
            if (id == expected[1]) throw new AccountException("Synthetic expired account", "COOKIE_EXPIRED");
            return Task.FromResult((order.Count, "Synthetic"));
        });
        Check(order.SequenceEqual(expected) && result.Opened == 2 && result.Failed == 1 && result.Completed == 3, "immutable ordered snapshot and account-specific failure");
    }
    static void BatchStop()
    {
        foreach (string code in new[] { "COOKIE_GUARD_REQUIRED", "COOKIE_RATE_LIMIT", "COOKIE_NETWORK" })
        {
            int calls = 0; var result = Run([Account(1), Account(2)], (_, _) => { calls++; throw new AccountException("Synthetic infrastructure refusal", code); });
            Check(calls == 1 && result.Failed == 1 && result.Completed == 1, "global failure stops queue");
        }
        using var cancellation = new CancellationTokenSource(); int started = 0;
        try { Run([Account(1), Account(2)], (_, _) => { started++; cancellation.Cancel(); return Task.FromResult((123, "Synthetic")); }, cancellation.Token); throw new Exception("expected cancellation"); }
        catch (OperationCanceledException) { }
        Check(started == 1, "cancellation leaves first simulated startup intact and starts nothing else");
    }
    static void BatchSkip()
    {
        int calls = 0; var result = Run([Account(1, "needs-update"), Account(2), Account(3)], (_, _) =>
        {
            calls++; if (calls == 1) throw new AccountException("Synthetic already running", "COOKIE_ALREADY_RUNNING"); return Task.FromResult((123, "Synthetic"));
        });
        Check(calls == 2 && result.Skipped == 2 && result.Opened == 1 && result.Failed == 0, "skip invalid/running account, continue others");
    }
    static void AvatarBoundary()
    {
        foreach (string url in new[] { "http://tr.rbxcdn.com/avatar.png", "https://rbxcdn.com.evil.test/a.png", "https://127.0.0.1/a.png", "https://user:password@tr.rbxcdn.com/a.png", "https://tr.rbxcdn.com:444/a.png" })
            Check(!AccountAvatars.AllowedImage(new(url)), "untrusted avatar URI rejected");
        Check(AccountAvatars.ImageUrl("{\"data\":[{\"targetId\":2,\"state\":\"Completed\",\"imageUrl\":\"https://tr.rbxcdn.com/a.png\"}]}", 1) == null, "wrong user rejected");
        Check(AccountAvatars.ImageUrl("{\"data\":[{\"targetId\":1,\"state\":\"Pending\",\"imageUrl\":\"https://tr.rbxcdn.com/a.png\"}]}", 1) == null, "pending image not followed");
    }
    sealed class FakeHttp(Func<HttpRequestMessage, int, HttpResponseMessage> response) : HttpMessageHandler
    {
        internal int Count;
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => Task.FromResult(response(request, ++Count));
    }
    static void AvatarHttp()
    {
        using var stream = new MemoryStream(); using (var image = new Bitmap(20, 20)) image.Save(stream, System.Drawing.Imaging.ImageFormat.Png); byte[] png = stream.ToArray();
        using var handler = new FakeHttp((request, n) =>
        {
            Check(!request.Headers.Contains("Cookie") && !request.Headers.Contains("Authorization") && request.Method == HttpMethod.Get, "public fetch never authenticates");
            if (n == 1)
            {
                Check(request.RequestUri!.Host == "thumbnails.roblox.com", "fixed metadata host");
                return new(HttpStatusCode.OK) { Content = new StringContent("{\"data\":[{\"targetId\":1,\"state\":\"Completed\",\"imageUrl\":\"https://tr.rbxcdn.com/synthetic.png\"}]}") };
            }
            Check(request.RequestUri!.Host == "tr.rbxcdn.com", "only validated CDN image followed"); return new(HttpStatusCode.OK) { Content = new ByteArrayContent(png) };
        });
        using var avatars = new AccountAvatars(handler);
        var first = Task.Run(() => avatars.Get(1)).GetAwaiter().GetResult(); var second = Task.Run(() => avatars.Get(1)).GetAwaiter().GetResult();
        Check(first is { Width: 100, Height: 100 } && ReferenceEquals(first, second) && handler.Count == 2, "bounded avatar cached once");
        using var redirect = new FakeHttp((_, _) => new(HttpStatusCode.Redirect) { Content = new StringContent("synthetic redirect") });
        using var rejected = new AccountAvatars(redirect);
        Check(Task.Run(() => rejected.Get(1)).GetAwaiter().GetResult() == null && redirect.Count == 1, "metadata redirect never followed");
    }
    static void Graphite()
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-Graphite-Test-" + Guid.NewGuid().ToString("N"));
        try
        {
            var store = new AppearanceStore(root); var settings = new AppearanceSettings();
            string icon = Guid.NewGuid().ToString("N") + ".png"; settings.Images["app"] = new(icon);
            settings.Images["background"] = new(Guid.NewGuid().ToString("N") + ".png");
            store.ApplyPreset(settings, "graphite"); store.Save(settings); var reopened = store.Load();
            Check(reopened.Theme == "dark" && reopened.Accent == "neutral" && reopened.Image("app").File == icon && reopened.Image("background").File == "", "graphite uses neutral tokens and keeps icon");
            store.ApplyPreset(settings, "light"); settings.Validate(); Check(settings.Theme == "light", "light remains supported");
        }
        finally { if (Directory.Exists(root)) Directory.Delete(root, true); }
    }
}
