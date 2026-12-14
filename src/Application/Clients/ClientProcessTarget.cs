namespace RobloxMultiLab;

// Process identity is independent of its windows; Roblox may keep running in
// the tray or replace its Home window without changing this identity.
internal sealed record ClientProcessTarget(int Pid, long StartTicks);
