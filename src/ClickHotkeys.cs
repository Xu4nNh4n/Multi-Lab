using System.Runtime.InteropServices;

namespace RobloxMultiLab;

internal sealed class ClickHotkeys(Action<int> onKey) : NativeWindow, IDisposable
{
    [DllImport("user32.dll", SetLastError = true)] static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint key);
    [DllImport("user32.dll")] static extern bool UnregisterHotKey(IntPtr window, int id);
    readonly HashSet<int> registered = [];
    internal bool Require(params int[] keys)
    {
        if (Handle == IntPtr.Zero) CreateHandle(new CreateParams { Parent = new IntPtr(-3), Caption = "MultiLabClickHotkeys" });
        var added = new List<int>();
        foreach (int key in keys)
        {
            if (registered.Contains(key)) continue;
            if (!RegisterHotKey(Handle, key, 0x4000, (uint)key))
            { foreach (int rollback in added) Remove(rollback); return false; }
            registered.Add(key); added.Add(key);
        }
        return true;
    }
    internal void Remove(params int[] keys)
    { foreach (int key in keys) if (registered.Remove(key)) UnregisterHotKey(Handle, key); }
    protected override void WndProc(ref Message m)
    { if (m.Msg == 0x0312) onKey(m.WParam.ToInt32()); base.WndProc(ref m); }
    public void Dispose() { Remove(registered.ToArray()); if (Handle != IntPtr.Zero) DestroyHandle(); }
}
