namespace RobloxMultiLab;

internal sealed record StartupProcess(int Pid, long Started, bool HasWindow);
internal sealed record StartupSnapshot(bool Installer, IReadOnlyList<StartupProcess> Clients);

internal static class ClientStartup
{
    internal static void RequirePreserved(StartupSnapshot snapshot, IReadOnlyList<StartupProcess> baseline)
    {
        if (snapshot.Installer)
            throw new AccountException("Roblox đã bật trình cập nhật. Hàng đợi dừng tại đây; tool không mở thêm hoặc tự khởi động lại client.", "COOKIE_INSTALLER_RUNNING");
        if (baseline.Any(p => !snapshot.Clients.Any(c => c.Pid == p.Pid && c.Started == p.Started)))
            throw new AccountException("Một client có trước vừa thoát hoặc đổi tiến trình trong lúc mở account. Đã dừng hàng đợi để bạn kiểm tra, không tự đăng nhập lại.", "COOKIE_EXISTING_CLIENT_EXITED");
    }
    // A window proves only that a client exists, not the account or in-game state.
    internal static async Task Wait(StartupProcess target, IReadOnlyList<StartupProcess> baseline,
        Func<StartupSnapshot> read, CancellationToken token, Func<CancellationToken, Task>? delay = null, Func<long>? clock = null)
    {
        clock ??= () => Environment.TickCount64;
        long began = clock(); long? windowSince = null;
        while (true)
        {
            token.ThrowIfCancellationRequested(); var snapshot = read(); long now = clock();
            RequirePreserved(snapshot, baseline);
            var current = snapshot.Clients.FirstOrDefault(p => p.Pid == target.Pid && p.Started == target.Started);
            if (current == null)
                throw new AccountException("Client vừa mở đã thoát hoặc được Roblox thay bằng tiến trình khác. Chưa xác nhận đăng nhập; đã dừng hàng đợi, không tự mở lại.", "COOKIE_CLIENT_EXITED");
            if (current.HasWindow) windowSince ??= now; else windowSince = null;
            if (now - began >= 20000 && windowSince.HasValue && now - windowSince.Value >= 10000) return;
            if (now - began >= 75000)
                throw new AccountException("Đã chờ 75 giây nhưng client chưa có cửa sổ ổn định. Đã dừng hàng đợi, giữ nguyên các tiến trình hiện tại để bạn kiểm tra.", "COOKIE_START_TIMEOUT");
            await (delay ?? (ct => Task.Delay(750, ct)))(token);
        }
    }
}
