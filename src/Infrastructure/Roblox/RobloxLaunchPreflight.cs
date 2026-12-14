using System.Diagnostics;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record PlayerLaunchSelection(string Path, string Version);

// Read-only, unauthenticated deployment check. Never invokes an installer or
// changes the user's registered channel. Production URI and production EXE
// must be selected together; the protocol handler may point at a beta build.
internal static class RobloxLaunchPreflight
{
    internal static bool IsVersion(string? value) => value is { Length: 24 } &&
        value.StartsWith("version-", StringComparison.Ordinal) && value[8..].All(c => char.IsAsciiHexDigit(c));
    internal static void RequireNoInstaller(bool running)
    {
        if (running) throw new AccountException("Roblox đang cài/cập nhật. Đã dừng mở account mới để tránh làm tải lại các client. Chờ cửa sổ cập nhật kết thúc rồi thử lại.", "COOKIE_INSTALLER_RUNNING");
    }
    internal static bool InstallerRunning()
    {
        bool found = false;
        foreach (string name in new[] { "RobloxPlayerInstaller", "RobloxPlayerLauncher", "RobloxInstaller" })
            foreach (var process in Process.GetProcessesByName(name)) { using (process) found = true; }
        return found;
    }
    internal static string[] InstallRoots() =>
    [
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions"),
        System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions")
    ];
    internal static PlayerLaunchSelection Select(string version, IEnumerable<string> roots, Func<string, bool> exists)
    {
        if (!IsVersion(version)) throw new AccountException("Chưa xác minh được phiên bản Roblox từ dịch vụ chính thức. Chưa mở client.", "COOKIE_VERSION_UNKNOWN");
        foreach (string root in roots)
        {
            string path = System.IO.Path.Combine(root, version, "RobloxPlayerBeta.exe");
            if (exists(path)) return new(path, version);
        }
        throw new AccountException("Máy chưa có đúng bản Roblox kênh chính thức đang được phát hành. Chưa mở thêm account vì Roblox có thể chạy installer và đóng các game khác. Hãy cập nhật Roblox khi đã kết thúc các game, rồi thử lại.", "COOKIE_UPDATE_REQUIRED_INSTALL");
    }
    internal static async Task<PlayerLaunchSelection> Resolve(CancellationToken token, HttpMessageHandler? handler = null,
        string[]? roots = null, Func<string, bool>? exists = null, Func<bool>? installer = null)
    {
        installer ??= InstallerRunning;
        RequireNoInstaller(installer());
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(15));
        var requestToken = deadline.Token;
        using var client = new HttpClient(handler ?? new SocketsHttpHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false }) { Timeout = TimeSpan.FromSeconds(15) };
        using var request = new HttpRequestMessage(HttpMethod.Get, "https://clientsettingscdn.roblox.com/v2/client-version/WindowsPlayer");
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true };
        try
        {
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, requestToken);
            if (!response.IsSuccessStatusCode) throw new AccountException("Chưa kiểm tra được bản Roblox chính thức. Chưa mở client; thử lại sau khi kết nối ổn định.", "COOKIE_VERSION_UNKNOWN");
            using var body = await response.Content.ReadAsStreamAsync(requestToken);
            using var buffer = new MemoryStream(); byte[] chunk = new byte[2048]; int count;
            while ((count = await body.ReadAsync(chunk, requestToken)) > 0)
            {
                if (buffer.Length + count > 16384) throw new AccountException("Phản hồi phiên bản Roblox không hợp lệ. Chưa mở client.", "COOKIE_VERSION_UNKNOWN");
                buffer.Write(chunk, 0, count);
            }
            using var json = JsonDocument.Parse(buffer.ToArray());
            string version = json.RootElement.TryGetProperty("clientVersionUpload", out var property) && property.ValueKind == JsonValueKind.String ? property.GetString() ?? "" : "";
            RequireNoInstaller(installer());
            return Select(version, roots ?? InstallRoots(), exists ?? File.Exists);
        }
        catch (Exception ex) when (ex is HttpRequestException or JsonException or IOException || ex is OperationCanceledException && !token.IsCancellationRequested)
        { throw new AccountException("Không kiểm tra được phiên bản Roblox qua kết nối hiện tại. Chưa mở client và không tự chạy trình cập nhật.", "COOKIE_VERSION_UNKNOWN"); }
    }
}
