namespace RobloxMultiLab;

internal sealed record PerformancePreset(string Name, string Description, int Fps, int CpuPercent, bool Efficiency, bool LowestQuality, string Tradeoff, int WorkingSetMiB = 0)
{
    public ResourceLimitOptions Limits => new(CpuPercent, Efficiency, 0, WorkingSetMiB);
}

internal static class PerformancePresets
{
    public static readonly PerformancePreset[] All =
    [
        new("Ưu tiên RAM", "Trần RAM vật lý 200 MB, áp ngay cho client đang chạy.", 15, 10, true, true,
            "Windows giữ trần RAM vật lý 200 MB. Bộ nhớ cấp phát vẫn có thể lớn; game có thể giật khi phải nạp lại dữ liệu.", 200),
        new("Cân bằng", "Giữ tài nguyên cho công việc và các client khác.", 30, 20, true, true,
            "30 FPS cho lần mở sau; giới hạn CPU vừa phải cho tất cả client."),
        new("Ưu tiên mượt", "Ưu tiên phản hồi cho tất cả cửa sổ đang chơi.", 60, 0, false, false,
            "Không giới hạn CPU, tắt chế độ tiết kiệm. Giữ chất lượng đồ họa hiện tại; có thể dùng nhiều tài nguyên hơn.")
    ];
}
