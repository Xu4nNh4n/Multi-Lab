namespace RobloxMultiLab;

internal static class EscAfkTests
{
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static ClientWindowTarget Target => AntiAfkTests.Target;
    internal static readonly (string Name, Action Run)[] All =
    [
        ("ESC trial sends exactly two Escape presses with a 400 ms gap and restores focus", Pair),
        ("User input between ESC presses pauses review without sending to the user's new window", HumanBetween),
        ("Cancellation after the first ESC reports a partial sequence instead of retrying blindly", CancelBetween),
        ("Client identity loss between ESC presses prevents the second Escape", StaleBetween),
        ("Held key is released on cancellation and user input during the hold remains visible", KeyCleanup),
        ("Failed key-up is retried and reported instead of claiming a complete press", KeyReleaseFailure),
        ("Delayed own key-up does not falsely interrupt ESC; unrelated input still wins", DelayedKeyUp),
        ("ESC menu preview waits five or ten seconds, reports progress and yields during the wait", LongPreview)
    ];
    static void Pair()
    {
        var desktop = new AntiAfkTests.Desktop(); int gaps = 0;
        desktop.DuringDelay = ms => { if (ms == 400) gaps++; };
        var result = new AntiAfkPulse(desktop).Run(Target, CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Sent && result.KeysSent == 2 && !result.NeedsReview && !result.Interrupted && gaps == 1, "Pair was not complete.");
        Check(desktop.Keys.SequenceEqual([AfkKey.Escape, AfkKey.Escape]) && desktop.Foreground == new IntPtr(11), "Wrong key or focus restoration.");
    }
    static void HumanBetween()
    {
        var desktop = new AntiAfkTests.Desktop();
        desktop.DuringDelay = ms => { if (ms == 400) { desktop.State = desktop.State with { Stamp = desktop.State.Stamp + 1 }; desktop.Foreground = new(999); } };
        var result = new AntiAfkPulse(desktop).Run(Target, CancellationToken.None).GetAwaiter().GetResult();
        Check(!result.Sent && result.Interrupted && result.NeedsReview && result.KeysSent == 1 && desktop.Sends == 1 && desktop.Foreground == new IntPtr(999), "Second ESC reached a human-selected window.");
        Check(!desktop.Calls.Contains("focus:11"), "Focus was pulled back after human input.");
    }
    static void CancelBetween()
    {
        using var cancellation = new CancellationTokenSource(); var desktop = new AntiAfkTests.Desktop();
        desktop.DuringDelay = ms => { if (ms == 400) cancellation.Cancel(); };
        var result = new AntiAfkPulse(desktop).Run(Target, cancellation.Token).GetAwaiter().GetResult();
        Check(!result.Sent && result.NeedsReview && result.KeysSent == 1 && desktop.Sends == 1, "Cancelled pair was reported complete.");
    }
    static void StaleBetween()
    {
        var desktop = new AntiAfkTests.Desktop(); desktop.DuringDelay = ms => { if (ms == 400) desktop.Live = false; };
        var result = new AntiAfkPulse(desktop).Run(Target, CancellationToken.None).GetAwaiter().GetResult();
        Check(!result.Sent && result.NeedsReview && desktop.Sends == 1, "Recycled client received the second ESC.");
    }
    sealed class Keyboard : IAfkKeyboard
    {
        public AfkInput State = new(10, 60000, true, false);
        public AfkInput Input => State;
        public IntPtr Foreground => Target.Window;
        public uint Stamp => State.Stamp + 1;
        public bool Valid(ClientWindowTarget target) => true;
        public bool FailUp, Human;
        public int Downs, Ups;
        public bool Send(AfkKey key, bool down, uint stamp)
        {
            if (down) Downs++; else { Ups++; if (FailUp) return false; }
            State = State with { Stamp = stamp }; return true;
        }
        public Task Delay(int milliseconds, CancellationToken cancellation)
        {
            if (Human) State = State with { Stamp = State.Stamp + 1 };
            cancellation.ThrowIfCancellationRequested(); return Task.CompletedTask;
        }
    }
    static void KeyCleanup()
    {
        var keyboard = new Keyboard { Human = true };
        var result = new HeldAfkKey(keyboard).Run(Target, AfkKey.Escape, 10, CancellationToken.None).GetAwaiter().GetResult();
        Check(result.Interrupted && result.Released && keyboard.Downs == 1 && keyboard.Ups == 1, "Own key-up hid human input during hold.");
        using var cancellation = new CancellationTokenSource();
        var cancelling = new CancellingKeyboard(cancellation);
        result = new HeldAfkKey(cancelling).Run(Target, AfkKey.Escape, 10, cancellation.Token).GetAwaiter().GetResult();
        Check(result.Interrupted && result.Released && cancelling.Ups == 1, "Cancellation left ESC held.");
    }
    sealed class CancellingKeyboard(CancellationTokenSource cancellation) : IAfkKeyboard
    {
        uint stamp = 10;
        public int Ups;
        public AfkInput Input => new(stamp, 60000, true, false);
        public IntPtr Foreground => Target.Window;
        public uint Stamp => stamp + 1;
        public bool Valid(ClientWindowTarget target) => true;
        public bool Send(AfkKey key, bool down, uint time) { stamp = time; if (!down) Ups++; return true; }
        public Task Delay(int milliseconds, CancellationToken token) { cancellation.Cancel(); token.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    static void KeyReleaseFailure()
    {
        var keyboard = new Keyboard { FailUp = true };
        var result = new HeldAfkKey(keyboard).Run(Target, AfkKey.Escape, 10, CancellationToken.None).GetAwaiter().GetResult();
        Check(!result.Released && keyboard.Downs == 1 && keyboard.Ups == 2, "Release failure was ignored.");
    }
    sealed class DelayedKeyboard(bool human) : IAfkKeyboard
    {
        uint stamp = 10, pending;
        public int Settles;
        public AfkInput Input => new(stamp, 60000, true, false);
        public IntPtr Foreground => Target.Window;
        public uint Stamp => stamp + 1;
        public bool Valid(ClientWindowTarget target) => true;
        public bool Send(AfkKey key, bool down, uint time)
        {
            if (down) stamp = time; else pending = time;
            return true;
        }
        public Task Delay(int milliseconds, CancellationToken token)
        {
            if (milliseconds == 5) { Settles++; stamp = human ? pending + 1 : pending; }
            return Task.CompletedTask;
        }
    }
    static void DelayedKeyUp()
    {
        var delayed = new DelayedKeyboard(false);
        var press = new HeldAfkKey(delayed).Run(Target, AfkKey.Escape, 10, CancellationToken.None).GetAwaiter().GetResult();
        Check(!press.Interrupted && press.Released && delayed.Settles == 1, "A queued own key-up was mistaken for human input.");
        var human = new DelayedKeyboard(true);
        press = new HeldAfkKey(human).Run(Target, AfkKey.Escape, 10, CancellationToken.None).GetAwaiter().GetResult();
        Check(press.Interrupted && press.Released && human.Settles == 1, "Unrelated input was ignored while waiting for own key-up.");
    }
    static void LongPreview()
    {
        foreach (var (protocol, seconds) in new[] { (AfkProtocol.EscapeDoublePreview5s, 5), (AfkProtocol.EscapeDoublePreview10s, 10) })
        {
            var desktop = new AntiAfkTests.Desktop(); int waited = 0;
            var progress = new List<string>();
            desktop.DuringDelay = ms => { if (ms == 1000) { Check(desktop.Sends == 1, "Second ESC sent before preview elapsed."); waited += ms; } };
            var result = new AntiAfkPulse(desktop).Run(Target, CancellationToken.None, protocol, progress.Add).GetAwaiter().GetResult();
            Check(result.Sent && result.KeysSent == 2 && waited == seconds * 1000 && progress.Count == seconds + 1, "Preview duration or progress was wrong.");
            desktop = new AntiAfkTests.Desktop();
            desktop.DuringDelay = ms => { if (ms == 1000) desktop.State = desktop.State with { Stamp = 999 }; };
            result = new AntiAfkPulse(desktop).Run(Target, CancellationToken.None, protocol).GetAwaiter().GetResult();
            Check(result.Interrupted && result.NeedsReview && desktop.Sends == 1, "Preview ignored human input.");
        }
    }
}
