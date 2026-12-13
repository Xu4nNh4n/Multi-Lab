using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal static class BrowserLogin
{
    public static string FindBrowser()
    {
        string[] candidates =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Microsoft", "Edge", "Application", "msedge.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Google", "Chrome", "Application", "chrome.exe"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Google", "Chrome", "Application", "chrome.exe")
        ];
        return candidates.FirstOrDefault(File.Exists) ?? throw new AccountException("Chưa tìm thấy Edge hoặc Chrome. Bạn có thể thêm bằng cookie trong app.");
    }

    public static async Task<string> Login(CancellationToken cancellation, Action<string> note, Func<bool> captureRequested)
    {
        string browser = FindBrowser();
        string root = Path.Combine(Path.GetTempPath(), "RobloxMultiLab-Login");
        string profile = Path.Combine(root, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(profile);
        using var lifetime = CancellationTokenSource.CreateLinkedTokenSource(cancellation);
        lifetime.CancelAfter(TimeSpan.FromMinutes(10));
        CancellationToken token = lifetime.Token;
        using var socket = new ClientWebSocket();
        using var verifier = new RobloxApi();
        int requestId = 0;
        Process? process = null;
        try
        {
            var start = new ProcessStartInfo(browser) { UseShellExecute = false };
            foreach (string arg in new[] { "--user-data-dir=" + profile, "--remote-debugging-port=0", "--remote-debugging-address=127.0.0.1",
                "--no-first-run", "--no-default-browser-check", "--new-window", "https://www.roblox.com/login" })
                start.ArgumentList.Add(arg);
            process = Process.Start(start) ?? throw new AccountException("Không mở được trình duyệt đăng nhập.");
            note("Bạn tự đăng nhập và hoàn tất CAPTCHA trong trình duyệt. Sau đó quay lại app, bấm Đã đăng nhập xong. Cửa sổ sẽ được giữ mở trong lúc bạn xác minh.");
            string activePort = Path.Combine(profile, "DevToolsActivePort");
            int port = 0;
            for (int i = 0; i < 120; i++)
            {
                token.ThrowIfCancellationRequested();
                if (File.Exists(activePort))
                {
                    try
                    {
                        string[] lines = await File.ReadAllLinesAsync(activePort, token);
                        if (lines.Length >= 2 && int.TryParse(lines[0], out port) && port > 1024 && port < 65536) break;
                    }
                    catch (IOException) { }
                }
                await Task.Delay(250, token);
            }
            if (port <= 1024 || port >= 65536) throw new AccountException("Không kết nối được phiên trình duyệt riêng. Hãy hủy rồi thử lại.");
            using var local = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(5) };
            using var version = JsonDocument.Parse(await local.GetStringAsync($"http://127.0.0.1:{port}/json/version", token));
            string rawUrl = version.RootElement.GetProperty("webSocketDebuggerUrl").GetString() ?? "";
            if (!Uri.TryCreate(rawUrl, UriKind.Absolute, out var ws) || ws.Scheme != "ws" || !IPAddress.TryParse(ws.Host, out var ip) ||
                !IPAddress.IsLoopback(ip) || ws.Port != port)
                throw new AccountException("Địa chỉ debugging không phải phiên cục bộ dự kiến.");
            await socket.ConnectAsync(ws, token);
            while (socket.State == WebSocketState.Open)
            {
                token.ThrowIfCancellationRequested();
                if (!captureRequested()) { await Task.Delay(500, token); continue; }
                using var response = await Call(socket, ++requestId, "Storage.getCookies", token);
                string? cookie = ReadCookie(response.RootElement);
                if (cookie == null)
                {
                    note("Chưa thấy phiên đăng nhập. Hoàn tất đăng nhập/CAPTCHA rồi bấm Đã đăng nhập xong lại. Trình duyệt vẫn được giữ mở.");
                    continue;
                }
                try
                {
                    note("Đang kiểm tra phiên với Roblox; chưa đóng trình duyệt...");
                    _ = await verifier.Authenticate(cookie, token);
                    return cookie;
                }
                catch (AccountException ex)
                { note(ex.Message + " Trình duyệt vẫn mở. Bạn có thể hoàn tất đăng nhập rồi bấm Đã đăng nhập xong lại."); }
                catch (HttpRequestException)
                { note("Chưa kết nối được dịch vụ xác thực. Trình duyệt vẫn mở; kiểm tra kết nối rồi bấm Đã đăng nhập xong lại."); }
                catch (OperationCanceledException) when (!token.IsCancellationRequested)
                { note("Kiểm tra phiên bị timeout. Trình duyệt vẫn mở; bạn có thể thử lại bằng nút Đã đăng nhập xong."); }
                await Task.Delay(800, token);
            }
            throw new AccountException("Cửa sổ đăng nhập đã đóng. Chưa thêm tài khoản.");
        }
        catch (WebSocketException) { throw new AccountException("Kết nối trình duyệt đã kết thúc. Chưa thêm tài khoản."); }
        finally
        {
            // Close only the temporary browser instance created for this login.
            if (socket.State == WebSocketState.Open)
            {
                try
                {
                    using var timeout = new CancellationTokenSource(2000);
                    byte[] close = JsonSerializer.SerializeToUtf8Bytes(new { id = ++requestId, method = "Browser.close" });
                    await socket.SendAsync(new ArraySegment<byte>(close), WebSocketMessageType.Text, true, timeout.Token);
                }
                catch (Exception ex) when (ex is OperationCanceledException or WebSocketException) { }
            }
            else if (process != null)
            {
                try { if (!process.HasExited) process.CloseMainWindow(); }
                catch (InvalidOperationException) { }
            }
            process?.Dispose();
            await Task.Delay(600);
            try
            {
                string full = Path.GetFullPath(profile);
                if (Path.GetDirectoryName(full) == Path.GetFullPath(root) && Guid.TryParseExact(Path.GetFileName(full), "N", out _))
                {
                    for (int i = 0; i < 12 && Directory.Exists(full); i++)
                    {
                        try { Directory.Delete(full, true); }
                        catch (IOException) when (i < 11) { await Task.Delay(250); }
                    }
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
            { note("Không dọn hết profile đăng nhập tạm. Hãy đóng cửa sổ đăng nhập riêng nếu nó còn mở."); }
        }
    }

    internal static string? ReadCookie(JsonElement reply)
    {
        if (!reply.TryGetProperty("result", out var result) || !result.TryGetProperty("cookies", out var cookies) || cookies.ValueKind != JsonValueKind.Array)
            return null;
        foreach (var item in cookies.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("name", out var name) && name.ValueKind == JsonValueKind.String && name.GetString() == ".ROBLOSECURITY" &&
                item.TryGetProperty("domain", out var domain) && domain.ValueKind == JsonValueKind.String && string.Equals(domain.GetString()?.TrimStart('.'), "roblox.com", StringComparison.OrdinalIgnoreCase) &&
                item.TryGetProperty("value", out var value) && value.ValueKind == JsonValueKind.String)
                return SessionCookie.Validate(value.GetString()!);
        }
        return null;
    }

    static async Task<JsonDocument> Call(ClientWebSocket socket, int id, string method, CancellationToken token)
    {
        byte[] request = JsonSerializer.SerializeToUtf8Bytes(new { id, method });
        await socket.SendAsync(new ArraySegment<byte>(request), WebSocketMessageType.Text, true, token);
        byte[] buffer = new byte[32768];
        while (true)
        {
            using var body = new MemoryStream();
            WebSocketReceiveResult result;
            do
            {
                result = await socket.ReceiveAsync(new ArraySegment<byte>(buffer), token);
                if (result.MessageType == WebSocketMessageType.Close) throw new AccountException("Đã đóng trình duyệt đăng nhập.");
                body.Write(buffer, 0, result.Count);
                if (body.Length > 2 * 1024 * 1024) throw new AccountException("Phản hồi trình duyệt quá lớn.");
            } while (!result.EndOfMessage);
            var document = JsonDocument.Parse(body.ToArray());
            if (document.RootElement.TryGetProperty("id", out var received) && received.TryGetInt32(out int number) && number == id)
                return document;
            document.Dispose();
        }
    }
}
