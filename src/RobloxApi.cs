using System.Net;
using System.Net.Http;
using System.Text.Json;
using System.Diagnostics;
using System.Security.Cryptography;

namespace RobloxMultiLab;

internal sealed class LoginTicket(string value)
{
    internal string Value { get; } = value;
    public override string ToString() => "[vé đăng nhập đã ẩn]";
}

internal sealed class RobloxApi : IDisposable
{
    readonly HttpClient client;
    internal static readonly Uri UserEndpoint = new("https://users.roblox.com/v1/users/authenticated");
    internal static readonly Uri TicketEndpoint = new("https://auth.roblox.com/v1/authentication-ticket/");
    public RobloxApi() : this(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All }) { }
    internal RobloxApi(HttpMessageHandler handler)
    {
        client = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(25), MaxResponseContentBufferSize = 1024 * 1024 };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("RobloxMultiLab/0.3.0");
    }
    static HttpRequestMessage Request(HttpMethod method, Uri uri, string cookie, long placeId = 0)
    {
        var request = new HttpRequestMessage(method, uri);
        request.Headers.Add("Cookie", ".ROBLOSECURITY=" + SessionCookie.Validate(cookie));
        request.Headers.Referrer = new Uri(placeId > 0 ? "https://www.roblox.com/games/" + placeId + "/" : "https://www.roblox.com/");
        return request;
    }
    static void Check(HttpResponseMessage response)
    {
        if (response.IsSuccessStatusCode) return;
        throw new AccountException(response.StatusCode switch
        {
            HttpStatusCode.Unauthorized => "Phiên đăng nhập hết hạn hoặc không hợp lệ. Hãy đăng nhập lại.",
            HttpStatusCode.Forbidden => "Roblox từ chối yêu cầu (403). Có thể cần xác minh trên web. Chưa đủ cơ sở kết luận tài khoản bị khóa.",
            HttpStatusCode.TooManyRequests => "Roblox giới hạn yêu cầu (429). Hãy đợi rồi thử lại.",
            _ => "Roblox phản hồi HTTP " + (int)response.StatusCode + ". Không mở client."
        });
    }
    public async Task<SavedAccount> Authenticate(string cookie, CancellationToken token)
    {
        cookie = SessionCookie.Validate(cookie);
        using var request = Request(HttpMethod.Get, UserEndpoint, cookie);
        using var response = await client.SendAsync(request, token);
        Check(response);
        using var document = JsonDocument.Parse(await response.Content.ReadAsStringAsync(token));
        var root = document.RootElement;
        if (!root.TryGetProperty("id", out var id) || !id.TryGetInt64(out long uid) || uid <= 0 ||
            !root.TryGetProperty("name", out var name) || name.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(name.GetString()))
            throw new AccountException("Roblox không trả về tài khoản hợp lệ.");
        string username = name.GetString()!;
        if (username.Length > 100 || username.Any(char.IsControl)) throw new AccountException("Tên tài khoản không hợp lệ.");
        return new SavedAccount { UserId = uid, Username = username, DisplayName = username, Cookie = cookie };
    }
    public async Task<LoginTicket> Ticket(string cookie, long placeId, CancellationToken token)
    {
        if (placeId <= 0) throw new AccountException("Nhập Place ID hoặc link game công khai hợp lệ.");
        string? csrf = null;
        for (int attempt = 0; attempt < 2; attempt++)
        {
            using var request = Request(HttpMethod.Post, TicketEndpoint, cookie, placeId);
            request.Content = new StringContent("");
            if (csrf != null) request.Headers.Add("X-CSRF-TOKEN", csrf);
            using var response = await client.SendAsync(request, token);
            if (attempt == 0 && response.StatusCode == HttpStatusCode.Forbidden && response.Headers.TryGetValues("x-csrf-token", out var values))
            {
                csrf = values.FirstOrDefault();
                if (string.IsNullOrWhiteSpace(csrf) || csrf.Length > 8192 || csrf.Any(char.IsControl))
                    throw new AccountException("Roblox trả CSRF token không hợp lệ.");
                continue;
            }
            Check(response);
            if (!response.Headers.TryGetValues("rbx-authentication-ticket", out var tickets))
                throw new AccountException("Roblox chưa cấp vé đăng nhập. Không mở client.");
            string ticket = tickets.FirstOrDefault() ?? "";
            if (ticket.Length < 8 || ticket.Length > 16384 || ticket.Any(c => c < 33 || c > 126))
                throw new AccountException("Vé đăng nhập không hợp lệ. Không mở client.");
            return new LoginTicket(ticket);
        }
        throw new AccountException("Không lấy được vé đăng nhập.");
    }
    public void Dispose() => client.Dispose();
}

internal static class GameLauncher
{
    public static long ParsePlace(string input)
    {
        input = input.Trim();
        if (input.Length == 0)
            throw new AccountException("Chưa nhập game. Điền Place ID hoặc link game vào ô Game cần mở, rồi thử lại.", "PLACE_REQUIRED");
        if (long.TryParse(input, out long number) && number > 0) return number;
        if (Uri.TryCreate(input, UriKind.Absolute, out var uri) && uri.Scheme == "https" &&
            (uri.Host == "www.roblox.com" || uri.Host == "roblox.com"))
        {
            var parts = uri.AbsolutePath.Split('/', StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length >= 2 && parts[0] == "games" && long.TryParse(parts[1], out number) && number > 0) return number;
        }
        throw new AccountException("Chỉ hỗ trợ Place ID hoặc link https://www.roblox.com/games/... công khai. Chưa hỗ trợ link share/private server.", "PLACE_INVALID");
    }
    internal static string BuildProtocol(LoginTicket ticket, long placeId, long tracker, long time)
    {
        if (placeId <= 0 || tracker <= 0 || time <= 0) throw new AccountException("Tham số mở game không hợp lệ.");
        string launcher = $"https://assetgame.roblox.com/game/PlaceLauncher.ashx?request=RequestGame&placeId={placeId}&isPlayTogetherGame=false&browserTrackerId={tracker}";
        return "roblox-player:1+launchmode:play+gameinfo:" + Uri.EscapeDataString(ticket.Value)
            + "+launchtime:" + time + "+placelauncherurl:" + Uri.EscapeDataString(launcher)
            + "+browsertrackerid:" + tracker + "+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
    }
    public static void Launch(LoginTicket ticket, long placeId)
    {
        long tracker = RandomNumberGenerator.GetInt32(100000000, 999999999);
        string protocol = BuildProtocol(ticket, placeId, tracker, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
        // Ticket is passed only to the registered Roblox protocol handler. Never log this URI.
        using var process = Process.Start(new ProcessStartInfo(protocol) { UseShellExecute = true });
    }
}
