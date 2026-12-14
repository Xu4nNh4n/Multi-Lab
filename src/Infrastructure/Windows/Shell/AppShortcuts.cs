using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal static class AppShortcuts
{
    internal const string AppId = "MultiLab.Roblox.Desktop";
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] static extern int SetCurrentProcessExplicitAppUserModelID(string appId);
    [DllImport("shell32.dll")] static extern void SHChangeNotify(uint change, uint flags, IntPtr item1, IntPtr item2);
    internal static void InitializeTaskbar() => SetCurrentProcessExplicitAppUserModelID(AppId);
    internal static string DesktopPath => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory), "Roblox Multi Lab.lnk");
    internal static int Install()
    {
        var store = AppearanceStore.Current(); var settings = store.LoadOrDefault(); Directory.CreateDirectory(store.ImagesPath);
        string path;
        if (settings.Image("app").File.Length == 0)
        { path = Path.Combine(store.ImagesPath, "default-app.ico"); File.WriteAllBytes(path, AppearanceImages.DefaultIcon()); }
        else
        {
            using var image = store.Read(settings.Image("app"), 512) ?? AppearanceImages.DefaultLogo();
            path = Path.Combine(store.ImagesPath, "icon-" + Guid.NewGuid().ToString("N") + ".ico"); AppearanceImages.ExportIcon(image, path, settings.Image("app").Fit);
        }
        Update(path, true); return 0;
    }
    internal static void Update(string icon, bool create)
    {
        UpdateOne(DesktopPath, icon, create);
        // Only our named shortcut, never any Roblox Player or unrelated link.
        string pinned = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Internet Explorer", "Quick Launch", "User Pinned", "TaskBar", "Roblox Multi Lab.lnk");
        UpdateOne(pinned, icon, false);
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero);
    }
    static void UpdateOne(string path, string icon, bool create)
    {
        if (!create && !File.Exists(path)) return;
        object? shell = null, link = null;
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell") ?? throw new InvalidOperationException("Chưa tạo được shortcut Windows.");
            shell = Activator.CreateInstance(type)!; dynamic automation = shell; link = automation.CreateShortcut(path); dynamic shortcut = link;
            string ownRoot = Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "..", "..")) + Path.DirectorySeparatorChar;
            if (File.Exists(path))
            {
                string previous = shortcut.TargetPath;
                if (!string.IsNullOrWhiteSpace(previous) && (!Path.GetFullPath(previous).StartsWith(ownRoot, StringComparison.OrdinalIgnoreCase) || Path.GetFileName(previous) != "RobloxMultiLab.exe"))
                    throw new IOException("Shortcut cùng tên đang trỏ sang ứng dụng khác. Chưa ghi đè.");
            }
            shortcut.TargetPath = Environment.ProcessPath!; shortcut.WorkingDirectory = AppContext.BaseDirectory;
            shortcut.Description = "Roblox Multi Lab"; shortcut.IconLocation = icon + ",0"; shortcut.Save();
        }
        finally { if (link != null && Marshal.IsComObject(link)) Marshal.FinalReleaseComObject(link); if (shell != null && Marshal.IsComObject(shell)) Marshal.FinalReleaseComObject(shell); }
    }
}
