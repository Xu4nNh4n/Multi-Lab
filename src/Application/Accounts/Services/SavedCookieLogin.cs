namespace RobloxMultiLab;

internal static class SavedCookieLogin
{
    internal static async Task<CookieLaunchGrant> GetGrant(ICookieAccountStore vault, Guid id, IRobloxSessionClient api, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        var account = vault.Get(id);
        if (account.Status != "ready")
            throw new AccountException("Phiên này từng bị Roblox từ chối. Bấm Kiểm tra phiên để thử lại trên kết nối hiện tại; chỉ cập nhật cookie khi phiên thực sự không còn được chấp nhận.", "COOKIE_UPDATE_REQUIRED");
        try { return await api.GetGrant(vault.ReadSession(account), token, account.UserId); }
        catch (AccountException ex) when (ex.Code is "COOKIE_EXPIRED" or "COOKIE_ACCOUNT_MISMATCH")
        {
            try { vault.MarkNeedsUpdate(account); }
            catch (Exception writeError) when (writeError is IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException or System.Text.Json.JsonException or AccountException)
            { throw new AccountException("Roblox từ chối phiên đã lưu; chưa ghi được trạng thái kho. Hãy cập nhật cookie trước khi thử lại.", "COOKIE_STATUS_SAVE_FAILED"); }
            throw;
        }
    }
    internal static async Task<ImportedCookieUser> CheckSession(ICookieAccountStore vault, Guid id, IRobloxSessionClient api, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); var account = vault.Get(id);
        // Only an explicit check revalidates a stored refusal. No ticket, launch,
        // challenge solving or repeated retries happen here.
        var user = await api.GetUser(vault.ReadSession(account), token);
        token.ThrowIfCancellationRequested();
        if (user.Id != account.UserId)
            throw new AccountException("Cookie hiện thuộc account khác với account đã lưu. Chưa mở khóa hoặc đăng nhập.", "COOKIE_ACCOUNT_MISMATCH");
        vault.RestoreVerifiedSession(account); return user;
    }
}
