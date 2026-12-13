using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed record ClientWindowTarget(int Pid, long StartTicks, IntPtr Window, bool OwnFixture = false);
internal enum ClientWindowAction { Minimize, Restore, Focus }

internal static class ClientWindows
{
    [DllImport("user32.dll")] static extern bool IsWindow(IntPtr window);
    [DllImport("user32.dll")] internal static extern bool IsIconic(IntPtr window);
    [DllImport("user32.dll")] static extern IntPtr GetWindow(IntPtr window, uint command);
    [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr window, out WindowSizing.Rect rect);
    [DllImport("user32.dll", SetLastError = true)] static extern bool ShowWindowAsync(IntPtr window, int command);
    [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32.dll")] internal static extern IntPtr GetForegroundWindow();

    public static ClientWindowTarget? Capture(PerformanceRow row)
    {
        IntPtr picked = IntPtr.Zero; long best = -1;
        Native.EnumWindows((window, _) =>
        {
            Native.GetWindowThreadProcessId(window, out int pid);
            if (pid != row.Pid || GetWindow(window, 4) != IntPtr.Zero || Native.GetWindowTextLength(window) == 0) return true;
            GetClientRect(window, out var rect);
            long score = (long)Math.Max(0, rect.Right) * Math.Max(0, rect.Bottom);
            if (Native.IsWindowVisible(window)) score += 1L << 40;
            if (score > best) { best = score; picked = window; }
            return true;
        }, IntPtr.Zero);
        return picked == IntPtr.Zero ? null : new(row.Pid, row.StartTicks, picked);
    }
    internal static void Validate(ClientWindowTarget target)
    {
        if (!IsWindow(target.Window)) throw new InvalidOperationException("Cửa sổ đã đóng. Hãy làm mới danh sách.");
        Native.GetWindowThreadProcessId(target.Window, out int owner);
        if (owner != target.Pid) throw new InvalidOperationException("Cửa sổ không còn thuộc client đã chọn.");
        using var process = Process.GetProcessById(target.Pid);
        bool expected = target.OwnFixture ? process.Id == Environment.ProcessId : process.ProcessName is "RobloxPlayerBeta" or "RobloxPlayer";
        if (!expected || process.StartTime.ToUniversalTime().Ticks != target.StartTicks)
            throw new InvalidOperationException("Phiên client đã thay đổi. Chưa gửi thao tác cửa sổ.");
    }
    public static async Task Apply(ClientWindowTarget target, ClientWindowAction action)
    {
        Validate(target);
        int command = action == ClientWindowAction.Minimize ? 7 : 4; // SHOWMINNOACTIVE / SHOWNOACTIVATE
        if (!ShowWindowAsync(target.Window, command)) throw new System.ComponentModel.Win32Exception();
        bool minimized = action == ClientWindowAction.Minimize;
        for (int i = 0; i < 20 && IsIconic(target.Window) != minimized; i++)
        {
            await Task.Delay(25); Validate(target);
        }
        if (IsIconic(target.Window) != minimized) throw new InvalidOperationException("Cửa sổ chưa đổi trạng thái. Bạn có thể thử lại sau.");
        if (!minimized) WindowSizing.ReapplyRequested(target);
        if (action == ClientWindowAction.Focus && !SetForegroundWindow(target.Window))
            throw new InvalidOperationException("Windows chưa cho đưa client lên trước. Cửa sổ đã được khôi phục.");
    }
    internal static ClientWindowTarget OwnedFixture(IntPtr window)
    {
        Native.GetWindowThreadProcessId(window, out int pid);
        if (pid != Environment.ProcessId) throw new InvalidOperationException("Fixture must belong to the test process.");
        using var process = Process.GetCurrentProcess();
        return new(pid, process.StartTime.ToUniversalTime().Ticks, window, true);
    }
}
