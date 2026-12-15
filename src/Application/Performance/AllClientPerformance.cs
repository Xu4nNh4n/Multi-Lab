namespace RobloxMultiLab;

internal sealed record GlobalPerformanceProfile(string Name, ResourceLimitOptions Limits, int Fps, bool LowestQuality);
internal sealed record PerformanceBatch(int Attempted, int Applied, int Failed, string Message, int Restored = 0, int Warnings = 0);

// A profile is activated only by a user action. Opening the app merely previews
// a draft. Retrying a new client's transient failure is bounded and independent.
internal sealed class AllClientPerformance(
    Func<PerformanceRow, ResourceLimitOptions, string> apply,
    Action<int, bool> saveGraphics,
    Action<string> log,
    Func<long>? clock = null,
    Func<PerformanceRow, bool>? isMain = null,
    Func<PerformanceRow, string>? restoreMain = null,
    Func<PerformanceRow, bool>? hasWarning = null)
{
    sealed record Attempt(int Count, long RetryAt, bool Applied, bool Main);
    readonly Dictionary<(int Pid, long Start), Attempt> attempts = [];
    readonly Func<long> now = clock ?? (() => Environment.TickCount64);
    public GlobalPerformanceProfile? Active { get; private set; }
    public bool SecondaryOnly { get; private set; }
    public PerformanceBatch Activate(GlobalPerformanceProfile profile, IEnumerable<PerformanceRow> clients)
    {
        profile.Limits.Validate();
        if (profile.Fps is < 5 or > 360) throw new ArgumentOutOfRangeException(nameof(profile.Fps));
        // If saving the profile fails, keep the previous active profile and limits.
        saveGraphics(profile.Fps, profile.LowestQuality);
        Active = profile; SecondaryOnly = false; attempts.Clear();
        var batch = ApplyPending(clients.ToArray());
        string message = $"Cấu hình chung {profile.Name}: đã xử lý {batch.Applied}/{batch.Attempted} client, gồm MAIN; lỗi {batch.Failed}; cảnh báo {batch.Warnings}. Xem trạng thái CPU/Eco/RAM từng PID bên dưới. " +
            $"Đã lưu {profile.Fps} FPS cho lần mở mới. FPS client đang chạy chưa đổi; không tự khởi động lại game. " +
            (batch.Attempted == 0 ? "Đang chờ client mới. " : "Client mới trong phiên tool sẽ tự nhận CPU/Eco/RAM. ") + batch.Message;
        return batch with { Message = message };
    }
    public PerformanceBatch ActivateSecondary(GlobalPerformanceProfile profile, IEnumerable<PerformanceRow> clients)
    {
        profile.Limits.Validate();
        if (isMain == null || restoreMain == null) throw new InvalidOperationException("Chưa có bộ xử lý MAIN.");
        var live = clients.ToArray();
        Active = profile; SecondaryOnly = true; attempts.Clear();
        var batch = ApplyPending(live);
        string message = $"Client phụ · {profile.Name}: đã xử lý {batch.Applied} client phụ, trả {batch.Restored} MAIN về trạng thái ban đầu; lỗi {batch.Failed}; cảnh báo {batch.Warnings}. Xem trạng thái CPU/Eco/RAM từng PID bên dưới. " +
            "Client phụ mới tự nhận CPU/Eco/RAM; MAIN được bỏ qua. FPS đã lưu được giữ nguyên, không khởi động lại game. " +
            (!live.Any(row => isMain(row)) ? "Chưa có MAIN được đánh dấu trong các client hiện tại. Chọn đúng client và dùng Thao tác → Đặt MAIN. " : "") + batch.Message;
        return batch with { Message = message };
    }
    public PerformanceBatch? Refresh(IEnumerable<PerformanceRow> clients)
    {
        if (Active == null) return null;
        var live = clients.ToArray(); var keys = live.Select(row => (row.Pid, row.StartTicks)).ToHashSet();
        foreach (var key in attempts.Keys.Where(key => !keys.Contains(key)).ToArray()) attempts.Remove(key);
        if (!live.Any(row => Pending(row, now()))) return null;
        return ApplyPending(live);
    }
    bool Main(PerformanceRow row) => SecondaryOnly && isMain!(row);
    bool Pending(PerformanceRow row, long at) => !attempts.TryGetValue((row.Pid, row.StartTicks), out var previous) || previous.Main != Main(row) ||
        (!previous.Applied && previous.Count < 3 && at >= previous.RetryAt);
    PerformanceBatch ApplyPending(PerformanceRow[] clients)
    {
        var profile = Active ?? throw new InvalidOperationException("No global profile");
        int total = 0, applied = 0, failed = 0, restored = 0, warnings = 0; var messages = new List<string>();
        foreach (var row in clients.OrderByDescending(Main))
        {
            long at = now(); if (!Pending(row, at)) continue;
            total++; var key = (row.Pid, row.StartTicks); attempts.TryGetValue(key, out var previous);
            bool main = Main(row);
            int count = (previous != null && previous.Main == main ? previous.Count : 0) + 1;
            try
            {
                string line;
                if (main) { line = restoreMain!(row); restored++; }
                else { line = apply(row, profile.Limits); applied++; if (hasWarning?.Invoke(row) == true) warnings++; }
                attempts[key] = new(count, 0, true, main);
                log((main ? "SECONDARY_MAIN_RESTORED" : "GLOBAL_LIMIT_APPLIED") + " pid=" + row.Pid + " profile=" + profile.Name); messages.Add(line);
            }
            catch (Exception ex)
            {
                failed++; attempts[key] = new(count, at + 10000, false, main);
                log($"GLOBAL_LIMIT_FAILED pid={row.Pid} restoringMain={main} attempt={count} type={ex.GetType().Name}");
                messages.Add($"PID {row.Pid}: {(main ? "chưa trả MAIN về ban đầu" : "chưa áp được")} ({ex.Message})." + (count < 3 ? " Sẽ thử lại, tối đa 3 lượt." : " Đã dừng thử lại; bạn có thể áp lại thủ công."));
            }
        }
        return new(total, applied, failed, string.Join(Environment.NewLine, messages), restored, warnings);
    }
    public void Stop() { Active = null; SecondaryOnly = false; attempts.Clear(); }
}
