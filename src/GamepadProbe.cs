using System.Runtime.InteropServices;
using System.Security.Principal;

namespace RobloxMultiLab;

// Capability probe only. Never connects a controller or sends a report/button.
// Do not confuse successful device creation with Roblox accepting background input.
internal static class GamepadProbe
{
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("xboxgipsynthetic.dll", ExactSpelling = true)]
    static extern int SyntheticController_CreateController(uint kind, out IntPtr controller);
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("xboxgipsynthetic.dll", ExactSpelling = true)]
    static extern int SyntheticController_RemoveController(IntPtr controller);

    public static int Run(string report)
    {
        int? create = null, remove = null;
        IntPtr controller = IntPtr.Zero;
        string? error = null;
        var desktop = new WindowsBackgroundDesktop();
        var before = desktop.State;
        using var identity = WindowsIdentity.GetCurrent();
        bool elevated = new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
        try { create = SyntheticController_CreateController(0, out controller); }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or BadImageFormatException)
        { error = ex.GetType().Name; }
        finally
        {
            if (controller != IntPtr.Zero) remove = SyntheticController_RemoveController(controller);
        }
        var after = desktop.State;
        Directory.CreateDirectory(Path.GetDirectoryName(report)!);
        File.WriteAllText(report, System.Text.Json.JsonSerializer.Serialize(new
        {
            CapturedAt = DateTimeOffset.Now, Elevated = elevated,
            DllExists = File.Exists(Path.Combine(Environment.SystemDirectory, "xboxgipsynthetic.dll")),
            CreateHResult = create.HasValue ? $"0x{unchecked((uint)create.Value):X8}" : null,
            RemoveHResult = remove.HasValue ? $"0x{unchecked((uint)remove.Value):X8}" : null,
            Created = create == 0 && controller != IntPtr.Zero, Error = error,
            Connected = false, ReportsSent = 0, Before = before, After = after,
            Conclusion = "Capability probe only; no Roblox anti-AFK success established. No elevation, driver installation or security changes attempted."
        }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
        return create == 0 && controller != IntPtr.Zero ? 0 : 2;
    }
}
