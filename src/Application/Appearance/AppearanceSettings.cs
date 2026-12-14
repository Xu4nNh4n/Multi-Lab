using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record ImageAppearance(string File = "", string Fit = "cover", int Opacity = 18);
internal sealed class AppearanceSettings
{
    public int Version { get; set; } = 1;
    public string Theme { get; set; } = "dark";
    public string Accent { get; set; } = "neutral";
    public string Preset { get; set; } = "custom";
    public bool MotionEnabled { get; set; } = true;
    public string MotionLevel { get; set; } = "rich";
    public Dictionary<string, ImageAppearance> Images { get; set; } = [];
    internal static readonly string[] Slots = ["app", "tray", "logo", "sidebar", "background"];
    internal ImageAppearance Image(string slot) => Images.TryGetValue(slot, out var image) ? image : new();
    internal void Validate()
    {
        if (Version != 1 || Theme is not ("dark" or "light") || Accent is not ("neutral" or "violet" or "blue" or "green") || Preset is not ("custom" or "light" or "dark" or "anime" or "ocean" or "graphite") || MotionLevel is not ("light" or "balanced" or "rich") || Images == null || Images.Count > Slots.Length)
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
