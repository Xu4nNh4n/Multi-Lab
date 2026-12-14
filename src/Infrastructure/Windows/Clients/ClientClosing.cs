using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using Microsoft.Win32.SafeHandles;

namespace RobloxMultiLab;

internal static class ClientClosing
{
    [DllImport("kernel32.dll", SetLastError = true, CharSet = CharSet.Unicode, ExactSpelling = true)]
    static extern bool QueryFullProcessImageNameW(SafeProcessHandle process, uint flags, StringBuilder path, ref int length);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool TerminateProcess(SafeProcessHandle process, uint code);
    [DllImport("kernel32.dll", SetLastError = true)]
    static extern uint WaitForSingleObject(SafeProcessHandle handle, uint milliseconds);
    static bool IsPlayer(string path) => Path.GetFileName(path).Equals("RobloxPlayerBeta.exe", StringComparison.OrdinalIgnoreCase) ||
        Path.GetFileName(path).Equals("RobloxPlayer.exe", StringComparison.OrdinalIgnoreCase);
    internal static Task<ClientCloseResult> Close(ClientProcessTarget target, CancellationToken token = default)
        => CloseChecked(target, IsPlayer, token);

    // Retain the same native handle from identity validation through termination
    // and exit observation. Never kill a process tree or re-resolve a recycled PID.
    // The image predicate is injected only by tests for self-authored workers.
    internal static async Task<ClientCloseResult> CloseChecked(ClientProcessTarget target, Func<string, bool> allowedImage, CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        if (target.Pid <= 0 || target.Pid == Environment.ProcessId || target.StartTicks <= 0)
            throw new InvalidOperationException("Đích kết thúc client không hợp lệ.");
        const uint access = 0x100000 | 0x1000 | 0x0001; // SYNCHRONIZE, QUERY_LIMITED_INFORMATION, TERMINATE
        using var handle = new SafeProcessHandle(Native.OpenProcess(access, false, target.Pid), true);
        if (handle.IsInvalid) throw new System.ComponentModel.Win32Exception(Marshal.GetLastWin32Error());
        var raw = handle.DangerousGetHandle();
        if (!Native.GetProcessTimes(raw, out long started, out _, out _, out _)) throw new System.ComponentModel.Win32Exception();
        if (DateTime.FromFileTimeUtc(started).Ticks != target.StartTicks)
            throw new InvalidOperationException("Client đã thay đổi. Chưa kết thúc tiến trình.");
        var image = new StringBuilder(32768); int length = image.Capacity;
        if (!QueryFullProcessImageNameW(handle, 0, image, ref length)) throw new System.ComponentModel.Win32Exception();
        if (!allowedImage(image.ToString())) throw new InvalidOperationException("Tiến trình không phải client Roblox được chọn.");
        token.ThrowIfCancellationRequested();
        if (WaitForSingleObject(handle, 0) != 0 && !TerminateProcess(handle, 1))
        {
            int error = Marshal.GetLastWin32Error();
            if (WaitForSingleObject(handle, 0) != 0) throw new System.ComponentModel.Win32Exception(error);
        }
        // Once termination is sent, finish observing it even if the queue is
        // subsequently cancelled. Cancellation still prevents the next target.
        for (int i = 0; i < 60 && WaitForSingleObject(handle, 0) == 258; i++) await Task.Delay(50);
        bool exited = WaitForSingleObject(handle, 0) == 0;
        return new(target.Pid, exited, exited);
    }
    internal static ClientProcessTarget[] Snapshot()
    {
        using var own = Process.GetCurrentProcess(); int session = own.SessionId;
        var targets = new List<ClientProcessTarget>();
        foreach (string name in new[] { "RobloxPlayerBeta", "RobloxPlayer" })
            foreach (var process in Process.GetProcessesByName(name))
                using (process)
                {
                    try { if (!process.HasExited && process.SessionId == session) targets.Add(new(process.Id, process.StartTime.ToUniversalTime().Ticks)); }
                    catch (InvalidOperationException) { }
                }
        return targets.Distinct().ToArray();
    }
}
