using System.Net;
using System.Net.Http;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

// HTTP only. No browser capture, session refresh or third-party endpoints.
// Persistence is handled separately by the explicit encrypted account vault.
internal sealed class CookieImportClient : IRobloxSessionClient, IDisposable
{
    Task<ImportedCookieUser> IRobloxSessionClient.GetUser(PastedCookie cookie, CancellationToken token) => GetUser(cookie, token);
    Task<CookieLaunchGrant> IRobloxSessionClient.GetGrant(PastedCookie cookie, CancellationToken token, long? expectedUserId) => GetGrant(cookie, token, expectedUserId);
    static readonly Uri UserEndpoint = new("https://users.roblox.com/v1/users/authenticated");
    static readonly Uri AssertionEndpoint = new("https://auth.roblox.com/v1/client-assertion/");
    static readonly Uri TicketEndpoint = new("https://auth.roblox.com/v1/authentication-ticket/");
    readonly HttpClient http;
    internal CookieImportClient(HttpMessageHandler? handler = null)
    {
        http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli });
        http.Timeout = TimeSpan.FromSeconds(25); http.MaxResponseContentBufferSize = 256 * 1024;
    }
    static void Status(HttpResponseMessage response, Uri endpoint)
    {
        string stage = endpoint == UserEndpoint ? "kiểm tra account" : endpoint == AssertionEndpoint ? "chuẩn bị xác thực" : "xin vé mở client";
        if (response.Headers.Contains("rblx-challenge-id") || response.Headers.Contains("rblx-challenge-type"))
            throw new AccountException("Roblox yêu cầu xác minh. Bạn tự xác minh trên Roblox rồi lấy cookie phiên mới; tool không tự giải CAPTCHA/MFA.", "COOKIE_CHALLENGE");
        if (response.StatusCode == HttpStatusCode.Unauthorized)
            throw new AccountException($"Roblox từ chối phiên ở bước {stage} (HTTP 401). Chưa xác định do cookie hết hạn, bị thu hồi hay ràng buộc phiên/kết nối. Dùng Kiểm tra phiên sau khi bạn tự đăng nhập/xác minh lại trong Roblox.", "COOKIE_EXPIRED");
        if (response.StatusCode == HttpStatusCode.TooManyRequests)
            throw new AccountException("Roblox đang giới hạn yêu cầu. Đợi một lúc rồi thử lại; tool chưa mở client.", "COOKIE_RATE_LIMIT");
        if ((int)response.StatusCode is >= 300 and < 400)
            throw new AccountException("Dịch vụ xác thực trả về chuyển hướng. Tool không chuyển tiếp cookie sang địa chỉ khác.", "COOKIE_REDIRECT");
    }
    async Task<HttpResponseMessage> Send(HttpMethod method, Uri endpoint, PastedCookie cookie, string? body, string? csrf, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        using var request = new HttpRequestMessage(method, endpoint);
        request.Headers.Add("Cookie", ".ROBLOSECURITY=" + cookie.Value);
        request.Headers.Referrer = new Uri("https://www.roblox.com/");
        request.Headers.TryAddWithoutValidation("Origin", "https://www.roblox.com");
        request.Headers.TryAddWithoutValidation("Accept", "application/json");
        if (method == HttpMethod.Post)
        {
            request.Content = new StringContent(body ?? "{}", Encoding.UTF8, "application/json");
            if (!string.IsNullOrEmpty(csrf)) request.Headers.Add("x-csrf-token", csrf);
            if (endpoint == TicketEndpoint) request.Headers.Add("RBXAuthenticationNegotiation", "1");
        }
        HttpResponseMessage response;
        try { response = await http.SendAsync(request, token); }
        catch (OperationCanceledException) when (token.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException)
        { throw new AccountException("Chưa kết nối được dịch vụ xác thực Roblox. Kiểm tra kết nối hiện tại rồi thử lại; tool chưa chạy client.", "COOKIE_NETWORK"); }
        try { Status(response, endpoint); return response; }
        catch { response.Dispose(); throw; }
    }
    static string? Header(HttpResponseMessage response, string name)
        => response.Headers.TryGetValues(name, out var values) ? values.FirstOrDefault() : null;
    async Task<HttpResponseMessage> Post(Uri endpoint, PastedCookie cookie, string body, CancellationToken token)
    {
        var first = await Send(HttpMethod.Post, endpoint, cookie, body, null, token);
        string? csrf = Header(first, "x-csrf-token");
        if (first.StatusCode != HttpStatusCode.Forbidden || string.IsNullOrWhiteSpace(csrf)) return first;
        first.Dispose(); return await Send(HttpMethod.Post, endpoint, cookie, body, csrf, token);
    }
    internal async Task<ImportedCookieUser> GetUser(PastedCookie cookie, CancellationToken token)
    {
        ImportedCookieUser user;
        using (var identity = await Send(HttpMethod.Get, UserEndpoint, cookie, null, null, token))
        {
            if (!identity.IsSuccessStatusCode) throw new AccountException($"Roblox từ chối kiểm tra phiên (HTTP {(int)identity.StatusCode}). Đây chưa phải bằng chứng cookie hết hạn. Chưa sửa cookie hoặc chạy client.", "COOKIE_IDENTITY_REFUSED");
            try
            {
                using var json = JsonDocument.Parse(await identity.Content.ReadAsStringAsync(token));
                long id = json.RootElement.GetProperty("id").GetInt64(); string name = json.RootElement.GetProperty("name").GetString() ?? "";
                if (id <= 0 || name.Length is < 3 or > 20 || name.Any(c => !char.IsAsciiLetterOrDigit(c) && c != '_')) throw new JsonException();
                user = new(id, name);
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException or FormatException)
            { throw new AccountException("Phản hồi kiểm tra account không hợp lệ. Tool chưa mở client.", "COOKIE_IDENTITY_INVALID"); }
        }
        return user;
    }
    internal async Task<CookieLaunchGrant> GetGrant(PastedCookie cookie, CancellationToken token, long? expectedUserId = null)
    {
        var user = await GetUser(cookie, token);
        if (expectedUserId != null && user.Id != expectedUserId)
            throw new AccountException("Phiên cookie không khớp account đã chọn. Hãy cập nhật cookie; tool chưa xin vé hoặc mở Roblox.", "COOKIE_ACCOUNT_MISMATCH");
        string body = "{}";
        using (var assertion = await Send(HttpMethod.Get, AssertionEndpoint, cookie, null, null, token))
        {
            if (assertion.IsSuccessStatusCode) body = await AssertionBody(assertion, token);
            else if (assertion.StatusCode == HttpStatusCode.MethodNotAllowed)
            {
                using var posted = await Post(AssertionEndpoint, cookie, "{}", token);
                if (posted.IsSuccessStatusCode) body = await AssertionBody(posted, token);
                else if (posted.StatusCode != HttpStatusCode.NotFound) throw new AccountException("Roblox chưa cấp client assertion.", "COOKIE_ASSERTION_REFUSED");
            }
            else if (assertion.StatusCode != HttpStatusCode.NotFound)
                throw new AccountException("Roblox chưa cấp client assertion.", "COOKIE_ASSERTION_REFUSED");
        }
        using var response = await Post(TicketEndpoint, cookie, body, token);
        if (!response.IsSuccessStatusCode) throw new AccountException("Roblox từ chối cấp vé đăng nhập. Phiên có thể bị ràng buộc thiết bị hoặc cần xác minh lại.", "COOKIE_TICKET_REFUSED");
        string ticket = Header(response, "rbx-authentication-ticket") ?? "";
        if (ticket.Length is < 8 or > 32768 || ticket.Any(c => c < '!' || c > '~'))
            throw new AccountException("Roblox chưa trả về vé đăng nhập hợp lệ.", "COOKIE_TICKET_INVALID");
        return new(user, ticket);
    }
    static async Task<string> AssertionBody(HttpResponseMessage response, CancellationToken token)
    {
        try
        {
            string body = await response.Content.ReadAsStringAsync(token); using var json = JsonDocument.Parse(body);
            if (json.RootElement.ValueKind != JsonValueKind.Object) throw new JsonException(); return body;
        }
        catch (JsonException) { throw new AccountException("Phản hồi client assertion không hợp lệ.", "COOKIE_ASSERTION_INVALID"); }
    }
    public void Dispose() => http.Dispose();
}
