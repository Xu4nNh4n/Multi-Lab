using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal enum BackgroundProtocol { F13, Space, ActiveSpace, MouseMove }
internal static class BackgroundMethods
{
    static readonly BackgroundProtocol[] choices = [BackgroundProtocol.F13, BackgroundProtocol.Space, BackgroundProtocol.MouseMove];
    public static BackgroundProtocol Pick(int selection, int client) => selection <= 0 ? choices[client % choices.Length] : choices[selection - 1];
}
internal readonly record struct BackgroundState(long Foreground, int CursorX, int CursorY, uint InputStamp, bool Interactive);
internal interface IBackgroundDesktop
{
    bool Valid(ClientWindowTarget target);
    BackgroundState State { get; }
    Size ClientSize(ClientWindowTarget target);
    bool Post(ClientWindowTarget target, uint message, long value, long data);
    Task Delay(int milliseconds, CancellationToken cancellation);
}
internal sealed record BackgroundResult(bool Queued, bool FocusChanged, BackgroundState Before, BackgroundState After, string Message);

internal sealed class BackgroundAfkPulse(IBackgroundDesktop desktop)
{
    public async Task<BackgroundResult> Run(ClientWindowTarget target, BackgroundProtocol protocol, CancellationToken cancellation)
    {
        var before = desktop.State;
        if (!before.Interactive || !desktop.Valid(target) || before.Foreground == target.Window.ToInt64())
            return new(false, false, before, before, "Chưa gửi: client/desktop không sẵn sàng hoặc game đang ở trước.");
        bool queued = true, keyDown = false, active = false;
        uint key = protocol == BackgroundProtocol.F13 ? 0x7Cu : 0x20u;
        uint scan = protocol == BackgroundProtocol.F13 ? 0x64u : 0x39u;
        long down = 1u | (scan << 16), up = unchecked((int)(0xC0000001u | (scan << 16)));
        bool Post(uint message, long value, long data)
        {
            if (!desktop.Valid(target)) throw new InvalidOperationException("Client đã đổi trong lúc thử.");
            bool result = desktop.Post(target, message, value, data); queued &= result; return result;
        }
        try
        {
            cancellation.ThrowIfCancellationRequested();
            if (protocol == BackgroundProtocol.ActiveSpace)
            {
                active = true;
                Post(0x1C, 1, 0); Post(0x86, 1, 0); Post(0x6, 1, 0); Post(0x7, 0, 0);
                await desktop.Delay(80, cancellation);
            }
            if (desktop.State.Foreground == target.Window.ToInt64()) throw new InvalidOperationException("Game đã lên trước; dừng cách thử này.");
            if (protocol == BackgroundProtocol.MouseMove)
            {
                var size = desktop.ClientSize(target);
                if (size.Width < 4 || size.Height < 4) throw new InvalidOperationException("Cửa sổ đang thu nhỏ hoặc chưa có vùng nội dung.");
                int x = size.Width / 2, y = size.Height / 2;
                Post(0x200, 0, (y << 16) | x);
                await desktop.Delay(80, cancellation);
                Post(0x200, 0, (y << 16) | Math.Min(size.Width - 1, x + 1));
            }
            else
            {
                keyDown = Post(0x100, key, down);
                await desktop.Delay(80, cancellation);
            }
        }
        catch (OperationCanceledException) { queued = false; }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { queued = false; }
        finally
        {
            if (desktop.Valid(target))
            {
                if (keyDown) queued &= desktop.Post(target, 0x101, key, up);
                if (active)
                {
                    desktop.Post(target, 0x8, 0, 0); desktop.Post(target, 0x6, 0, 0);
                    desktop.Post(target, 0x86, 0, 0); desktop.Post(target, 0x1C, 0, 0);
                }
            }
        }
        await desktop.Delay(250, CancellationToken.None);
        var after = desktop.State;
        bool changed = after.Foreground == target.Window.ToInt64() && after.Foreground != before.Foreground;
        return new(queued, changed, before, after, changed ? "Game đã lấy focus; đã dừng phép thử." : queued
            ? "Đã xếp thông điệp vào hàng đợi; chưa xác nhận game reset idle." : "Chưa gửi đủ thông điệp; không tự chuyển sang focus.");
    }
}
