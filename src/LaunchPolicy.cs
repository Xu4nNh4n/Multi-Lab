namespace RobloxMultiLab;

internal enum LaunchMode { TicketOnly, TicketWithMutex }

internal static class LaunchPolicy
{
    // This policy only reads state. It never creates, acquires or releases a guard.
    public static void Validate(LaunchMode mode, RunState state)
    {
        if (mode == LaunchMode.TicketOnly)
        {
            if (state != RunState.Off)
                throw new AccountException("Chế độ chỉ vé cần Dừng / hủy chờ ở giao diện chính trước. Game đang chạy được giữ nguyên.", "TICKET_ONLY_REQUIRES_OFF");
            return;
        }
        if (mode != LaunchMode.TicketWithMutex || state != RunState.Holding)
            throw new AccountException("Chế độ vé + Mutex cần trạng thái Đã giữ Mutex trước khi mở client.", "GUARD_NOT_READY");
    }
}
