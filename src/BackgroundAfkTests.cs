namespace RobloxMultiLab;

internal static class BackgroundAfkTests
{
    static readonly ClientWindowTarget Target = new(77, 1234, new IntPtr(77));
    sealed class Desktop : IBackgroundDesktop
    {
        public bool Live = true, Steal;
        public Action? OnDelay;
        public BackgroundState Current = new(11, 50, 60, 100, true);
        public BackgroundState State => Current;
        public readonly List<(uint Message, long Value, long Data)> Posts = [];
        public bool Valid(ClientWindowTarget target) => Live;
        public Size ClientSize(ClientWindowTarget target) => new(800, 599);
        public bool Post(ClientWindowTarget target, uint message, long value, long data)
        { Posts.Add((message, value, data)); if (Steal) Current = Current with { Foreground = 77 }; return true; }
        public Task Delay(int milliseconds, CancellationToken cancellation) { OnDelay?.Invoke(); cancellation.ThrowIfCancellationRequested(); return Task.CompletedTask; }
    }
    static void Check(bool value, string why) { if (!value) throw new InvalidOperationException(why); }
    public static readonly (string Name, Action Run)[] All =
    [
        ("Background keyboard posts a matching key-up without altering global input", Keyboard),
        ("Background mouse posts only client messages and preserves the system cursor", Mouse),
        ("Background trial refuses stale identity and the foreground game", Guard),
        ("Background trial detects a target that takes foreground", Stolen),
        ("Background trial cancellation still releases a posted key", Cancel),
        ("User-selectable background methods exclude activation after a live focus event", Choices)
    ];
    static BackgroundResult Run(Desktop desktop, BackgroundProtocol protocol) => new BackgroundAfkPulse(desktop).Run(Target, protocol, CancellationToken.None).GetAwaiter().GetResult();
    static void Keyboard()
    {
        var desktop = new Desktop(); var result = Run(desktop, BackgroundProtocol.F13);
        Check(result.Queued && !result.FocusChanged && result.Before == result.After, "global input changed");
        Check(desktop.Posts.Count == 2 && desktop.Posts[0].Message == 0x100 && desktop.Posts[1].Message == 0x101, "missing paired keyboard messages");
        Check(desktop.Posts.All(p => p.Value == 0x7C) && ((uint)desktop.Posts[1].Data & 0xC0000000) == 0xC0000000, "wrong keyboard release flags");
    }
    static void Mouse()
    {
        var desktop = new Desktop(); var result = Run(desktop, BackgroundProtocol.MouseMove);
        Check(result.Queued && result.Before == result.After && desktop.Posts.All(p => p.Message == 0x200), "mouse method affected the global cursor/input");
    }
    static void Guard()
    {
        var desktop = new Desktop { Live = false }; Check(!Run(desktop, BackgroundProtocol.Space).Queued && desktop.Posts.Count == 0, "stale target used");
        desktop = new Desktop { Current = new(77, 0, 0, 0, true) }; Check(!Run(desktop, BackgroundProtocol.Space).Queued && desktop.Posts.Count == 0, "foreground game treated as background");
    }
    static void Stolen()
    {
        var desktop = new Desktop { Steal = true }; var result = Run(desktop, BackgroundProtocol.ActiveSpace);
        Check(result.FocusChanged && !result.Queued && desktop.Posts.All(p => p.Message != 0x100), "input continued after the game took focus");
    }
    static void Cancel()
    {
        using var cancellation = new CancellationTokenSource();
        var desktop = new Desktop { OnDelay = cancellation.Cancel };
        var result = new BackgroundAfkPulse(desktop).Run(Target, BackgroundProtocol.Space, cancellation.Token).GetAwaiter().GetResult();
        Check(!result.Queued && desktop.Posts.Count == 2 && desktop.Posts[0].Message == 0x100 && desktop.Posts[1].Message == 0x101, "cancelled trial failed to release its posted key");
    }
    static void Choices()
    {
        for (int selection = 0; selection < 4; selection++)
        for (int client = 0; client < 16; client++)
            Check(BackgroundMethods.Pick(selection, client) != BackgroundProtocol.ActiveSpace, "unsafe activation method was offered again");
    }
}
