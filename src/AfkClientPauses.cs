namespace RobloxMultiLab;

// Pauses belong to a process lifetime, so a recycled PID never inherits them.
internal sealed class AfkClientPauses
{
    readonly Dictionary<(int Pid, long Start), string> paused = [];
    public bool IsPaused(ClientWindowTarget target) => paused.ContainsKey((target.Pid, target.StartTicks));
    public string? Reason(ClientWindowTarget target) => paused.GetValueOrDefault((target.Pid, target.StartTicks));
    public bool Pause(ClientWindowTarget target, string reason) => paused.TryAdd((target.Pid, target.StartTicks), reason);
    public bool Resume(ClientWindowTarget target) => paused.Remove((target.Pid, target.StartTicks));
    public void Keep(IEnumerable<(int Pid, long Start)> live)
    {
        var valid = live.ToHashSet();
        foreach (var key in paused.Keys.Where(k => !valid.Contains(k)).ToArray()) paused.Remove(key);
    }
}
