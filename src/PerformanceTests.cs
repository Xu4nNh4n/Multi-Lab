using System.Xml;

namespace RobloxMultiLab;

internal static class PerformanceTests
{
    const string Xml = "<roblox><Item class='UserGameSettings'><Properties><token name='SavedQualityLevel'>5</token><int name='GraphicsQualityLevel'>3</int><token name='GraphicsOptimizationMode'>1</token><bool name='MaxQualityEnabled'>true</bool><int name='FramerateCap'>-1</int><float name='MasterVolume'>0.7</float><string name='Other'>unchanged</string></Properties></Item></roblox>";
    internal static (string Name, Action Run)[] All =>
    [
        ("Light profile changes only supported existing preference fields", Values),
        ("Unexpected preference schema is refused without modifying input", Schema),
        ("External XML entities are prohibited", Dtd),
        ("Read own process memory counters without mixing resident and commit", MemoryCounters),
        ("Memory query rejects a stale process start time", StaleMemoryIdentity)
    ];
    static void Check(bool ok, string text) { if (!ok) throw new Exception(text); }
    static void Values()
    {
        var doc = LightSettings.Transform(Xml);
        string? Value(string name) => doc.SelectSingleNode("//*[@name='" + name + "']")?.InnerText;
        Check(Value("SavedQualityLevel") == "1" && Value("GraphicsQualityLevel") == "1" && Value("GraphicsOptimizationMode") == "0", "graphics");
        Check(Value("MaxQualityEnabled") == "false" && Value("FramerateCap") == "30", "cap");
        Check(Value("MasterVolume") == "0.7" && Value("Other") == "unchanged", "unrelated preferences must survive");
        Check(Xml.Contains(">5</token>"), "input unchanged");
    }
    static void Schema()
    {
        bool failed = false;
        try { LightSettings.Transform(Xml.Replace("name='FramerateCap'", "name='UnknownCap'")); }
        catch (InvalidOperationException) { failed = true; }
        Check(failed, "must refuse schema without known target");
    }
    static void Dtd()
    {
        bool failed = false;
        try { LightSettings.Transform("<!DOCTYPE roblox [<!ENTITY x SYSTEM 'file:///missing'>]><roblox>&x;</roblox>"); }
        catch (XmlException) { failed = true; }
        Check(failed, "must not resolve external entities");
    }
    static void MemoryCounters()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        var memory = ProcessMemoryMetrics.Read(self.Id, self.StartTime.ToUniversalTime().Ticks);
        Check(memory != null && memory.ResidentMiB > 0 && memory.CommitMiB > 0, "live memory counters unavailable");
        if (memory!.PrivateResidentMiB is double own)
            Check(own >= 0 && own <= memory.ResidentMiB, "private resident must be a subset of total resident");
    }
    static void StaleMemoryIdentity()
    {
        using var self = System.Diagnostics.Process.GetCurrentProcess();
        Check(ProcessMemoryMetrics.Read(self.Id, self.StartTime.ToUniversalTime().Ticks + 1) == null, "stale PID identity reached memory query");
    }
}
