namespace RobloxMultiLab;

internal sealed record PerformanceRow(int Pid, long StartTicks, double ResidentMiB, double CommitMiB, int Width, int Height, double? PrivateResidentMiB = null, double? CpuPercent = null);
