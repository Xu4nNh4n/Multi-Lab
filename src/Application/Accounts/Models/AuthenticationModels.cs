namespace RobloxMultiLab;

internal sealed class PastedCookie
{
    internal string Value { get; }
    PastedCookie(string value) => Value = value;
    internal static PastedCookie Parse(string input)
    {
        string value = input.Trim();
        const string name = ".ROBLOSECURITY=";
        if (value.StartsWith(name, StringComparison.OrdinalIgnoreCase)) value = value[name.Length..];
        if (value.Length is < 32 or > 32768 || value.Any(c => c < '!' || c > '~' || c is ';' or '"'))
            throw new AccountException("Dán toàn bộ giá trị .ROBLOSECURITY hoặc .ROBLOSECURITY=giá_trị; không dán nhiều cookie hay xuống dòng.", "COOKIE_FORMAT");
        return new(value);
    }
    public override string ToString() => "[cookie đã ẩn]";
}
internal sealed record ImportedCookieUser(long Id, string Name);
internal sealed class CookieLaunchGrant(ImportedCookieUser user, string ticket)
{
    internal ImportedCookieUser User { get; } = user;
    internal string Ticket { get; } = ticket;
    public override string ToString() => "[vé đăng nhập đã ẩn]";
}
