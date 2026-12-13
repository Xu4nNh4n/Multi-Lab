using System.Diagnostics;
using Microsoft.Win32;

namespace RobloxMultiLab;

internal static class NativeClientLogin
{
    static void RequireReady(int count, RunState state)
    {
        if (count != 0 && state != RunState.Holding)
            throw new AccountException("Đang có Roblox chạy nhưng tool chưa giữ Mutex. Chưa mở client khác để tránh thay thế game cũ. Muốn thử hai client native, cần tool giữ Mutex trước khi mở client đầu.", "NATIVE_LOGIN_CLIENT_RUNNING");
    }
    public static int Open(Func<RunState>? guardState = null, Action? beforeStart = null)
    {
        using var monitor = new ClientMonitor(_ => { });
        return OpenChecked(() => monitor.ScanRoblox().Count, FindInstalledPlayer, info =>
        {
            using var verifiedPlayer = PlayerTrust.RequireRoblox(info.FileName);
            using var process = Process.Start(info) ?? throw new AccountException("Không mở được Roblox.", "NATIVE_LOGIN_START_FAILED");
            return process.Id;
        }, guardState, beforeStart);
    }
    internal static int OpenChecked(Func<int> count, Func<string> findPlayer, Func<ProcessStartInfo, int> start, Func<RunState>? guardState = null, Action? beforeStart = null)
    {
        guardState ??= () => RunState.Off;
        bool hadGuard = guardState() == RunState.Holding;
        RequireReady(count(), guardState());
        string player = findPlayer();
        var info = new ProcessStartInfo(player) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(player)! };
        info.ArgumentList.Add("-app");
        // Fail closed if a client appeared while resolving the installation.
        if (hadGuard && guardState() != RunState.Holding)
            throw new AccountException("Mutex đã dừng trong lúc chuẩn bị mở ứng dụng. Chưa chạy Roblox.", "NATIVE_LOGIN_GUARD_CHANGED");
        RequireReady(count(), guardState());
        beforeStart?.Invoke();
        RequireReady(count(), guardState());
        if (hadGuard && guardState() != RunState.Holding)
            throw new AccountException("Mutex đã dừng trong lúc chuẩn bị cấu hình. Chưa chạy Roblox.", "NATIVE_LOGIN_GUARD_CHANGED");
        return start(info);
    }
    internal static string FindInstalledPlayer()
    {
        using var user = Registry.CurrentUser.OpenSubKey(@"Software\Classes\roblox-player\shell\open\command");
        using var merged = Registry.ClassesRoot.OpenSubKey(@"roblox-player\shell\open\command");
        string command = (user?.GetValue(null) ?? merged?.GetValue(null)) as string ?? "";
        int end = command.StartsWith('"') ? command.IndexOf('"', 1) : -1;
        string player = end > 1 ? Path.GetFullPath(command[1..end]) : "";
        string[] roots =
        [
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "Roblox", "Versions"),
            Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86), "Roblox", "Versions")
        ];
        string? parent = Path.GetDirectoryName(player);
        bool expected = parent != null && Path.GetFileName(player).Equals("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase) &&
            Path.GetFileName(parent).StartsWith("version-", StringComparison.OrdinalIgnoreCase) &&
            roots.Any(root => string.Equals(Path.GetDirectoryName(parent), root, StringComparison.OrdinalIgnoreCase));
        if (!expected || !File.Exists(player) || FileVersionInfo.GetVersionInfo(player).CompanyName != "Roblox Corporation")
            throw new AccountException("Chưa tìm được RobloxPlayerBeta.exe chính thức trong thư mục cài Roblox. Tool chưa chạy chương trình nào.", "NATIVE_LOGIN_PLAYER_NOT_FOUND");
        return player;
    }
}
