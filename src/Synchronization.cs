namespace RobloxMultiLab;

internal enum GuardMode { MutexOnly, MutexAndEvent, EventNameMutex }
internal enum RunState { Off, Waiting, Holding, Error }

// All creation/disposal happens on the owning UI thread. Never opens remote handles.
internal sealed class InstanceGuard : IDisposable
{
    Mutex? mutex;
    EventWaitHandle? signal;
    bool owned;
    readonly int owner = Environment.CurrentManagedThreadId;
    public string Source { get; private set; } = "Created";

    public static InstanceGuard AcquireAvailableMutex(string mutexName, int waitMilliseconds = 0)
    {
        var guard = new InstanceGuard();
        try
        {
            guard.mutex = new Mutex(false, mutexName, out bool created);
            guard.Source = created ? "Created" : "ExistingAvailable";
            try { guard.owned = guard.mutex.WaitOne(waitMilliseconds); }
            catch (AbandonedMutexException) { guard.owned = true; guard.Source = "ExistingAbandoned"; }
            if (!guard.owned) throw new InvalidOperationException("Mutex đang được luồng khác giữ. Không lấy quyền sở hữu, không đóng game và không tự thử lại.");
            return guard;
        }
        catch { guard.Dispose(); throw; }
    }

    public static InstanceGuard Acquire(GuardMode mode, string mutexName, string eventName)
    {
        var guard = new InstanceGuard();
        try
        {
            if (mode == GuardMode.EventNameMutex)
            {
                // Reserve the Event name with a Mutex, as in RoALT. No wait,
                // ownership transfer, signalling or remote-handle mutation.
                guard.mutex = new Mutex(false, eventName);
                guard.Source = "EventNameReserved";
                return guard;
            }
            if (mode == GuardMode.MutexAndEvent)
            {
                guard.signal = new EventWaitHandle(false, EventResetMode.ManualReset, eventName, out bool madeEvent);
                if (!madeEvent) throw new InvalidOperationException("Event đã có sẵn. Hãy đóng tool cũ sau khi kết thúc game.");
            }
            guard.mutex = new Mutex(true, mutexName, out bool madeMutex);
            guard.owned = madeMutex;
            if (!madeMutex) throw new InvalidOperationException("Mutex đã có sẵn. Chưa thể bật. Kiểm tra tool cũ hoặc client còn chạy.");
            return guard;
        }
        catch { guard.Dispose(); throw; }
    }

    public void Dispose()
    {
        if (Environment.CurrentManagedThreadId != owner)
            throw new InvalidOperationException("Phải giải phóng Mutex trên luồng tạo.");
        if (owned) { mutex!.ReleaseMutex(); owned = false; }
        mutex?.Dispose(); mutex = null;
        signal?.Dispose(); signal = null;
    }
}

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
