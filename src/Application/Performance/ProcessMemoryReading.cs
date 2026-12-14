namespace RobloxMultiLab;

internal sealed record ProcessMemoryReading(double ResidentMiB, double? PrivateResidentMiB, double CommitMiB, uint PageFaults = 0);
