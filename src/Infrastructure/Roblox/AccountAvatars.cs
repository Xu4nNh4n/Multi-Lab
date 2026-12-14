using System.Net;
using System.Net.Http;
using System.Text.Json;

namespace RobloxMultiLab;

// Public thumbnails only. This client never receives a cookie or login ticket.
internal sealed class AccountAvatars : IDisposable
{
    readonly HttpClient http;
    readonly CancellationTokenSource lifetime = new();
    readonly SemaphoreSlim slots = new(3);
    readonly Dictionary<long, Task<Bitmap?>> cache = [];
    bool disposed;
    internal AccountAvatars(HttpMessageHandler? handler = null)
    {
        http = new(handler ?? new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false, UseProxy = false, AutomaticDecompression = DecompressionMethods.GZip });
        http.Timeout = TimeSpan.FromSeconds(12); http.MaxResponseContentBufferSize = 512 * 1024;
    }
    internal static bool AllowedImage(Uri uri) => uri.Scheme == "https" && uri.Port == 443 && uri.UserInfo.Length == 0 && uri.Host.EndsWith(".rbxcdn.com", StringComparison.OrdinalIgnoreCase);
    internal static Uri? ImageUrl(string json, long userId)
    {
        using var document = JsonDocument.Parse(json);
        foreach (var item in document.RootElement.GetProperty("data").EnumerateArray())
            if (item.GetProperty("targetId").GetInt64() == userId && item.GetProperty("state").GetString() == "Completed" &&
                Uri.TryCreate(item.GetProperty("imageUrl").GetString(), UriKind.Absolute, out var uri) && AllowedImage(uri)) return uri;
        return null;
    }
    internal Bitmap? Peek(long userId)
    { lock (cache) return !disposed && cache.TryGetValue(userId, out var task) && task.IsCompletedSuccessfully ? task.Result : null; }
    internal Task<Bitmap?> Get(long userId)
    {
        lock (cache)
        {
            if (disposed || userId <= 0) return Task.FromResult<Bitmap?>(null);
            if (!cache.TryGetValue(userId, out var task)) cache[userId] = task = Fetch(userId);
            return task;
        }
    }
    async Task<Bitmap?> Fetch(long id)
    {
        bool acquired = false;
        try
        {
            await slots.WaitAsync(lifetime.Token); acquired = true;
            string target = "https://thumbnails.roblox.com/v1/users/avatar-headshot?userIds=" + id.ToString(System.Globalization.CultureInfo.InvariantCulture) + "&size=100x100&format=Png&isCircular=false";
            using var response = await http.GetAsync(target, lifetime.Token);
            if (!response.IsSuccessStatusCode) return null;
            string body = await response.Content.ReadAsStringAsync(lifetime.Token);
            if (body.Length > 65536) return null;
            var uri = ImageUrl(body, id); if (uri == null) return null;
            using var imageResponse = await http.GetAsync(uri, lifetime.Token);
            if (!imageResponse.IsSuccessStatusCode) return null;
            byte[] bytes = await imageResponse.Content.ReadAsByteArrayAsync(lifetime.Token);
            if (bytes.Length < 24 || !bytes.AsSpan(0, 8).SequenceEqual(new byte[] { 137, 80, 78, 71, 13, 10, 26, 10 })) return null;
            uint width = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(16, 4));
            uint height = System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(bytes.AsSpan(20, 4));
            if (width is 0 or > 512 || height is 0 or > 512) return null;
            using var stream = new MemoryStream(bytes); using var source = Image.FromStream(stream);
            if (source.Width > 512 || source.Height > 512) return null;
            var bitmap = new Bitmap(source, new Size(100, 100));
            lock (cache) { if (disposed) { bitmap.Dispose(); return null; } }
            return bitmap;
        }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or JsonException or InvalidOperationException or KeyNotFoundException or FormatException or ArgumentException or System.Runtime.InteropServices.ExternalException) { return null; }
        finally { if (acquired) slots.Release(); }
    }
    public void Dispose()
    {
        lock (cache)
        {
            if (disposed) return; disposed = true; lifetime.Cancel(); http.Dispose();
            foreach (var task in cache.Values) if (task.IsCompletedSuccessfully) task.Result?.Dispose();
            cache.Clear();
        }
    }
}
