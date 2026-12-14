using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class DwmPreview : IDisposable
{
    [StructLayout(LayoutKind.Sequential)] struct Rect { public int Left, Top, Right, Bottom; }
    [StructLayout(LayoutKind.Sequential)] struct Props
    {
        public uint Flags; public Rect Destination, Source; public byte Opacity;
        [MarshalAs(UnmanagedType.Bool)] public bool Visible;
        [MarshalAs(UnmanagedType.Bool)] public bool ClientOnly;
    }
    [DllImport("dwmapi.dll")] static extern int DwmRegisterThumbnail(IntPtr destination, IntPtr source, out IntPtr thumbnail);
    [DllImport("dwmapi.dll")] static extern int DwmUpdateThumbnailProperties(IntPtr thumbnail, ref Props properties);
    [DllImport("dwmapi.dll")] static extern int DwmUnregisterThumbnail(IntPtr thumbnail);
    IntPtr handle;
    Rectangle lastArea;
    bool lastVisible, placed;
    public IntPtr Source { get; }
    public bool Registered => handle != IntPtr.Zero;
    public DwmPreview(IntPtr destination, IntPtr source)
    {
        Source = source;
        if (DwmRegisterThumbnail(destination, source, out handle) != 0) handle = IntPtr.Zero;
    }
    public void Place(Rectangle area, bool visible, Size source)
    {
        if (handle == IntPtr.Zero) return;
        if (source.Width > 0 && source.Height > 0 && area.Width > 0 && area.Height > 0)
        {
            double scale = Math.Min((double)area.Width / source.Width, (double)area.Height / source.Height);
            var fit = new Size((int)(source.Width * scale), (int)(source.Height * scale));
            area = new Rectangle(area.X + (area.Width - fit.Width) / 2, area.Y + (area.Height - fit.Height) / 2, fit.Width, fit.Height);
        }
        if (placed && lastArea == area && lastVisible == visible) return;
        var props = new Props { Flags = 1 | 4 | 8 | 16, Destination = new Rect { Left = area.Left, Top = area.Top, Right = area.Right, Bottom = area.Bottom }, Opacity = 255, Visible = visible, ClientOnly = true };
        if (DwmUpdateThumbnailProperties(handle, ref props) == 0) { lastArea = area; lastVisible = visible; placed = true; }
    }
    public void Dispose() { if (handle != IntPtr.Zero) DwmUnregisterThumbnail(handle); handle = IntPtr.Zero; }
}
