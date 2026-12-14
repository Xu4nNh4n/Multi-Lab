namespace RobloxMultiLab;

internal static class GameLibraryTests
{
    static void Check(bool value, string reason) { if (!value) throw new Exception(reason); }
    internal static (string Name, Action Run)[] All =>
    [
        ("Saved games survive reopen, rename by place and retain other entries", RoundTrip),
        ("Invalid game library is refused without overwriting the existing file", Invalid)
    ];
    static void RoundTrip()
    {
        string folder = Path.Combine(Path.GetTempPath(), "MultiLab-Games-Test-" + Guid.NewGuid().ToString("N"));
        string path = Path.Combine(folder, "games.json");
        try
        {
            var store = new GameLibrary(path);
            var games = GameLibrary.Upsert(store.Load(), "Game đầu", "https://www.roblox.com/games/1234/Test");
            games = GameLibrary.Upsert(games, "Game thứ hai", "5678"); store.Save(games);
            var reopened = new GameLibrary(path).Load();
            Check(reopened.Count == 2 && reopened.Single(g => g.PlaceId == 1234).Name == "Game đầu", "new store retains names and IDs");
            store.Save(GameLibrary.Upsert(reopened, "Tên mới", "1234"));
            Check(store.Load().Count == 2 && store.Load().Single(g => g.PlaceId == 1234).Name == "Tên mới", "rename must not duplicate a place");
            Check(new GameLibrary(path + ".bak").Load().Single(g => g.PlaceId == 1234).Name == "Game đầu", "previous version preserved");
        }
        finally { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
    }
    static void Invalid()
    {
        string folder = Path.Combine(Path.GetTempPath(), "MultiLab-Games-Test-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); string path = Path.Combine(folder, "games.json");
        try
        {
            bool rejected = false;
            try { GameLibrary.Upsert([], "  ", "1234"); } catch (AccountException) { rejected = true; }
            Check(rejected, "blank name must be rejected");
            foreach (string broken in new[] { "{bad", "{\"Version\":2,\"Games\":[]}", "{\"Version\":1,\"Games\":[null]}" })
            {
                File.WriteAllText(path, broken); rejected = false;
                try { new GameLibrary(path).Save([new SavedGame(1234, "Game")]); }
                catch (Exception ex) when (ex is AccountException or System.Text.Json.JsonException) { rejected = true; }
                Check(rejected && File.ReadAllText(path) == broken, "bad file must be preserved");
            }
        }
        finally { Directory.Delete(folder, true); }
    }
}
