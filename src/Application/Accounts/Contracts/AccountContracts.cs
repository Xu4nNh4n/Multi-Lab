namespace RobloxMultiLab;

// Business rules use these ports; DPAPI and Roblox HTTP implement them outside
// the Application layer. No WinForms or HTTP/storage types in this contract.
internal interface ICookieAccountStore
{
    CookieAccount Get(Guid id);
    PastedCookie ReadSession(CookieAccount account);
    void MarkNeedsUpdate(CookieAccount account);
    void RestoreVerifiedSession(CookieAccount account);
}

internal interface IRobloxSessionClient
{
    Task<ImportedCookieUser> GetUser(PastedCookie cookie, CancellationToken token);
    Task<CookieLaunchGrant> GetGrant(PastedCookie cookie, CancellationToken token, long? expectedUserId = null);
}
