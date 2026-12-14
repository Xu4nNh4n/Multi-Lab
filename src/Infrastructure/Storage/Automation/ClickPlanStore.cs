using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed class ClickPlanStore(string path)
{
    internal ClickPlan? Load()
    {
        if (!File.Exists(path)) return null;
        if (new FileInfo(path).Length > 100000) throw new InvalidDataException("Danh sách điểm quá lớn.");
        var plan = JsonSerializer.Deserialize<ClickPlan>(File.ReadAllText(path)) ?? throw new InvalidDataException("Danh sách điểm không hợp lệ.");
        plan.Validate(); return plan;
    }
    internal void Save(ClickPlan plan)
    {
        plan.Validate(); Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string tmp = path + ".tmp";
        File.WriteAllText(tmp, JsonSerializer.Serialize(plan, new JsonSerializerOptions { WriteIndented = true }));
        File.Move(tmp, path, true);
    }
}
