namespace RobloxMultiLab;

internal sealed record ClientWindowTarget(int Pid, long StartTicks, IntPtr Window, bool OwnFixture = false);
internal enum ClientWindowAction { Minimize, Restore, Focus }
