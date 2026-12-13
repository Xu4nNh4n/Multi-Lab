using System.Diagnostics;
using System.Net;
using System.Net.Http;
using System.Net.Sockets;

namespace RobloxMultiLab;

internal sealed record NetworkTarget(string Name, Uri Address);
internal sealed record NetworkCheck(string Name, string Host, string Dns, string Https, string Detail, bool Responded);

// Only public, unauthenticated connectivity checks. A reachable root (even 404)
// does not prove that a user's challenge, login or Home page will work.
internal static class NetworkProbe
{
    internal static readonly NetworkTarget[] Targets =
    [
        new("Đăng nhập Roblox", new("https://www.roblox.com/newlogin")),
        new("Giao diện Roblox", new("https://css.rbxcdn.com/")),
        new("CAPTCHA Roblox / Arkose", new("https://roblox-api.arkoselabs.com/")),
        new("Tài nguyên Arkose", new("https://client-api.arkoselabs.com/")),
        new("Hộp thoại xác minh Roblox", new("https://apis.roblox.com/challenge-dialog-service/v1/dialogs"))
    ];
    internal static bool PublicAddress(IPAddress address)
    {
        if (address.IsIPv4MappedToIPv6) address = address.MapToIPv4();
        if (IPAddress.IsLoopback(address) || address.Equals(IPAddress.Any) || address.Equals(IPAddress.IPv6Any) || address.IsIPv6LinkLocal || address.IsIPv6Multicast || address.IsIPv6SiteLocal) return false;
        var bytes = address.GetAddressBytes();
        return address.AddressFamily == AddressFamily.InterNetworkV6 ? (bytes[0] & 0xfe) != 0xfc :
            bytes[0] != 0 && bytes[0] != 10 && bytes[0] != 127 && bytes[0] < 224 &&
            !(bytes[0] == 169 && bytes[1] == 254) && !(bytes[0] == 172 && bytes[1] is >= 16 and <= 31) &&
            !(bytes[0] == 192 && bytes[1] == 168) && !(bytes[0] == 100 && bytes[1] is >= 64 and <= 127);
    }
    internal static async Task RunAsync(IProgress<NetworkCheck> progress, CancellationToken cancellation)
    {
        using var handler = new HttpClientHandler { UseCookies = false, AllowAutoRedirect = false };
        using var http = new HttpClient(handler) { Timeout = TimeSpan.FromSeconds(12) };
        await Task.WhenAll(Targets.Select(async target => progress.Report(await CheckAsync(target,
            (host, token) => Dns.GetHostAddressesAsync(host, token),
            async (uri, token) =>
            {
                using var request = new HttpRequestMessage(HttpMethod.Get, uri);
                using var response = await http.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token);
                return (int)response.StatusCode;
            }, cancellation))));
    }
    internal static async Task<NetworkCheck> CheckAsync(NetworkTarget target,
        Func<string, CancellationToken, Task<IPAddress[]>> resolve,
        Func<Uri, CancellationToken, Task<int>> send, CancellationToken cancellation)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellation); timeout.CancelAfter(TimeSpan.FromSeconds(15));
        string dns = "Chưa rõ"; var watch = Stopwatch.StartNew();
        try
        {
            var addresses = await resolve(target.Address.Host, timeout.Token);
            if (addresses.Length == 0) return new(target.Name, target.Address.Host, "Không có kết quả", "Chưa thử", "Không tìm được địa chỉ của dịch vụ.", false);
            if (addresses.Any(address => !PublicAddress(address)))
                return new(target.Name, target.Address.Host, "Có địa chỉ nội bộ", "Chưa gửi", "DNS trả địa chỉ nội bộ/loopback. Kiểm tra DNS hoặc bộ lọc mạng; chưa gửi yêu cầu HTTPS.", false);
            dns = "Phân giải được";
            int status = await send(target.Address, timeout.Token);
            return new(target.Name, target.Address.Host, dns, "HTTP " + status,
                $"Có phản hồi HTTPS sau {watch.Elapsed.TotalSeconds:0.0}s. Chưa xác nhận CAPTCHA hoặc đăng nhập thành công.", true);
        }
        catch (OperationCanceledException) when (!cancellation.IsCancellationRequested)
        { return new(target.Name, target.Address.Host, dns, "Hết thời gian", "Dịch vụ chưa phản hồi trong thời gian kiểm tra.", false); }
        catch (SocketException)
        { return new(target.Name, target.Address.Host, "Lỗi phân giải", "Chưa thử", "DNS hiện tại chưa phân giải được dịch vụ này.", false); }
        catch (HttpRequestException ex)
        { return new(target.Name, target.Address.Host, dns, "Chưa kết nối được", ex.HttpRequestError == HttpRequestError.SecureConnectionError ? "Không xác minh được kết nối HTTPS. Tool giữ kiểm tra chứng chỉ." : "Kết nối bị từ chối, ngắt hoặc chưa tới được dịch vụ.", false); }
    }
}
