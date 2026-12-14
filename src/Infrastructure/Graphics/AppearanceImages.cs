using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal static class AppearanceImages
{
    [DllImport("user32.dll")] static extern bool DestroyIcon(IntPtr icon);
    internal static Bitmap DefaultLogo()
    {
        using var stream = typeof(AppearanceImages).Assembly.GetManifestResourceStream("RobloxMultiLab.Logo.png") ?? throw new InvalidOperationException("Missing embedded logo.");
        using var image = Image.FromStream(stream); return Square(image, 512, "contain");
    }
    internal static byte[] DefaultIcon()
    {
        using var stream = typeof(AppearanceImages).Assembly.GetManifestResourceStream("RobloxMultiLab.Logo.ico") ?? throw new InvalidOperationException("Missing embedded icon.");
        using var bytes = new MemoryStream(); stream.CopyTo(bytes); return bytes.ToArray();
    }
    internal static Bitmap DefaultWallpaper()
    {
        using var stream = typeof(AppearanceImages).Assembly.GetManifestResourceStream("RobloxMultiLab.Wallpaper.jpg") ?? throw new InvalidOperationException("Missing embedded wallpaper.");
        using var source = Image.FromStream(stream); double scale = Math.Min(1, 1600d / Math.Max(source.Width, source.Height));
        var bitmap = new Bitmap((int)(source.Width * scale), (int)(source.Height * scale)); using var g = Graphics.FromImage(bitmap); Quality(g); g.DrawImage(source, 0, 0, bitmap.Width, bitmap.Height); return bitmap;
    }
    internal static Bitmap Read(string file, int maximum)
    {
        var info = new FileInfo(file);
        if (!info.Exists || info.Length is 0 or > 20 * 1024 * 1024) throw new InvalidDataException("Chọn ảnh cục bộ không quá 20 MB.");
        using var stream = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.Read);
        try
        {
            using var source = Image.FromStream(stream, false, false);
            if (source.Width > 8192 || source.Height > 8192 || (long)source.Width * source.Height > 32_000_000 || source.Width < 1 || source.Height < 1)
                throw new InvalidDataException("Ảnh tối đa 8192 px mỗi cạnh và 32 megapixel.");
            Guid format = source.RawFormat.Guid;
            if (!new[] { ImageFormat.Png.Guid, ImageFormat.Jpeg.Guid, ImageFormat.Bmp.Guid, ImageFormat.Gif.Guid, ImageFormat.Icon.Guid }.Contains(format))
                throw new InvalidDataException("Hỗ trợ PNG, JPG, JPEG, BMP, GIF và ICO. GIF dùng khung hình đầu.");
            double scale = Math.Min(1, (double)maximum / Math.Max(source.Width, source.Height));
            var result = new Bitmap(Math.Max(1, (int)Math.Round(source.Width * scale)), Math.Max(1, (int)Math.Round(source.Height * scale)), PixelFormat.Format32bppArgb);
            using var graphics = Graphics.FromImage(result); Quality(graphics); graphics.DrawImage(source, 0, 0, result.Width, result.Height); return result;
        }
        catch (ArgumentException) { throw new InvalidDataException("File này không phải ảnh được hỗ trợ hoặc đã hỏng."); }
    }
    static void Quality(Graphics graphics)
    { graphics.InterpolationMode = InterpolationMode.HighQualityBicubic; graphics.PixelOffsetMode = PixelOffsetMode.HighQuality; graphics.CompositingQuality = CompositingQuality.HighQuality; }
    internal static void Draw(Graphics graphics, Image image, Rectangle area, string fit, float opacity = 1)
    {
        if (area.Width < 1 || area.Height < 1) return;
        Quality(graphics); RectangleF destination = area;
        if (fit != "stretch")
        {
            float scale = fit == "contain" ? Math.Min((float)area.Width / image.Width, (float)area.Height / image.Height) : Math.Max((float)area.Width / image.Width, (float)area.Height / image.Height);
            float w = image.Width * scale, h = image.Height * scale; destination = new(area.X + (area.Width - w) / 2, area.Y + (area.Height - h) / 2, w, h);
        }
        var state = graphics.Save(); graphics.SetClip(area, CombineMode.Intersect);
        using var attributes = new ImageAttributes(); var matrix = new ColorMatrix { Matrix33 = Math.Clamp(opacity, 0, 1) }; attributes.SetColorMatrix(matrix);
        graphics.DrawImage(image, Rectangle.Round(destination), 0, 0, image.Width, image.Height, GraphicsUnit.Pixel, attributes); graphics.Restore(state);
    }
    internal static Bitmap Square(Image source, int size, string fit)
    {
        var bitmap = new Bitmap(size, size, PixelFormat.Format32bppArgb); using var graphics = Graphics.FromImage(bitmap);
        Draw(graphics, source, new(0, 0, size, size), fit); return bitmap;
    }
    internal static Icon Icon(Image source, int size, string fit)
    {
        using var bitmap = Square(source, size, fit); IntPtr handle = bitmap.GetHicon();
        try { using var borrowed = System.Drawing.Icon.FromHandle(handle); return (Icon)borrowed.Clone(); }
        finally { DestroyIcon(handle); }
    }
    internal static void ExportIcon(Image source, string path, string fit)
    {
        int[] sizes = [16, 20, 24, 32, 40, 48, 64, 128, 256]; var frames = new List<byte[]>();
        foreach (int size in sizes)
        { using var bitmap = Square(source, size, fit); using var stream = new MemoryStream(); bitmap.Save(stream, ImageFormat.Png); frames.Add(stream.ToArray()); }
        using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None); using var writer = new BinaryWriter(output);
        writer.Write((ushort)0); writer.Write((ushort)1); writer.Write((ushort)sizes.Length); int offset = 6 + 16 * sizes.Length;
        for (int i = 0; i < sizes.Length; i++)
        { writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)(sizes[i] == 256 ? 0 : sizes[i])); writer.Write((byte)0); writer.Write((byte)0); writer.Write((ushort)1); writer.Write((ushort)32); writer.Write(frames[i].Length); writer.Write(offset); offset += frames[i].Length; }
        foreach (var frame in frames) writer.Write(frame);
    }
}
