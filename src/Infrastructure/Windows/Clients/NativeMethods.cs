using System.Diagnostics;
using System.Runtime.InteropServices;

namespace RobloxMultiLab;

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
