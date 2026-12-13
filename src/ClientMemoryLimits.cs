using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RobloxMultiLab;

// Limits resident working set, not allocated/committed game data. The kernel
// enforces the maximum; this does not run a periodic EmptyWorkingSet loop.
internal sealed class ClientMemoryLimits(Action<string>? log = null) : IDisposable
{
    internal readonly record struct Range(nuint Minimum, nuint Maximum, uint Flags)
    {
        internal bool Same(Range other) => Minimum == other.Minimum && Maximum == other.Maximum && (Flags & 5) == (other.Flags & 5);
        internal bool SameCeiling(Range other) => Maximum == other.Maximum && (Flags & 5) == (other.Flags & 5);
    }
    sealed class Entry(SafeProcessHandle handle, Range original) : IDisposable
    {
        internal readonly SafeProcessHandle Handle = handle;
        internal readonly Range Original = original;
        internal Range? Written;
        public void Dispose() => Handle.Dispose();
    }
    readonly Dictionary<(int Pid, long Start), Entry> entries = [];
    bool disposed;
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessWorkingSetSizeEx(SafeProcessHandle process, out nuint minimum, out nuint maximum, out uint flags);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessWorkingSetSizeEx(SafeProcessHandle process, nuint minimum, nuint maximum, uint flags);
    [DllImport("kernel32.dll")] static extern uint WaitForSingleObject(SafeProcessHandle process, uint timeout);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool K32EmptyWorkingSet(SafeProcessHandle process);
    static void Require(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    static Range Read(SafeProcessHandle handle)
    { Require(GetProcessWorkingSetSizeEx(handle, out var min, out var max, out var flags)); return new(min, max, flags); }
    static void Write(SafeProcessHandle handle, Range range)
    {
        // Disable flags explicitly when restoring a previous soft maximum.
        uint flags = ((range.Flags & 1) != 0 ? 1u : 2u) | ((range.Flags & 4) != 0 ? 4u : 8u);
        if (!SetProcessWorkingSetSizeEx(handle, range.Minimum, range.Maximum, flags))
        {
            int code = Marshal.GetLastWin32Error();
            throw new Win32Exception(code, $"Windows từ chối trần RAM (min={(ulong)range.Minimum}, max={(ulong)range.Maximum}, flags={flags}, code={code}).");
        }
        if (!Read(handle).Same(range)) throw new InvalidOperationException("Windows chưa xác nhận giới hạn RAM như yêu cầu.");
    }
    internal static void Validate(int mib)
    { if (mib != 0 && (mib is < 64 or > 4096)) throw new ArgumentOutOfRangeException(nameof(mib), "Mức RAM phải từ 64–4096 MB; 0 là bỏ giới hạn."); }
    internal string Apply(PerformanceRow row, int mib, bool fixture = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); Validate(mib);
        using var validation = ClientResourceLimits.Open(row, 0, fixture);
        if (mib == 0)
        {
            if (entries.ContainsKey((row.Pid, row.StartTicks))) return Restore(row, explicitRequest: true, unlimited: true);
            var current = Read(validation);
            if ((current.Flags & 4) != 0)
            {
                using var writable = ClientResourceLimits.Open(row, 0x0100, fixture);
                Write(writable, current with { Flags = current.Flags & 1 });
            }
            return $"PID {row.Pid}: Windows xác nhận không có trần RAM vật lý.";
        }
        var key = (row.Pid, row.StartTicks);
        if (!entries.TryGetValue(key, out var entry))
        {
            var handle = ClientResourceLimits.Open(row, 0x0100, fixture);
            try { entry = new(handle, Read(handle)); entries.Add(key, entry); }
            catch { handle.Dispose(); throw; }
        }
        var before = Read(entry.Handle); var last = entry.Written;
        nuint maximum = checked((nuint)mib * 1048576);
        try
        {
            Exception? refused = null;
            bool accepted = false;
            var minimums = new nuint[] { 128 * 1024, Math.Min((nuint)(32 * 1048576), maximum - 4096), Math.Min((nuint)(128 * 1048576), maximum - 4096), maximum - 4 * 1048576 }.Distinct();
            foreach (nuint minimum in minimums)
            {
                try { Write(entry.Handle, new(minimum, maximum, 4)); accepted = true; break; }
                catch (Win32Exception ex) when (ex.NativeErrorCode == 87)
                {
                    refused = ex;
                    if (!Read(entry.Handle).Same(before)) Write(entry.Handle, before);
                }
            }
            if (!accepted)
            {
                try
                {
                    // Some policies require changing the soft range first.
                    Write(entry.Handle, new(128 * 1024, maximum, 0));
                    Write(entry.Handle, new(128 * 1024, maximum, 4));
                    accepted = true;
                }
                catch (Win32Exception ex) { refused = ex; }
            }
            if (!accepted) throw refused ?? new InvalidOperationException("Windows chưa nhận trần RAM.");
            // Normally SetProcessWorkingSetSizeEx already trims to the new maximum.
            // Do at most one explicit trim if the first counter still exceeds it.
            if (ProcessMemoryMetrics.Read(row.Pid, row.StartTicks)?.ResidentMiB > mib + 4) Require(K32EmptyWorkingSet(entry.Handle));
            entry.Written = Read(entry.Handle);
        }
        catch (Exception failure)
        {
            try { Write(entry.Handle, before); entry.Written = last; }
            catch (Exception rollback) { throw new AggregateException("Áp trần RAM và hoàn tác đều có lỗi.", failure, rollback); }
            throw;
        }
        var actual = ProcessMemoryMetrics.Read(row.Pid, row.StartTicks);
        return $"PID {row.Pid}: Windows đã nhận trần RAM vật lý {mib} MB; đang dùng {actual?.ResidentMiB:0} MB tổng / {actual?.PrivateResidentMiB:0} MB riêng. Bộ nhớ cấp phát không bị cắt.";
    }
    static bool Release(Entry entry, bool explicitRequest, bool unlimited = false)
    {
        var current = Read(entry.Handle);
        if (entry.Written is not { } written) return true;
        if (current.SameCeiling(written) && (!unlimited || (entry.Original.Flags & 4) == 0))
        {
            try { Write(entry.Handle, entry.Original); return true; }
            catch (Win32Exception ex) when (ex.NativeErrorCode == 87)
            {
                // The game can grow its valid minimum after the baseline was
                // captured. Release the cap with that latest valid range.
            }
        }
        else if (!explicitRequest) return false;
        Write(entry.Handle, current with { Flags = current.Flags & 1 });
        return true;
    }
    internal string Restore(PerformanceRow row, bool explicitRequest = true, bool unlimited = false)
    {
        if (!entries.TryGetValue((row.Pid, row.StartTicks), out var entry) || entry.Written == null) return $"PID {row.Pid}: không có giới hạn RAM của tool.";
        if (WaitForSingleObject(entry.Handle, 0) == 258)
        {
            if (!Release(entry, explicitRequest, unlimited)) throw new InvalidOperationException("Giới hạn RAM đã đổi ngoài tool; hoàn tác tự động giữ nguyên thay đổi đó.");
        }
        entry.Written = null;
        return $"PID {row.Pid}: đã bỏ trần RAM vật lý ngay trên client đang chạy.";
    }
    internal Range Inspect(PerformanceRow row, bool fixture = false)
    { using var handle = ClientResourceLimits.Open(row, 0, fixture); return Read(handle); }
    internal static void WriteFixture(PerformanceRow row, Range range)
    { using var handle = ClientResourceLimits.Open(row, 0x0100, fixture: true); Write(handle, range); }
    internal void Prune()
    {
        foreach (var pair in entries.ToArray()) if (WaitForSingleObject(pair.Value.Handle, 0) != 258)
        { pair.Value.Dispose(); entries.Remove(pair.Key); }
    }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        foreach (var pair in entries)
        {
            try
            {
                if (pair.Value.Written != null && WaitForSingleObject(pair.Value.Handle, 0) == 258)
                    Release(pair.Value, explicitRequest: false);
            }
            catch (Exception ex) { log?.Invoke($"RAM_RESTORE_FAILED pid={pair.Key.Pid} type={ex.GetType().Name}"); }
            finally { pair.Value.Dispose(); }
        }
        entries.Clear();
    }
}
