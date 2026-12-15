namespace RobloxMultiLab;

internal readonly record struct ResourceLimitOptions(int CpuPercent, bool Efficiency, int LogicalCores, int WorkingSetMiB = 0)
{
    public void Validate()
    {
        MemoryBudgetPolicy.Validate(WorkingSetMiB);
        if (CpuPercent is < 0 or > 100 || LogicalCores is < 0 or > 64)
            throw new ArgumentOutOfRangeException(nameof(CpuPercent), "CPU phải từ 0–100%; 0 là bỏ giới hạn. Số luồng từ 0–64.");
    }
    internal string Describe(bool ecoUnknown = false) => $"CPU {(CpuPercent == 0 ? "tự do" : CpuPercent + "%")} · Eco {(ecoUnknown ? "bỏ qua · giữ nguyên" : Efficiency ? "bật" : "tắt")} · luồng {(LogicalCores == 0 ? "gốc" : LogicalCores.ToString())}" + (WorkingSetMiB > 0 ? $" · RAM vật lý {WorkingSetMiB} MB" : "");
    public override string ToString() => Describe();
}
