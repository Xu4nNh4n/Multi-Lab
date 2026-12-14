using System.Diagnostics;

namespace RobloxMultiLab;

internal static class CookieTicketLaunch
{
    internal static void RequireReady(int clients, RunState state)
    {
        if (state is RunState.Waiting or RunState.Error || (clients != 0 && state != RunState.Holding))
            throw new AccountException("Đang có Roblox nhưng phiên nhiều cửa sổ chưa sẵn sàng. Bật phiên trước client đầu để tránh thay thế game đang chạy.", "COOKIE_GUARD_REQUIRED");
    }
    internal static string BuildUri(string ticket, long? place, string tracker, long time)
    {
        if (ticket.Length is < 8 or > 32768 || ticket.Any(c => c < '!' || c > '~') || tracker.Length is < 8 or > 32 || tracker.Any(c => !char.IsAsciiDigit(c)) || place is <= 0 || time <= 0)
            throw new AccountException("Thông tin mở Roblox không hợp lệ.", "COOKIE_LAUNCH_INVALID");
        string timestamp = time.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string tail = $"+browsertrackerid:{tracker}+robloxLocale:en_us+gameLocale:en_us+channel:+LaunchExp:InApp";
        string head = "+gameinfo:" + Uri.EscapeDataString(ticket) + "+launchtime:" + timestamp;
        if (place == null) return "roblox-player:1+launchmode:app" + head + tail;
        string id = place.Value.ToString(System.Globalization.CultureInfo.InvariantCulture);
        string target = $"https://www.roblox.com/Game/PlaceLauncher.ashx?request=RequestGame&browserTrackerId={tracker}&placeId={id}&isPlayTogetherGame=false&joinAttemptId={Guid.NewGuid():D}&joinAttemptOrigin=PlayButton";
        return "roblox-player:1+launchmode:play" + head + "+placelauncherurl:" + Uri.EscapeDataString(target) + tail;
    }
    internal static int Open(CookieLaunchGrant grant, long? place, Func<RunState> guard, Action? beforeStart = null, CancellationToken token = default, string? selectedPlayer = null)
    {
        using var monitor = new ClientMonitor(_ => { });
        return OpenChecked(grant, place, guard, () => monitor.ScanRoblox().Count, () => selectedPlayer ?? NativeClientLogin.FindInstalledPlayer(), info =>
        {
            using var trust = PlayerTrust.RequireRoblox(info.FileName);
            RobloxLaunchPreflight.RequireNoInstaller(RobloxLaunchPreflight.InstallerRunning());
            token.ThrowIfCancellationRequested();
            using var process = Process.Start(info) ?? throw new AccountException("Không khởi động được Roblox.", "COOKIE_START_FAILED"); return process.Id;
        }, beforeStart, token);
    }
    internal static int OpenChecked(CookieLaunchGrant grant, long? place, Func<RunState> guard, Func<int> count, Func<string> find, Func<ProcessStartInfo, int> start, Action? prepare = null, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        bool holding = guard() == RunState.Holding; RequireReady(count(), guard());
        string player = find(); prepare?.Invoke();
        if (holding && guard() != RunState.Holding) throw new AccountException("Phiên nhiều cửa sổ đã dừng. Chưa mở Roblox.", "COOKIE_GUARD_CHANGED");
        RequireReady(count(), guard());
        string tracker = Random.Shared.NextInt64(100000000000, 999999999999).ToString(System.Globalization.CultureInfo.InvariantCulture);
        var info = new ProcessStartInfo(player) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(player)! };
        info.ArgumentList.Add(BuildUri(grant.Ticket, place, tracker, DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()));
        token.ThrowIfCancellationRequested();
        return start(info);
    }
}
