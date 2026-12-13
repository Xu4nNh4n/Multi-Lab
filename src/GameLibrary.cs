using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record SavedGame(long PlaceId, string Name)
{
    public override string ToString() => $"{Name}  •  {PlaceId}";
}

internal sealed class GameLibrary(string path)
{
    sealed record Document(int Version, List<SavedGame> Games);
    static void Validate(IReadOnlyCollection<SavedGame> games)
    {
        if (games.Count > 200 || games.Select(g => g.PlaceId).Distinct().Count() != games.Count ||
            games.Any(g => g.PlaceId <= 0 || string.IsNullOrWhiteSpace(g.Name) || g.Name.Length > 80 || g.Name.Any(char.IsControl)))
            throw new AccountException("Danh sách game không hợp lệ. Tên cần 1–80 ký tự, mỗi Place ID chỉ lưu một lần.", "GAME_LIBRARY_INVALID");
    }
    public List<SavedGame> Load()
    {
        if (!File.Exists(path)) return [];
        if (new FileInfo(path).Length > 256 * 1024) throw new AccountException("File game quá lớn. Chưa sửa file.", "GAME_LIBRARY_INVALID");
        var document = JsonSerializer.Deserialize<Document>(File.ReadAllText(path));
        if (document is not { Version: 1, Games: not null } || document.Games.Any(g => g is null))
            throw new AccountException("Không nhận ra danh sách game. Chưa sửa file.", "GAME_LIBRARY_INVALID");
        Validate(document.Games); return document.Games;
    }
    public void Save(List<SavedGame> games)
    {
        Validate(games);
        // Refuse to replace an unreadable existing library. Keep one previous version.
        _ = Load();
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, JsonSerializer.Serialize(new Document(1, games), new JsonSerializerOptions { WriteIndented = true }));
            if (File.Exists(path)) File.Copy(path, path + ".bak", true);
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    public static List<SavedGame> Upsert(IEnumerable<SavedGame> games, string name, string place)
    {
        var game = new SavedGame(GameLauncher.ParsePlace(place), name.Trim());
        var next = games.Where(g => g.PlaceId != game.PlaceId).Append(game).ToList();
        Validate(next); return next;
    }
}
