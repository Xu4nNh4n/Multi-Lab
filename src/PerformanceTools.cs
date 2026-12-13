using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Xml;

namespace RobloxMultiLab;

internal sealed record PerformanceRow(int Pid, long StartTicks, double ResidentMiB, double CommitMiB, int Width, int Height, double? PrivateResidentMiB = null, double? CpuPercent = null);

internal static class WindowSizing
{
    [StructLayout(LayoutKind.Sequential)] internal struct Rect { public int Left, Top, Right, Bottom; }
    [DllImport("user32.dll", SetLastError = true)] static extern bool GetClientRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll", SetLastError = true)] static extern bool GetWindowRect(IntPtr window, out Rect rect);
    [DllImport("user32.dll", EntryPoint = "GetWindowLongW")] static extern int GetWindowLong(IntPtr window, int index);
    [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32.dll", SetLastError = true)] static extern bool AdjustWindowRectExForDpi(ref Rect rect, uint style, bool menu, uint extended, uint dpi);
    [DllImport("user32.dll", SetLastError = true)] static extern bool SetWindowPos(IntPtr window, IntPtr after, int x, int y, int width, int height, uint flags);
    [DllImport("user32.dll")] static extern bool IsZoomed(IntPtr window);
    [StructLayout(LayoutKind.Sequential)] struct GuiInfo
    {
        public uint Size, Flags;
        public IntPtr Active, Focus, Capture, Menu, MoveSize, Caret;
        public Rect CaretRect;
    }
    [DllImport("user32.dll")] static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    static readonly Dictionary<(int Pid, long Start), Rect> original = [];
    static readonly Dictionary<(int Pid, long Start), Size> requested = [];
    static readonly Dictionary<(int Pid, long Start), Queue<long>> corrections = [];

    public static List<PerformanceRow> Scan()
    {
        var rows = new List<PerformanceRow>();
        foreach (string name in new[] { "RobloxPlayerBeta", "RobloxPlayer" })
        foreach (var p in Process.GetProcessesByName(name))
        {
            using (p)
            {
                try
                {
                    var h = p.MainWindowHandle;
                    GetClientRect(h, out var r);
                    long start = p.StartTime.ToUniversalTime().Ticks;
                    var memory = ProcessMemoryMetrics.Read(p.Id, start);
                    rows.Add(new(p.Id, start, memory?.ResidentMiB ?? p.WorkingSet64 / 1048576d,
                        memory?.CommitMiB ?? p.PrivateMemorySize64 / 1048576d, r.Right - r.Left, r.Bottom - r.Top, memory?.PrivateResidentMiB));
                }
                catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception) { }
            }
        }
        return rows.OrderBy(r => r.Pid).ToList();
    }
    static Process Target(PerformanceRow row)
    {
        var process = Process.GetProcessById(row.Pid);
        if (process.ProcessName is not ("RobloxPlayerBeta" or "RobloxPlayer") ||
            process.StartTime.ToUniversalTime().Ticks != row.StartTicks || process.MainWindowHandle == IntPtr.Zero)
        { process.Dispose(); throw new InvalidOperationException("Client đã thay đổi hoặc không còn cửa sổ."); }
        Native.GetWindowThreadProcessId(process.MainWindowHandle, out int pid);
        if (pid != row.Pid) { process.Dispose(); throw new InvalidOperationException("Cửa sổ không khớp client."); }
        return process;
    }
    public static string Resize(PerformanceRow row, int width, int height)
    {
        if (width < 240 || height < 160 || width > 1920 || height > 1080) throw new ArgumentOutOfRangeException(nameof(width));
        using var process = Target(row);
        IntPtr h = process.MainWindowHandle;
        if (ClientWindows.IsIconic(h)) throw new InvalidOperationException("Hãy hiện cửa sổ từ taskbar trước khi đổi kích thước.");
        if (!GetWindowRect(h, out var saved)) throw new System.ComponentModel.Win32Exception();
        original.TryAdd((row.Pid, row.StartTicks), saved);
        var rect = new Rect { Right = width, Bottom = height };
        if (!AdjustWindowRectExForDpi(ref rect, (uint)GetWindowLong(h, -16), false,
            (uint)GetWindowLong(h, -20), GetDpiForWindow(h))) throw new System.ComponentModel.Win32Exception();
        // Ordinary window resize. No style patch, process memory changes, mouse move or activation.
        if (!SetWindowPos(h, IntPtr.Zero, 0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top, 0x0002 | 0x0004 | 0x0010))
            throw new System.ComponentModel.Win32Exception();
        GetClientRect(h, out var actual);
        if (actual.Right - actual.Left > width || actual.Bottom - actual.Top > height)
        {
            // Windows supports suppressing the pre-resize notification. The
            // renderer still receives the final size notification. No hook is installed.
            const uint NoSendChanging = 0x0400;
            if (!SetWindowPos(h, IntPtr.Zero, 0, 0, rect.Right - rect.Left, rect.Bottom - rect.Top,
                0x0002 | 0x0004 | 0x0010 | NoSendChanging)) throw new System.ComponentModel.Win32Exception();
            GetClientRect(h, out actual);
        }
        requested[(row.Pid, row.StartTicks)] = new Size(width, height);
        return $"PID {row.Pid}: đang giữ {width}×{height}, thực tế {actual.Right - actual.Left}×{actual.Bottom - actual.Top}.";
    }
    public static string Restore(PerformanceRow row)
    {
        using var process = Target(row);
        StopHolding(row);
        if (!original.TryGetValue((row.Pid, row.StartTicks), out var rect)) return $"PID {row.Pid}: chưa có kích thước gốc trong phiên tool này.";
        if (!SetWindowPos(process.MainWindowHandle, IntPtr.Zero, rect.Left, rect.Top, rect.Right - rect.Left,
            rect.Bottom - rect.Top, 0x0002 | 0x0004 | 0x0010)) throw new System.ComponentModel.Win32Exception();
        return $"Đã khôi phục cửa sổ PID {row.Pid}.";
    }
    internal static bool IsHolding(PerformanceRow row) => requested.ContainsKey((row.Pid, row.StartTicks));
    internal static void StopHolding(PerformanceRow row)
    {
        requested.Remove((row.Pid, row.StartTicks)); corrections.Remove((row.Pid, row.StartTicks));
    }
    internal static void MaintainRequested(Action<string> log)
    {
        foreach (var (key, size) in requested.ToArray())
        {
            var row = new PerformanceRow(key.Pid, key.Start, 0, 0, 0, 0);
            try
            {
                using var process = Target(row);
                IntPtr window = process.MainWindowHandle;
                if (ClientWindows.IsIconic(window) || IsZoomed(window)) continue;
                uint thread = Native.GetWindowThreadProcessId(window, out _);
                var gui = new GuiInfo { Size = (uint)Marshal.SizeOf<GuiInfo>() };
                // Let the user finish moving/resizing before correcting Roblox's snap.
                if (!GetGUIThreadInfo(thread, ref gui) || (gui.Flags & 2) != 0) continue;
                if (!GetClientRect(window, out var rect)) throw new System.ComponentModel.Win32Exception();
                if (rect.Right == size.Width && rect.Bottom == size.Height) continue;
                long now = Environment.TickCount64;
                if (!corrections.TryGetValue(key, out var recent)) corrections.Add(key, recent = new());
                while (recent.TryPeek(out long at) && now - at > 10000) recent.Dequeue();
                if (recent.Count >= 6) throw new InvalidOperationException("Roblox liên tục đổi kích thước; đã bỏ giữ để tránh giật cửa sổ.");
                recent.Enqueue(now);
                long foreground = ClientWindows.GetForegroundWindow().ToInt64();
                string result = Resize(row, size.Width, size.Height);
                if (!GetClientRect(window, out var after) || after.Right != size.Width || after.Bottom != size.Height)
                    throw new InvalidOperationException("Client không giữ được kích thước yêu cầu.");
                log($"SIZE_KEEP pid={key.Pid} before={rect.Right}x{rect.Bottom} after={after.Right}x{after.Bottom} foregroundBefore={foreground} foregroundAfter={ClientWindows.GetForegroundWindow().ToInt64()} result={result}");
            }
            catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
            { StopHolding(row); log($"SIZE_KEEP_STOP pid={key.Pid} reason={ex.Message}"); }
        }
    }
    internal static void ReapplyRequested(ClientWindowTarget target)
    {
        if (target.OwnFixture || !requested.TryGetValue((target.Pid, target.StartTicks), out var size)) return;
        Resize(new PerformanceRow(target.Pid, target.StartTicks, 0, 0, 0, 0), size.Width, size.Height);
    }
}

