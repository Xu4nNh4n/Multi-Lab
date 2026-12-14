using System.Diagnostics;

namespace RobloxMultiLab;

internal static class WindowsStartupProbe
{
    internal static StartupSnapshot Capture()
    {
        var rows = new List<StartupProcess>();
        foreach (string name in new[] { "RobloxPlayerBeta", "RobloxPlayer" })
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    try
                    {
                        if (!process.HasExited) rows.Add(new(process.Id, process.StartTime.ToUniversalTime().Ticks, process.MainWindowHandle != IntPtr.Zero));
                    }
                    catch (InvalidOperationException) { }
                    catch (System.ComponentModel.Win32Exception)
                    { throw new AccountException("Không đọc được trạng thái một client Roblox. Chưa mở tiếp account để tránh thay thế game đang chạy.", "COOKIE_START_SCAN_FAILED"); }
                }
        return new(RobloxLaunchPreflight.InstallerRunning(), rows);
    }
}
