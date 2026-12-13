using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed record ClientRow(int Pid, string Started, bool WindowVisible, string State);

internal sealed class ClientMonitor : IDisposable
{
    sealed class Entry : IDisposable
    {
        public required int Pid;
        public IntPtr Handle;
        public string Started = "Không đọc được";
        public void Dispose() { if (Handle != IntPtr.Zero) { Native.CloseHandle(Handle); Handle = IntPtr.Zero; } }
    }
    readonly Dictionary<int, Entry> entries = [];
    readonly Action<string> log;
    public ClientMonitor(Action<string> log) { this.log = log; }

    public List<ClientRow> ScanRoblox()
    {
        var ids = new HashSet<int>();
        foreach (string name in new[] { "RobloxPlayerBeta", "RobloxPlayer" })
        {
            foreach (var process in Process.GetProcessesByName(name))
            {
                using (process) ids.Add(process.Id);
            }
        }
        return Scan(ids);
    }
    // Also used with self-authored workers. Does not launch or modify these processes.
    public List<ClientRow> Scan(IEnumerable<int> source)
    {
        var ids = source.ToHashSet();
        foreach (var pair in entries.ToArray())
        {
            bool exited = pair.Value.Handle != IntPtr.Zero && Native.GetExitCodeProcess(pair.Value.Handle, out uint code) && code != 259;
            if (exited || !ids.Contains(pair.Key))
            {
                string exit = pair.Value.Handle != IntPtr.Zero && Native.GetExitCodeProcess(pair.Value.Handle, out uint value)
                    ? $"0x{value:X8}" : "không đọc được";
                log($"EXIT pid={pair.Key} code={exit}");
                pair.Value.Dispose(); entries.Remove(pair.Key);
            }
        }
        foreach (int pid in ids)
        {
            if (entries.ContainsKey(pid)) continue;
            var item = new Entry { Pid = pid, Handle = Native.OpenProcess(0x1000, false, pid) };
            if (item.Handle != IntPtr.Zero && Native.GetProcessTimes(item.Handle, out long time, out _, out _, out _))
                item.Started = DateTime.FromFileTimeUtc(time).ToLocalTime().ToString("HH:mm:ss");
            entries.Add(pid, item);
            log($"START pid={pid} query={item.Handle != IntPtr.Zero}");
        }
        var visible = new HashSet<int>();
        Native.EnumWindows((h, _) =>
        {
            Native.GetWindowThreadProcessId(h, out int pid);
            if (ids.Contains(pid) && Native.IsWindowVisible(h) && Native.GetWindowTextLength(h) > 0) visible.Add(pid);
            return true;
        }, IntPtr.Zero);
        return entries.Values.OrderBy(e => e.Pid).Select(e => new ClientRow(e.Pid, e.Started,
            visible.Contains(e.Pid), e.Handle == IntPtr.Zero ? "Không có quyền đọc trạng thái" : "Đang tồn tại")).ToList();
    }
    public void Dispose() { foreach (var entry in entries.Values) entry.Dispose(); entries.Clear(); }
}

internal static class Native
{
    internal delegate bool WindowCallback(IntPtr h, IntPtr data);
    [DllImport("kernel32.dll", SetLastError = true)] internal static extern IntPtr OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll")] internal static extern bool CloseHandle(IntPtr h);
    [DllImport("kernel32.dll")] internal static extern bool GetExitCodeProcess(IntPtr h, out uint code);
    [DllImport("kernel32.dll")] internal static extern bool GetProcessTimes(IntPtr h, out long created, out long exited, out long kernel, out long user);
    [DllImport("user32.dll")] internal static extern bool EnumWindows(WindowCallback callback, IntPtr data);
    [DllImport("user32.dll")] internal static extern uint GetWindowThreadProcessId(IntPtr h, out int pid);
    [DllImport("user32.dll")] internal static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32.dll", EntryPoint = "GetWindowTextLengthW")] internal static extern int GetWindowTextLength(IntPtr h);
}
