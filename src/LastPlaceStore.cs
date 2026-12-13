using System.Globalization;

namespace RobloxMultiLab;

internal sealed class LastPlaceStore(string path)
{
    public string Load()
    {
        try
        {
            if (!File.Exists(path) || new FileInfo(path).Length > 32) return "";
            string value = File.ReadAllText(path).Trim();
            return long.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out long id) && id > 0
                ? id.ToString(CultureInfo.InvariantCulture) : "";
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { return ""; }
    }

    public void Save(long id)
    {
        if (id <= 0) throw new ArgumentOutOfRangeException(nameof(id));
        Directory.CreateDirectory(Path.GetDirectoryName(Path.GetFullPath(path))!);
        string temporary = path + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporary, id.ToString(CultureInfo.InvariantCulture));
            File.Move(temporary, path, true);
        }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
    }
}
