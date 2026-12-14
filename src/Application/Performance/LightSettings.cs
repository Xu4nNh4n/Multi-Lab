using System.Xml;

namespace RobloxMultiLab;

internal static class LightSettings
{
    internal static XmlDocument Transform(string xml)
    {
        var document = new XmlDocument { XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        document.Load(reader);
        var properties = document.SelectSingleNode("/roblox/Item[@class='UserGameSettings']/Properties")
            ?? throw new InvalidOperationException("Không nhận ra định dạng UserGameSettings. Chưa sửa file.");
        var changes = new (string Type, string Name, string Value)[]
        {
            ("token", "SavedQualityLevel", "1"), ("int", "GraphicsQualityLevel", "1"),
            ("token", "GraphicsOptimizationMode", "0"), ("bool", "MaxQualityEnabled", "false"),
            ("int", "FramerateCap", "30")
        };
        foreach (var change in changes)
        {
            var matches = properties.SelectNodes($"*[@name='{change.Name}']")!;
            if (matches.Count != 1 || matches[0]!.LocalName != change.Type)
                throw new InvalidOperationException("Thiếu hoặc sai kiểu thiết lập " + change.Name + ". Chưa sửa file.");
            matches[0]!.InnerText = change.Value;
        }
        return document;
    }
    public static string Apply()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "GlobalBasicSettings_13.xml");
        var changed = Transform(File.ReadAllText(path));
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "SettingsBackups");
        Directory.CreateDirectory(directory);
        string backup = Path.Combine(directory, "GlobalBasicSettings-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xml");
        File.Copy(path, backup, false);
        string temporary = path + ".multilab.tmp";
        try { changed.Save(temporary); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return backup;
    }
}
