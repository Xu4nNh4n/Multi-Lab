namespace RobloxMultiLab;

// Public game identifiers only. No authentication ticket, cookie or launcher URI.
internal static class GamePlace
{
    internal static long Parse(string input)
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
}
