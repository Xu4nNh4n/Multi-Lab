using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;

namespace RobloxMultiLab;

internal sealed record ClickPoint(int X, int Y, int WaitMs);
internal enum ClickButton { Left, Right }
internal sealed record ClickPlan(ClickPoint[] Points, ClickButton Button, int Rounds)
{
    internal void Validate()
    {
        if (Points == null || Points.Length is < 1 or > 200 || Points.Any(p => p == null || p.WaitMs is < 50 or > 3600000 || Math.Abs((long)p.X) > 100000 || Math.Abs((long)p.Y) > 100000))
            throw new InvalidDataException("Cần 1–200 điểm; thời gian chờ mỗi điểm từ 50 đến 3.600.000 ms.");
        if (!Enum.IsDefined(Button) || Rounds is < 0 or > 100000) throw new InvalidDataException("Cấu hình nút chuột hoặc số vòng không hợp lệ.");
    }
}
internal interface IClickDesktop
{
    Rectangle[] Screens { get; }
    bool Ready { get; }
    Task Click(ClickPoint point, ClickButton button, CancellationToken token);
    Task Delay(int ms, CancellationToken token);
}
internal static class ClickSequence
{
    internal static async Task<long> Run(ClickPlan source, IClickDesktop desktop, CancellationToken token, Action<long, int>? progress = null)
    {
        source.Validate(); var plan = source with { Points = source.Points.ToArray() };
        var screens = desktop.Screens.OrderBy(r => r.X).ThenBy(r => r.Y).ToArray();
        if (plan.Points.Any(p => !screens.Any(r => r.Contains(p.X, p.Y)))) throw new InvalidDataException("Có điểm nằm ngoài màn hình hiện tại. Chọn lại điểm trước khi chạy.");
        long clicks = 0;
        for (long round = 0; plan.Rounds == 0 || round < plan.Rounds; round++)
            for (int i = 0; i < plan.Points.Length; i++)
            {
                token.ThrowIfCancellationRequested();
                if (!screens.SequenceEqual(desktop.Screens.OrderBy(r => r.X).ThenBy(r => r.Y))) throw new InvalidOperationException("Màn hình đã thay đổi. Đã dừng; chọn lại tọa độ.");
                if (!desktop.Ready) throw new InvalidOperationException("Màn hình bị khóa hoặc có phím/chuột đang giữ. Đã dừng Auto Click.");
                await desktop.Click(plan.Points[i], plan.Button, token);
                clicks++; progress?.Invoke(clicks, i);
                await desktop.Delay(plan.Points[i].WaitMs, token);
            }
        return clicks;
    }
}
internal interface IClickMouse
{
    bool Send(int x, int y, uint flags);
    Task Delay(int ms, CancellationToken token);
}
internal static class HeldMouseClick
{
    internal static Point Normalize(Point point, Rectangle desktop)
    {
        if (desktop.Width < 1 || desktop.Height < 1 || !desktop.Contains(point)) throw new InvalidDataException("Điểm nằm ngoài màn hình.");
        // Pixel centers, including negative-origin monitors; maps to the virtual desktop.
        return new((int)(((long)(point.X - desktop.Left) * 65536 + 32768) / desktop.Width),
            (int)(((long)(point.Y - desktop.Top) * 65536 + 32768) / desktop.Height));
    }
    internal static async Task Run(IClickMouse mouse, Point point, Rectangle desktop, ClickButton button, CancellationToken token)
    {
        token.ThrowIfCancellationRequested(); var p = Normalize(point, desktop);
        if (!mouse.Send(p.X, p.Y, 0xC001)) throw new InvalidOperationException("Windows chưa nhận lệnh di chuyển chuột.");
        await mouse.Delay(60, token); token.ThrowIfCancellationRequested();
        uint down = button == ClickButton.Left ? 2u : 8u, up = button == ClickButton.Left ? 4u : 16u;
        if (!mouse.Send(0, 0, down)) throw new InvalidOperationException("Windows chưa nhận phím chuột xuống.");
        try { await mouse.Delay(40, token); }
        finally
        {
            if (!mouse.Send(0, 0, up) && !mouse.Send(0, 0, up))
                throw new InvalidOperationException("Windows chưa thả được chuột. Đã dừng Auto Click.");
        }
    }
}
