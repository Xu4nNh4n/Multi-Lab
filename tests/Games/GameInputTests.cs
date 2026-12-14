namespace RobloxMultiLab;

internal static class GameInputTests
{
    internal static (string Name, Action Run)[] All =>
    [
        ("Public game identifiers reject lookalike domains and launcher URIs", PublicPlace),
        ("Missing game is explicit and last valid place survives reopening", LastPlace),
        ("Retired browser cookie capture and legacy cookie vault remain absent with explicit import", NoLegacyAuthentication)
    ];
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    static void Reject(Action action)
    {
        bool rejected = false;
        try { action(); } catch (AccountException) { rejected = true; }
        Check(rejected, "expected validation refusal");
    }
    static void PublicPlace()
    {
        Check(GamePlace.Parse("https://www.roblox.com/games/1234/Game") == 1234, "valid game");
        Check(GamePlace.Parse("1234") == 1234, "valid ID");
        foreach (string value in new[] { "https://roblox.com.evil.test/games/1234", "https://evil.test/games/1234", "http://www.roblox.com/games/1234", "roblox-player:any", "-1", "https://www.roblox.com/share?code=abc" })
            Reject(() => GamePlace.Parse(value));
    }
    static void LastPlace()
    {
        try { GamePlace.Parse("  "); throw new Exception("expected missing place"); }
        catch (AccountException ex) { Check(ex.Code == "PLACE_REQUIRED", "missing field must have a specific reason"); }
        string folder = Path.Combine(Path.GetTempPath(), "MultiLab-Place-Test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "last-place.txt");
        try
        {
            Check(new LastPlaceStore(path).Load() == "", "fresh start should not choose a game silently");
            new LastPlaceStore(path).Save(GamePlace.Parse("https://www.roblox.com/games/1234/Test?ignored=value"));
            Check(File.ReadAllText(path) == "1234" && new LastPlaceStore(path).Load() == "1234", "reopen remembers only public numeric ID");
            File.WriteAllText(path, "roblox-player:unexpected");
            Check(new LastPlaceStore(path).Load() == "", "unexpected data is not loaded into game field");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
    static void NoLegacyAuthentication()
    {
        var assembly = typeof(Program).Assembly;
        foreach (string name in new[] { "AccountsForm", "BrowserLogin", "RobloxApi", "AccountStore", "SessionCookie", "SavedAccount", "LoginTicket", "LaunchPolicy", "GameLauncher" })
            Check(assembly.GetType("RobloxMultiLab." + name) == null, "legacy authentication implementation remains: " + name);
    }
}
