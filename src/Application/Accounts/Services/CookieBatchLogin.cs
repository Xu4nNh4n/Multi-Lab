namespace RobloxMultiLab;

internal sealed record BatchLoginProgress(int Completed, int Total, int Opened, int Failed, int Skipped, string Message);
internal static class CookieBatchLogin
{
    internal static async Task<BatchLoginProgress> Run(IReadOnlyList<CookieAccount> accounts,
        Func<Guid, CancellationToken, Task<(int Pid, string User)>> launch, Action<BatchLoginProgress> progress,
        CancellationToken token, Func<CancellationToken, Task>? pause = null, Action<IReadOnlyList<int>>? validateClients = null)
    {
        int completed = 0, opened = 0, failed = 0, skipped = 0;
        var snapshot = accounts.ToArray();
        var openedPids = new List<int>();
        var result = new BatchLoginProgress(0, snapshot.Length, 0, 0, 0, "Đang chuẩn bị đăng nhập…");
        foreach (var account in snapshot)
        {
            token.ThrowIfCancellationRequested(); string message;
            bool stop = false;
            if (account.Status != "ready") { skipped++; message = "Bỏ qua @" + account.Username + ": cần cập nhật cookie."; }
            else
            {
                try
                {
                    validateClients?.Invoke(openedPids);
                    var started = await launch(account.Id, token); openedPids.Add(started.Pid);
                    validateClients?.Invoke(openedPids);
                    opened++; message = "Đã theo dõi cửa sổ client @" + account.Username + "; đang chuẩn bị account kế tiếp.";
                }
                catch (AccountException ex)
                {
                    if (ex.Code == "COOKIE_ALREADY_RUNNING") skipped++; else failed++;
                    message = ex.Message;
                    stop = ex.Code is not ("COOKIE_EXPIRED" or "COOKIE_CHALLENGE" or "COOKIE_ACCOUNT_MISMATCH" or "COOKIE_UPDATE_REQUIRED" or "COOKIE_ALREADY_RUNNING");
                }
            }
            result = new(++completed, snapshot.Length, opened, failed, skipped, message); progress(result);
            if (stop) return result with { Message = message + " Đã dừng hàng đợi; không thử tiếp các account còn lại." };
            if (completed < snapshot.Length) await (pause ?? (ct => Task.Delay(1400, ct)))(token);
        }
        return result with { Message = $"Đã xử lý {completed}/{snapshot.Length} account · cửa sổ qua lần theo dõi ban đầu {opened} · bỏ qua {skipped} · lỗi {failed}. Chưa xác nhận đăng nhập hoặc vào game; hãy kiểm tra từng client." };
    }
}
