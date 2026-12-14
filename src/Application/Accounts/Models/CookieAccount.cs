namespace RobloxMultiLab;

internal sealed record CookieAccount(Guid Id, long UserId, string Username, string Label, string CookieCipher, long? PlaceId, string Status)
{
    public override string ToString() => Label + " · @" + Username + (Status == "ready" ? " · Đã lưu cookie" : " · Cần kiểm tra phiên");
}