internal static class LightSettings
{
    internal static XmlDocument Transform(string xml)
    {
        var document = new XmlDocument { XmlResolver = null };
        using var reader = XmlReader.Create(new StringReader(xml), new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null });
        document.Load(reader);
        var properties = document.SelectSingleNode("/roblox/Item[@class='UserGameSettings']/Properties")
            ?? throw new InvalidOperationException("Không nhận ra định dạng UserGameSettings. Chưa sửa file.");
        var changes = new (string Type, string Name, string Value)[]
        {
            ("token", "SavedQualityLevel", "1"), ("int", "GraphicsQualityLevel", "1"),
            ("token", "GraphicsOptimizationMode", "0"), ("bool", "MaxQualityEnabled", "false"),
            ("int", "FramerateCap", "30")
        };
        foreach (var change in changes)
        {
            var matches = properties.SelectNodes($"*[@name='{change.Name}']")!;
            if (matches.Count != 1 || matches[0]!.LocalName != change.Type)
                throw new InvalidOperationException("Thiếu hoặc sai kiểu thiết lập " + change.Name + ". Chưa sửa file.");
            matches[0]!.InnerText = change.Value;
        }
        return document;
    }
    public static string Apply()
    {
        string path = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Roblox", "GlobalBasicSettings_13.xml");
        var changed = Transform(File.ReadAllText(path));
        string directory = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp", "SettingsBackups");
        Directory.CreateDirectory(directory);
        string backup = Path.Combine(directory, "GlobalBasicSettings-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + ".xml");
        File.Copy(path, backup, false);
        string temporary = path + ".multilab.tmp";
        try { changed.Save(temporary); File.Move(temporary, path, true); }
        finally { if (File.Exists(temporary)) File.Delete(temporary); }
        return backup;
    }
}
