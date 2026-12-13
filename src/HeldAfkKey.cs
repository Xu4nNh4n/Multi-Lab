namespace RobloxMultiLab;

internal interface IAfkKeyboard
{
    AfkInput Input { get; }
    IntPtr Foreground { get; }
    uint Stamp { get; }
    bool Valid(ClientWindowTarget target);
    bool Send(AfkKey key, bool down, uint stamp);
    Task Delay(int milliseconds, CancellationToken cancellation);
}

// Hold a key long enough to be observed, always release it, and retain evidence
// of user input during the hold even though our own key-up updates last-input.
internal sealed class HeldAfkKey(IAfkKeyboard keyboard)
{
    internal async Task<AfkKeyPress> Run(ClientWindowTarget target, AfkKey key, uint expected, CancellationToken cancellation)
    {
        var input = keyboard.Input;
        if (!keyboard.Valid(target) || keyboard.Foreground != target.Window || input.Stamp != expected || !input.Interactive || input.Held)
            throw new InvalidOperationException("Trạng thái focus/bàn phím đã thay đổi trước khi gửi.");
        cancellation.ThrowIfCancellationRequested();
        uint downStamp = keyboard.Stamp, upStamp = downStamp;
        if (!keyboard.Send(key, true, downStamp)) throw new InvalidOperationException("Windows chưa gửi được phím xuống.");
        bool interrupted = false, released;
        string diagnostic = "cancelled";
        try
        {
            await keyboard.Delay(60, cancellation);
            var during = keyboard.Input;
            interrupted = during.Stamp != downStamp || during.Held || !during.Interactive || keyboard.Foreground != target.Window;
            diagnostic = $"down={downStamp},observed={during.Stamp},held={during.Held},interactive={during.Interactive},focus={keyboard.Foreground}";
        }
        catch (OperationCanceledException) { interrupted = true; }
        finally
        {
            upStamp = keyboard.Stamp;
            released = keyboard.Send(key, false, upStamp);
            if (!released) released = keyboard.Send(key, false, upStamp);
        }
        var after = keyboard.Input;
        // SendInput queues the key-up. GetLastInputInfo can still expose our
        // preceding key-down for a short time. Wait only for that exact known
        // event; a different stamp, human input or focus change still aborts.
        int settling = 0;
        while (!interrupted && released && after.Stamp == downStamp && after.Stamp != upStamp &&
            after.Interactive && !after.Held && keyboard.Foreground == target.Window && settling < 30)
        {
            await keyboard.Delay(5, CancellationToken.None);
            settling += 5; after = keyboard.Input;
        }
        return new(upStamp, interrupted || after.Stamp != upStamp || keyboard.Foreground != target.Window, released,
            $"{diagnostic},up={upStamp},after={after.Stamp},settleMs={settling},focusAfter={keyboard.Foreground}");
    }
}
