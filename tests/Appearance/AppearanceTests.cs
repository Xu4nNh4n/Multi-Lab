namespace RobloxMultiLab;

internal static class AppearanceTests
{
    internal static readonly (string Name, Action Run)[] All =
    [
        ("Appearance preferences round-trip and retain independent image roles", Preferences),
        ("Appearance config rejects traversal, unknown roles and unsafe values", Validation),
        ("Imported image is resized, detached and stored without locking its source", Import),
        ("Malformed and oversized local images are refused without import", BadImages),
        ("Embedded logo and nine-size ICO export can be decoded independently", Icons),
        ("Live theme changes preserve text contrast and remain reversible", Theme),
        ("Anime preset saves bounded wallpaper while preserving custom icon roles", Presets),
        ("Wallpaper renders visibly underneath a normal content card", WallpaperRendering),
        ("Changing theme after an image import preserves its active role", ThemeKeepsImage)
    ];
    static void Check(bool ok, string message) { if (!ok) throw new InvalidOperationException(message); }
    static void Reject(Action action)
    { bool refused = false; try { action(); } catch (Exception ex) when (ex is IOException or InvalidDataException) { refused = true; } Check(refused, "Invalid appearance was accepted."); }
    static void Fixture(Action<string, AppearanceStore> action)
    {
        string root = Path.Combine(Path.GetTempPath(), "MultiLab-Appearance-Test-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(root);
        try { action(root, new AppearanceStore(root)); }
        finally { Directory.Delete(root, true); }
    }
    static void Preferences() => Fixture((_, store) =>
    {
        var settings = store.Load(); Check(settings.MotionEnabled && settings.MotionLevel == "rich", "existing installations should enable the requested expanded effects by default"); settings.Theme = "light"; settings.Accent = "violet"; settings.MotionEnabled = false; settings.MotionLevel = "balanced";
        settings.Images["app"] = new(Guid.NewGuid().ToString("N") + ".png", "contain", 100);
        settings.Images["background"] = new(Guid.NewGuid().ToString("N") + ".png", "cover", 22);
        store.Save(settings); var copy = store.Load();
        Check(copy.Theme == "light" && copy.Accent == "violet" && !copy.MotionEnabled && copy.MotionLevel == "balanced" && copy.Image("app") == settings.Image("app") && copy.Image("background").Opacity == 22 && copy.Image("tray").File == "", "Appearance lost independent choices.");
    });
    static void Validation()
    {
        foreach (var image in new[] { new ImageAppearance("../outside.png"), new ImageAppearance("C:\\outside.png"), new ImageAppearance("", "bad"), new ImageAppearance("", "cover", 200) })
        { var settings = new AppearanceSettings(); settings.Images["app"] = image; Reject(settings.Validate); }
        var bad = new AppearanceSettings(); bad.Images["unknown"] = new(); Reject(bad.Validate);
        Reject(new AppearanceSettings { Accent = "untrusted" }.Validate);
        Reject(new AppearanceSettings { MotionLevel = "unknown" }.Validate);
    }
    static void Import() => Fixture((root, store) =>
    {
        string source = Path.Combine(root, "source.bmp");
        using (var bitmap = new Bitmap(2200, 1000)) { using var g = Graphics.FromImage(bitmap); g.Clear(Color.MediumPurple); bitmap.Save(source, System.Drawing.Imaging.ImageFormat.Bmp); }
        string name = store.Import(source); File.Delete(source);
        using var loaded = store.Read(new(name));
        Check(loaded is { Width: 2048 } && loaded.Height < loaded.Width && File.Exists(Path.Combine(store.ImagesPath, name)), "Import did not detach/resize.");
    });
    static void BadImages() => Fixture((root, store) =>
    {
        string bad = Path.Combine(root, "fake.png"); File.WriteAllText(bad, "<svg/>not an image"); Reject(() => store.Import(bad));
        string large = Path.Combine(root, "oversize.png"); using (var file = File.Create(large)) file.SetLength(20 * 1024 * 1024 + 1);
        Reject(() => store.Import(large)); Check(!Directory.Exists(store.ImagesPath), "Rejected image was imported.");
    });
    static void Icons() => Fixture((root, _) =>
    {
        using var logo = AppearanceImages.DefaultLogo(); Check(logo.Width == 512 && logo.Height == 512, "Missing bounded embedded logo.");
        using var defaultStream = new MemoryStream(AppearanceImages.DefaultIcon()); using var embedded = new Icon(defaultStream, 32, 32); Check(embedded.Width == 32, "Embedded icon decode failed.");
        string output = Path.Combine(root, "logo.ico"); AppearanceImages.ExportIcon(logo, output, "cover");
        using var file = File.OpenRead(output); using var reader = new BinaryReader(file);
        Check(reader.ReadUInt16() == 0 && reader.ReadUInt16() == 1 && reader.ReadUInt16() == 9, "Invalid multi-resolution ICO.");
        using var icon = new Icon(output, 48, 48); Check(icon.Width == 48, "ICO decode failed.");
    });
    static void Theme()
    {
        bool original = LabTheme.IsLight; string accent = LabTheme.AccentName;
        try
        {
            foreach (bool light in new[] { false, true }) foreach (string color in new[] { "neutral", "violet", "blue", "green" })
            { LabTheme.SetAppearance(light, color); Check(Math.Abs(LabTheme.Accent.GetBrightness() - LabTheme.Background.GetBrightness()) > .25f && LabTheme.Text != LabTheme.Background, "Theme contrast regressed."); }
        }
        finally { LabTheme.SetAppearance(original, accent); }
    }
    static void Presets() => Fixture((_, store) =>
    {
        var settings = new AppearanceSettings(); var icon = new ImageAppearance(Guid.NewGuid().ToString("N") + ".png", "contain", 100); settings.Images["app"] = icon;
        store.ApplyPreset(settings, "anime"); store.Save(settings); var loaded = store.Load();
        using var wallpaper = store.Read(loaded.Image("background"));
        Check(loaded.Theme == "dark" && loaded.Accent == "violet" && loaded.Preset == "anime" && loaded.Image("app") == icon && wallpaper != null && Math.Max(wallpaper.Width, wallpaper.Height) <= 1600, "Anime theme lost image or custom icon.");
        store.ApplyPreset(settings, "light"); Check(settings.Image("background").File == "" && settings.Theme == "light" && settings.Image("app") == icon, "Minimal preset retained wallpaper or changed icon.");
    });
    static void WallpaperRendering()
    {
        using var form = new Form { ShowInTaskbar = false, Size = new(240, 240) };
        using var canvas = new WallpaperPanel { Dock = DockStyle.Fill, BackColor = Color.White };
        using var card = new LabPanel { Bounds = new(20, 20, 140, 140), BackColor = Color.White };
        using var art = new Bitmap(100, 100); using (var graphics = Graphics.FromImage(art)) graphics.Clear(Color.DarkMagenta);
        canvas.Controls.Add(card); form.Controls.Add(canvas); form.Show(); Application.DoEvents();
        using var before = new Bitmap(card.Width, card.Height); card.DrawToBitmap(before, card.ClientRectangle);
        canvas.Artwork = art; canvas.Placement = new("", "cover", 100); canvas.Invalidate(true); Application.DoEvents();
        using var after = new Bitmap(card.Width, card.Height); card.DrawToBitmap(after, card.ClientRectangle);
        Check(Math.Abs(before.GetPixel(70, 70).G - after.GetPixel(70, 70).G) > 30, "Saved wallpaper remains invisible behind content cards.");
        canvas.Artwork = null; form.Close();
    }
    static void ThemeKeepsImage() => Fixture((root, store) =>
    {
        string source = Path.Combine(root, "photo.png"); using (var bitmap = new Bitmap(32, 32)) bitmap.Save(source, System.Drawing.Imaging.ImageFormat.Png);
        var settings = store.Load(); string file = store.Import(source); settings.Images["background"] = new(file, "contain", 80); store.Save(settings);
        var changed = store.Load(); changed.Theme = "light"; changed.Accent = "violet"; store.Save(changed);
        Check(store.Load().Image("background") == new ImageAppearance(file, "contain", 80), "Theme action discarded an already selected photo.");
    });
}
