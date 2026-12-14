using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RobloxMultiLab;

internal readonly record struct AfkInput(uint Stamp, uint IdleMs, bool Interactive, bool Held);
internal sealed record AfkFocus(IntPtr Window, int Pid, long StartTicks);
internal enum AfkKey : ushort { Escape = 0x1B, F13 = 0x7C }
internal enum AfkProtocol { EscapeDouble, F13, EscapeDoublePreview5s, EscapeDoublePreview10s }
internal readonly record struct AfkKeyPress(uint Stamp, bool Interrupted, bool Released = true, string Diagnostic = "");
internal sealed record AfkResult(bool Sent, bool Interrupted, bool RestoreFailed, string Message,
    long ForegroundBefore = 0, long ForegroundAfter = 0, bool WasMinimized = false, int KeysSent = 0, bool NeedsReview = false, string Diagnostic = "");
internal interface IAfkDesktop
{
    AfkInput Input { get; }
    IntPtr Foreground { get; }
    AfkFocus? CaptureFocus();
    bool Valid(ClientWindowTarget target);
    bool Alive(AfkFocus target);
    bool Minimized(ClientWindowTarget target);
    Task Show(ClientWindowTarget target);
    Task Hide(ClientWindowTarget target);
    Task<bool> Focus(IntPtr window, Func<bool> allowed);
    Task<AfkKeyPress> Press(ClientWindowTarget target, AfkKey key, uint expectedInput, CancellationToken cancellation);
    Task Delay(int milliseconds, CancellationToken cancellation);
}

internal sealed class AntiAfkPulse(IAfkDesktop desktop)
{
    public const uint IdleThresholdMs = 30_000;
    uint? ownInputStamp;
    public async Task<AfkResult> Run(ClientWindowTarget target, CancellationToken cancellation, AfkProtocol protocol = AfkProtocol.EscapeDouble, Action<string>? progress = null)
    {
        var input = desktop.Input;
        if (!input.Interactive || input.Held || (input.IdleMs < IdleThresholdMs && input.Stamp != ownInputStamp))
            return new(false, true, false, "Chờ bạn rời chuột/bàn phím ít nhất 30 giây; máy phải mở khóa.");
        if (!desktop.Valid(target)) return new(false, false, false, "Client đã đổi hoặc không còn cửa sổ.");
        var previous = desktop.CaptureFocus();
        if (previous == null) return new(false, false, false, "Không xác định được cửa sổ để trả focus; chưa gửi phím.");
        uint expected = input.Stamp;
        bool sent = false, interrupted = false, restoreFailed = false, shown = false;
        int keysSent = 0;
        var diagnostics = new List<string>();
        bool wasMinimized = desktop.Minimized(target);
        string message = "Chưa gửi phím.";
        bool Quiet()
        {
            var next = desktop.Input;
            return next.Interactive && !next.Held && next.Stamp == expected;
        }
        bool Allowed() => !cancellation.IsCancellationRequested && Quiet() && desktop.Valid(target);
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (wasMinimized)
            {
                if (!Allowed()) throw new OperationCanceledException();
                await desktop.Show(target); shown = true;
                await desktop.Delay(300, cancellation);
            }
            if (!Allowed()) throw new OperationCanceledException();
            bool focused = await desktop.Focus(target.Window, Allowed);
            if (!focused) message = "Windows chưa cho chuyển focus; không gửi phím.";
            else
            {
                await desktop.Delay(120, cancellation);
                if (!Allowed() || desktop.Foreground != target.Window) throw new OperationCanceledException();
                int count = protocol == AfkProtocol.F13 ? 1 : 2;
                AfkKey key = protocol == AfkProtocol.F13 ? AfkKey.F13 : AfkKey.Escape;
                for (int i = 0; i < count; i++)
                {
                    if (!Allowed() || desktop.Foreground != target.Window) throw new OperationCanceledException();
                    var press = await desktop.Press(target, key, expected, cancellation);
                    diagnostics.Add($"key{i + 1}[{press.Diagnostic}]");
                    expected = press.Stamp; keysSent++;
                    ownInputStamp = press.Interrupted ? null : expected;
                    if (!press.Released) throw new InvalidOperationException("Windows chưa thả được phím; đã dừng anti-AFK.");
                    if (press.Interrupted) throw new OperationCanceledException();
                    if (i + 1 < count)
                    {
                        int gap = protocol switch { AfkProtocol.EscapeDoublePreview5s => 5000, AfkProtocol.EscapeDoublePreview10s => 10000, _ => 400 };
                        for (int remaining = gap; remaining > 0;)
                        {
                            if (!Allowed() || desktop.Foreground != target.Window) throw new OperationCanceledException();
                            progress?.Invoke($"Đã gửi ESC lần 1 · còn {remaining / 1000.0:0.#} giây tới ESC lần 2. Giữ máy rảnh.");
                            int step = Math.Min(1000, remaining);
                            await desktop.Delay(step, cancellation); remaining -= step;
                        }
                    }
                    else if (key == AfkKey.Escape) progress?.Invoke("Đã gửi ESC lần 2 · đang trả focus.");
                }
                sent = keysSent == count;
                await desktop.Delay(80, cancellation);
                if (!Quiet() || desktop.Foreground != target.Window) interrupted = true;
                message = protocol != AfkProtocol.F13
                    ? "Đã gửi ESC ×2; chưa xác nhận menu đóng hoặc chống AFK. Cần thử quá 20 phút."
                    : "Đã gửi F13; cần theo dõi game quá 20 phút để xác nhận chống AFK.";
            }
        }
        catch (OperationCanceledException) { interrupted = true; message = "Đã nhường thao tác cho bạn; dừng lượt này."; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { restoreFailed = true; message = "Chưa hoàn tất lượt gửi phím: " + ex.Message; }
        finally
        {
            // Human input wins: never pull focus away from a window the user just selected.
            if (!Quiet()) interrupted = true;
            if (!interrupted)
            {
                try
                {
                    IntPtr foreground = desktop.Foreground;
                    if (foreground == target.Window && previous.Window != target.Window)
                    {
                        if (!desktop.Alive(previous) || !await desktop.Focus(previous.Window, Quiet)) restoreFailed = true;
                    }
                    else if (foreground != previous.Window && foreground != target.Window)
                        interrupted = true;
                    if (!interrupted && !restoreFailed && shown && Quiet() && desktop.Valid(target)) await desktop.Hide(target);
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
                { restoreFailed = true; message = "Chưa khôi phục được cửa sổ sau lượt thử: " + ex.Message; }
            }
        }
        if (restoreFailed) message = "Chưa trả được focus/trạng thái cửa sổ. Anti-AFK đã tạm dừng để bạn kiểm tra.";
        else if (interrupted) message = "Bạn đã thao tác; không tự kéo focus hoặc thu cửa sổ lại.";
        bool review = protocol != AfkProtocol.F13 && keysSent == 1;
        if (review) message = "Chỉ gửi được ESC đầu tiên. Client đã tạm dừng riêng; kiểm tra và tự đóng menu trước khi Tiếp tục.";
        if (interrupted) ownInputStamp = null;
        return new(sent, interrupted, restoreFailed, message, previous.Window.ToInt64(), desktop.Foreground.ToInt64(), wasMinimized, keysSent, review, string.Join(';', diagnostics));
    }
}
