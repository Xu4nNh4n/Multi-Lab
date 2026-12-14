using System.Text;
using System.Text.Json;
using System.Xml;

namespace RobloxMultiLab;

// Edits Roblox's own startup preferences. This is not a live FPS setter.
internal sealed class GraphicsSettings(string settingsPath, string journalPath)
{
    internal sealed record Change(string Type, string Name, string? Before, string Written, string? PreviousWritten = null);
    sealed record Journal(int Version, List<Change> Changes);
    static readonly Dictionary<string, string> Allowed = new() { ["FramerateCap"] = "int", ["GraphicsQualityLevel"] = "int", ["SavedQualityLevel"] = "token" };
    public static GraphicsSettings ForCurrentUser() => new(
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "GlobalBasicSettings_13.xml"),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "graphics-undo.json"));
    internal static XmlDocument Parse(string xml)
    {
        var document = new XmlDocument { XmlResolver = null, PreserveWhitespace = true };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, MaxCharactersInDocument = 2 * 1024 * 1024 });
        document.Load(reader); Properties(document); return document;
    }
    static XmlNode Properties(XmlDocument doc)
    {
        var matches = doc.SelectNodes("/roblox/Item[@class='UserGameSettings']/Properties")!;
        if (matches.Count != 1) throw new InvalidOperationException("Không nhận ra cấu hình Roblox; chưa sửa file.");
        return matches[0]!;
    }
    static XmlNode? Field(XmlDocument doc, string name, string type)
    {
        var matches = Properties(doc).SelectNodes("*[@name='" + name + "']")!;
        if (matches.Count > 1 || (matches.Count == 1 && matches[0]!.LocalName != type))
            throw new InvalidOperationException("Cấu hình trùng hoặc sai kiểu " + name + "; chưa sửa file.");
        return matches.Count == 0 ? null : matches[0];
    }
    static void Set(XmlDocument doc, string name, string type, string? value)
    {
        var field = Field(doc, name, type);
        if (value == null) { field?.ParentNode!.RemoveChild(field); return; }
        if (field == null)
        {
            field = doc.CreateElement(type); var attr = doc.CreateAttribute("name"); attr.Value = name; field.Attributes!.Append(attr); Properties(doc).AppendChild(field);
        }
        field.InnerText = value;
    }
    static void AtomicWrite(string path, string text)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            using (var stream = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            { byte[] bytes = Encoding.UTF8.GetBytes(text); stream.Write(bytes); stream.Flush(true); }
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
    string ReadSettings()
    {
        if (!File.Exists(settingsPath)) throw new InvalidOperationException("Chưa có cấu hình Roblox. Mở Roblox chính thức một lần rồi thử lại.");
        if (new FileInfo(settingsPath).Length > 2 * 1024 * 1024) throw new InvalidOperationException("Cấu hình quá lớn; chưa sửa file.");
        return File.ReadAllText(settingsPath);
    }
    Journal ReadJournal()
    {
        if (!File.Exists(journalPath)) return new(1, []);
        if (new FileInfo(journalPath).Length > 64 * 1024) throw new InvalidOperationException("Dữ liệu hoàn tác không hợp lệ.");
        var record = JsonSerializer.Deserialize<Journal>(File.ReadAllText(journalPath)) ?? throw new InvalidOperationException("Dữ liệu hoàn tác không hợp lệ.");
        if (record.Version != 1 || record.Changes is null || record.Changes.Count > 3 ||
            record.Changes.Any(c => c == null || string.IsNullOrEmpty(c.Name) || c.Written == null || !Allowed.TryGetValue(c.Name, out var type) || type != c.Type || c.Before?.Length > 32 || c.Written.Length > 32 || c.PreviousWritten?.Length > 32) ||
            record.Changes.Select(c => c.Name).Distinct().Count() != record.Changes.Count)
            throw new InvalidOperationException("Dữ liệu hoàn tác không hợp lệ; không ghi đè cấu hình.");
        return record;
    }
    public string Apply(int fps, bool lowestQuality)
    {
        if (fps is < 5 or > 360) throw new ArgumentOutOfRangeException(nameof(fps), "FPS yêu cầu phải từ 5 đến 360.");
        string original = ReadSettings(); var doc = Parse(original); var kept = ReadJournal().Changes;
        var edits = new List<(string Name, string Value)> { ("FramerateCap", fps.ToString(System.Globalization.CultureInfo.InvariantCulture)) };
        if (lowestQuality) { edits.Add(("GraphicsQualityLevel", "1")); edits.Add(("SavedQualityLevel", "1")); }
        foreach (var (name, value) in edits)
        {
            string type = Allowed[name]; string? before = Field(doc, name, type)?.InnerText;
            var old = kept.SingleOrDefault(c => c.Name == name);
            var change = new Change(type, name, old != null && (before == old.Written || (old.PreviousWritten != null && before == old.PreviousWritten)) ? old.Before : before, value, old?.Written);
            kept.RemoveAll(c => c.Name == name); kept.Add(change); Set(doc, name, type, value);
        }
        string backup = journalPath + ".backup-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Guid.NewGuid().ToString("N") + ".xml";
        AtomicWrite(backup, original);
        // Record undo before the settings write so a crash cannot lose the baseline.
        AtomicWrite(journalPath, JsonSerializer.Serialize(new Journal(1, kept)));
        if (ReadSettings() != original) throw new IOException("Roblox vừa thay cấu hình; chưa ghi đè. Đợi rồi thử lại.");
        AtomicWrite(settingsPath, doc.OuterXml);
        return $"Đã lưu FPS yêu cầu {fps}{(lowestQuality ? ", Quality 1" : "")}. Áp dụng khi Roblox mở lại, không đổi FPS client đang chạy. Bản sao: {backup}";
    }
    public void PrepareLaunch()
    {
        var profile = ReadJournal().Changes;
        var frame = profile.SingleOrDefault(change => change.Name == "FramerateCap");
        if (frame == null) return;
        if (!int.TryParse(frame.Written, out int fps) || fps is < 5 or > 360) throw new InvalidOperationException("FPS đã lưu không hợp lệ; chưa mở Roblox.");
        _ = Apply(fps, profile.Any(change => change.Name == "GraphicsQualityLevel" && change.Written == "1"));
    }
    public string Restore()
    {
        var record = ReadJournal();
        if (record.Changes.Count == 0) return "Chưa có cấu hình FPS/đồ họa của tool để hoàn tác.";
        string original = ReadSettings(); var doc = Parse(original); int restored = 0, changed = 0;
        foreach (var item in record.Changes)
        {
            string? now = Field(doc, item.Name, item.Type)?.InnerText;
            if (now != item.Written && (item.PreviousWritten == null || now != item.PreviousWritten)) { changed++; continue; }
            Set(doc, item.Name, item.Type, item.Before); restored++;
        }
        if (ReadSettings() != original) throw new IOException("Roblox vừa thay cấu hình; chưa hoàn tác. Đợi rồi thử lại.");
        AtomicWrite(settingsPath, doc.OuterXml); File.Delete(journalPath);
        return $"Đã hoàn tác {restored} mục; giữ nguyên {changed} mục đã được Roblox/bạn thay đổi. Có hiệu lực ở lần mở sau.";
    }
}
