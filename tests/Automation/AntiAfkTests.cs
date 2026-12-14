namespace RobloxMultiLab;

internal static class AntiAfkTests
{
    internal static readonly ClientWindowTarget Target = new(77, 1234, new IntPtr(77));
    static void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
    internal sealed class Desktop : IAfkDesktop
    {
        public AfkInput State = new(10, 60000, true, false);
        public AfkInput Input => State;
        public IntPtr Foreground { get; set; } = new(11);
        public bool Live = true, Iconic, Refuse, RestoreRefused, UserAtFocus;
        public int Sends;
        public Action<int>? DuringDelay;
        public readonly List<AfkKey> Keys = [];
        public readonly List<string> Calls = [];
        public AfkFocus? CaptureFocus() => new(new IntPtr(11), 11, 11);
        public bool Valid(ClientWindowTarget target) => Live;
        public bool Alive(AfkFocus target) => true;
        public bool Minimized(ClientWindowTarget target) => Iconic;
        public Task Show(ClientWindowTarget target) { Calls.Add("show"); Iconic = false; return Task.CompletedTask; }
        public Task Hide(ClientWindowTarget target) { Calls.Add("hide"); Iconic = true; return Task.CompletedTask; }
        public Task<bool> Focus(IntPtr window, Func<bool> allowed)
        {
            Calls.Add("focus:" + window);
            if (!allowed() || Refuse || (RestoreRefused && window == new IntPtr(11))) return Task.FromResult(false);
            Foreground = window;
            if (UserAtFocus && window == Target.Window) { State = State with { Stamp = State.Stamp + 1, IdleMs = 0 }; Foreground = new(333); }
            return Task.FromResult(true);
        }
        public Task<AfkKeyPress> Press(ClientWindowTarget target, AfkKey key, uint expectedInput, CancellationToken cancellation)
        {
            Check(Foreground == target.Window && expectedInput == State.Stamp, "input reached wrong focus");
            cancellation.ThrowIfCancellationRequested();
            Sends++; Keys.Add(key); Calls.Add("send"); State = State with { Stamp = State.Stamp + 1, IdleMs = 0 }; return Task.FromResult(new AfkKeyPress(State.Stamp, false));
        }
        public Task Delay(int milliseconds, CancellationToken cancellation) { DuringDelay?.Invoke(milliseconds); cancellation.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    public static readonly (string Name, Action Run)[] All =
    [
        ("Anti-AFK refuses active input, held keys and a locked desktop", Busy),
        ("Anti-AFK sends only after focus and restores the previous foreground", Round),
        ("Anti-AFK restores then re-minimizes a minimized client", Minimized),
        ("Anti-AFK yields to human input without stealing focus back", HumanWins),
        ("Anti-AFK sends nothing when Windows refuses focus or identity is stale", Refused),
        ("Anti-AFK recognizes its own input across multiple selected clients", OwnInput),
        ("Anti-AFK reports failed focus restoration for the UI to stop", RestoreFailed),
        ("Anti-AFK cancellation before focus emits no input", Cancelled)
    ];
    static AfkResult Run(Desktop desktop) => new AntiAfkPulse(desktop).Run(Target, CancellationToken.None, AfkProtocol.F13).GetAwaiter().GetResult();
    static void Busy()
    {
        foreach (var state in new[] { new AfkInput(1, 0, true, false), new(1, 60000, true, true), new(1, 60000, false, false) })
        { var desktop = new Desktop { State = state }; var result = Run(desktop); Check(!result.Sent && desktop.Calls.Count == 0, "busy desktop was touched"); }
    }
    static void Round()
    {
        var desktop = new Desktop(); var result = Run(desktop);
        Check(result.Sent && !result.Interrupted && !result.RestoreFailed && desktop.Foreground == new IntPtr(11), "round did not restore focus");
        Check(desktop.Calls.SequenceEqual(["focus:77", "send", "focus:11"]), "unexpected input sequence");
    }
    static void Minimized()
    {
        var desktop = new Desktop { Iconic = true }; var result = Run(desktop);
        Check(result.Sent && desktop.Iconic && desktop.Foreground == new IntPtr(11), "minimized state was lost");
        Check(desktop.Calls.SequenceEqual(["show", "focus:77", "send", "focus:11", "hide"]), "wrong minimized order");
    }
    static void HumanWins()
    {
        var desktop = new Desktop { Iconic = true, UserAtFocus = true }; var result = Run(desktop);
        Check(!result.Sent && result.Interrupted && desktop.Sends == 0 && desktop.Foreground == new IntPtr(333), "human focus was overwritten");
        Check(!desktop.Calls.Contains("hide") && !desktop.Calls.Contains("focus:11"), "cleanup stole focus after user input");
    }
    static void Refused()
    {
        var desktop = new Desktop { Refuse = true, Iconic = true }; var result = Run(desktop);
        Check(!result.Sent && desktop.Sends == 0 && desktop.Iconic, "focus refusal sent a key or left the client shown");
        desktop = new Desktop { Live = false }; result = Run(desktop);
        Check(!result.Sent && desktop.Calls.Count == 0, "stale identity was used");
    }
    static void OwnInput()
    {
        var desktop = new Desktop(); var pulse = new AntiAfkPulse(desktop);
        Check(pulse.Run(Target, CancellationToken.None, AfkProtocol.F13).GetAwaiter().GetResult().Sent, "first send failed");
        Check(pulse.Run(Target, CancellationToken.None, AfkProtocol.F13).GetAwaiter().GetResult().Sent && desktop.Sends == 2, "own input blocked the second client");
        desktop.State = desktop.State with { Stamp = desktop.State.Stamp + 1, IdleMs = 0 };
        Check(!pulse.Run(Target, CancellationToken.None, AfkProtocol.F13).GetAwaiter().GetResult().Sent && desktop.Sends == 2, "new human input was treated as own input");
    }
    static void RestoreFailed()
    {
        var desktop = new Desktop { RestoreRefused = true, Iconic = true }; var result = Run(desktop);
        Check(result.Sent && result.RestoreFailed && !desktop.Calls.Contains("hide"), "failed restore must stop rather than hide the foreground");
    }
    static void Cancelled()
    {
        var desktop = new Desktop(); var result = new AntiAfkPulse(desktop).Run(Target, new CancellationToken(true)).GetAwaiter().GetResult();
        Check(!result.Sent && result.Interrupted && desktop.Calls.Count == 0, "cancelled pulse touched a window");
    }
}
