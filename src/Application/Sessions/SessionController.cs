namespace RobloxMultiLab;

internal sealed class SessionController : IDisposable
{
    readonly Func<GuardMode, IDisposable> acquire;
    readonly Func<IDisposable>? acquireLive;
    IDisposable? guard;
    public RunState State { get; private set; }
    public GuardMode Mode { get; private set; }
    public string Error { get; private set; } = "";

    public SessionController(Func<GuardMode, IDisposable> acquire, Func<IDisposable>? acquireLive = null)
    { this.acquire = acquire; this.acquireLive = acquireLive; }
    public void TryHoldLive()
    {
        if (State == RunState.Holding) return;
        Mode = GuardMode.MutexOnly; Error = "";
        try
        {
            guard = (acquireLive ?? throw new InvalidOperationException("Chưa có phương thức thử khi game đang chạy."))();
            State = RunState.Holding;
        }
        catch (Exception ex) { Error = ex.Message; State = RunState.Error; }
    }
    public void Arm(GuardMode mode)
    {
        if (State is RunState.Holding or RunState.Waiting) return;
        Mode = mode; Error = ""; State = RunState.Waiting;
    }
    internal void ArmDefault(int clients) { Arm(GuardMode.EventNameMutex); Tick(clients); }
    public void Tick(int clients)
    {
        if (State != RunState.Waiting || clients != 0) return;
        try { guard = acquire(Mode); State = RunState.Holding; }
        catch (Exception ex) { Error = ex.Message; State = RunState.Error; }
    }
    public void Stop()
    {
        guard?.Dispose(); guard = null; State = RunState.Off; Error = "";
    }
    // A release wakes Roblox waiters; ownership cannot be handed to another
    // process atomically while those waiters are present.
    internal bool MustKeepRunning(int clients) => State == RunState.Holding && clients > 0;
    internal bool TryStop(int clients)
    {
        if (MustKeepRunning(clients)) return false;
        Stop(); return true;
    }
    public void Dispose() => Stop();
}
