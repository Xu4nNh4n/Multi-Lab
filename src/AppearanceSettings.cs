using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record ImageAppearance(string File = "", string Fit = "cover", int Opacity = 18);
internal sealed class AppearanceSettings
{
    public int Version { get; set; } = 1;
    public string Theme { get; set; } = "dark";
    public string Accent { get; set; } = "neutral";
    public string Preset { get; set; } = "custom";
    public Dictionary<string, ImageAppearance> Images { get; set; } = [];
    internal static readonly string[] Slots = ["app", "tray", "logo", "sidebar", "background"];
    internal ImageAppearance Image(string slot) => Images.TryGetValue(slot, out var image) ? image : new();
    internal void Validate()
    {
        if (Version != 1 || Theme is not ("dark" or "light") || Accent is not ("neutral" or "violet" or "blue" or "green") || Preset is not ("custom" or "light" or "dark" or "anime" or "ocean") || Images == null || Images.Count > Slots.Length)
            throw new InvalidDataException("Cấu hình giao diện chưa hợp lệ.");
        foreach (var pair in Images)
        {
            var image = pair.Value;
            if (!Slots.Contains(pair.Key) || image == null || image.Fit is not ("cover" or "contain" or "stretch") || image.Opacity is < 0 or > 100 ||
                image.File == null || image.File.Length > 80 || (image.File.Length > 0 && (!Guid.TryParseExact(Path.GetFileNameWithoutExtension(image.File), "N", out _) || Path.GetExtension(image.File) != ".png" || Path.GetFileName(image.File) != image.File)))
                throw new InvalidDataException("Ảnh giao diện chưa hợp lệ.");
        }
    }
}

internal sealed class AppearanceStore(string root)
{
    internal static AppearanceStore Current() => new(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp"));
    internal string Root => root;
    internal string ImagesPath => Path.Combine(root, "Appearance");
    string SettingsPath => Path.Combine(root, "appearance.json");
    internal AppearanceSettings Load()
    {
        if (!File.Exists(SettingsPath))
        {
            string legacy = Path.Combine(root, "theme.txt");
            return new AppearanceSettings { Theme = File.Exists(legacy) && new FileInfo(legacy).Length < 32 && File.ReadAllText(legacy).Trim() == "light" ? "light" : "dark" };
        }
        if (new FileInfo(SettingsPath).Length > 16384) throw new InvalidDataException("Cấu hình giao diện quá lớn.");
        var settings = JsonSerializer.Deserialize<AppearanceSettings>(File.ReadAllText(SettingsPath)) ?? throw new InvalidDataException("Chưa đọc được giao diện.");
        settings.Validate(); return settings;
    }
    internal AppearanceSettings LoadOrDefault()
    {
        try { return Load(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or JsonException) { return new(); }
    }
    internal void Save(AppearanceSettings settings)
    {
        settings.Validate(); Directory.CreateDirectory(root);
        string temp = SettingsPath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try { File.WriteAllText(temp, JsonSerializer.Serialize(settings, new JsonSerializerOptions { WriteIndented = true })); File.Move(temp, SettingsPath, true); }
        finally { if (File.Exists(temp)) File.Delete(temp); }
    }
    internal string Import(string file)
    {
        using var bitmap = AppearanceImages.Read(file, 2048);
        Directory.CreateDirectory(ImagesPath); string name = Guid.NewGuid().ToString("N") + ".png";
        bitmap.Save(Path.Combine(ImagesPath, name), System.Drawing.Imaging.ImageFormat.Png); return name;
    }
    internal Bitmap? Read(ImageAppearance choice, int maximum = 2048)
    {
        if (choice.File.Length == 0) return null;
        var check = new AppearanceSettings(); check.Images["app"] = choice; check.Validate();
        return AppearanceImages.Read(Path.Combine(ImagesPath, choice.File), maximum);
    }
    internal void ApplyPreset(AppearanceSettings settings, string preset)
    {
        if (preset is not ("light" or "dark" or "anime" or "ocean")) throw new InvalidDataException("Chủ đề chưa hợp lệ.");
        settings.Theme = preset == "light" ? "light" : "dark";
        settings.Accent = preset == "anime" ? "violet" : preset == "ocean" ? "blue" : "neutral";
        settings.Images.Remove("sidebar"); settings.Images.Remove("background");
        if (preset == "anime")
        {
            using var image = AppearanceImages.DefaultWallpaper(); Directory.CreateDirectory(ImagesPath);
            string name = Guid.NewGuid().ToString("N") + ".png"; image.Save(Path.Combine(ImagesPath, name), System.Drawing.Imaging.ImageFormat.Png);
            settings.Images["background"] = new(name, "cover", 32); settings.Images["sidebar"] = new(name, "cover", 24);
        }
        settings.Preset = preset; settings.Validate();
    }
}
