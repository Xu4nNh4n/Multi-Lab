using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace RobloxMultiLab;

// Scheduling APIs only: no process memory writes, suspension, injection or kill-on-close.
internal sealed class ClientResourceLimits(Action<string>? log = null,
    Func<SafeProcessHandle, ClientResourceLimits.PowerQuery>? powerReader = null) : IDisposable
{
    readonly Dictionary<(int Pid, long Start), Entry> entries = [];
    readonly HashSet<(int Pid, long Start)> protectedClients = [];
    readonly ClientMemoryLimits memory = new(log);
    bool disposed;
    internal sealed class JobHandle : SafeHandleZeroOrMinusOneIsInvalid
    {
        public JobHandle() : base(true) { }
        protected override bool ReleaseHandle() => CloseHandle(handle);
    }
    [StructLayout(LayoutKind.Sequential)] internal struct CpuRate { public uint Flags, Rate; }
    [StructLayout(LayoutKind.Sequential)] internal struct Power { public uint Version, Control, State; }
    internal readonly record struct PowerQuery(Power Value, bool Known, int Error);
    internal readonly record struct Snapshot(uint Priority, nuint Affinity, Power Power, bool PowerKnown, int PowerError = 0);
    sealed class Entry(SafeProcessHandle process, Snapshot original, nuint system) : IDisposable
    {
        public SafeProcessHandle Process { get; } = process;
        public Snapshot Original { get; } = original;
        public nuint SystemMask { get; } = system;
        public JobHandle? Job;
        public ResourceLimitOptions Options;
        public bool GlobalOverride;
        public bool EcoSkipped;
        public void Dispose() { Job?.Dispose(); Process.Dispose(); }
    }
    const uint Query = 0x1000, SetInfo = 0x0200, SetQuota = 0x0100, Terminate = 1, Synchronize = 0x100000;
    [DefaultDllImportSearchPaths(DllImportSearchPath.System32)]
    [DllImport("kernel32.dll", SetLastError = true)] static extern SafeProcessHandle OpenProcess(uint access, bool inherit, int pid);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessTimes(SafeProcessHandle process, out long created, out long exited, out long kernel, out long user);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint WaitForSingleObject(SafeProcessHandle process, uint timeout);
    [DllImport("kernel32.dll", SetLastError = true)] static extern uint GetPriorityClass(SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetPriorityClass(SafeProcessHandle process, uint priority);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessAffinityMask(SafeProcessHandle process, out nuint own, out nuint system);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessAffinityMask(SafeProcessHandle process, nuint mask);
    [DllImport("kernel32.dll")] static extern ushort GetActiveProcessorGroupCount();
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool GetProcessInformation(SafeProcessHandle process, int infoClass, ref Power value, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetProcessInformation(SafeProcessHandle process, int infoClass, ref Power value, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern JobHandle CreateJobObjectW(IntPtr security, IntPtr name);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool AssignProcessToJobObject(JobHandle job, SafeProcessHandle process);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool SetInformationJobObject(JobHandle job, int infoClass, ref CpuRate value, uint length);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool QueryInformationJobObject(JobHandle job, int infoClass, out CpuRate value, uint length, IntPtr returned);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool DuplicateHandle(IntPtr sourceProcess, JobHandle source, IntPtr targetProcess, out JobHandle target, uint access, bool inherit, uint options);
    [DllImport("kernel32.dll", SetLastError = true)] static extern bool K32EmptyWorkingSet(SafeProcessHandle process);

    static void Require(bool ok) { if (!ok) throw new Win32Exception(Marshal.GetLastWin32Error()); }
    internal static SafeProcessHandle Open(PerformanceRow row, uint rights, bool fixture = false)
    {
        // Never accept an arbitrary PID from UI text. Production rows come from the Roblox scan.
        using var metadata = Process.GetProcessById(row.Pid);
        if (fixture ? metadata.ProcessName != Process.GetCurrentProcess().ProcessName : metadata.ProcessName is not ("RobloxPlayerBeta" or "RobloxPlayer"))
            throw new InvalidOperationException("Tiến trình không phải client Roblox đã chọn.");
        var handle = OpenProcess(Query | Synchronize | rights, false, row.Pid);
        try
        {
            Require(!handle.IsInvalid);
            Require(GetProcessTimes(handle, out long created, out _, out _, out _));
            if (DateTime.FromFileTimeUtc(created).Ticks != row.StartTicks || WaitForSingleObject(handle, 0) != 258)
                throw new InvalidOperationException("Client đã đổi hoặc đã đóng; chưa áp dụng giới hạn.");
            return handle;
        }
        catch { handle.Dispose(); throw; }
    }
    static Snapshot Read(SafeProcessHandle process, out nuint system,
        Func<SafeProcessHandle, PowerQuery>? queryPower = null)
    {
        uint priority = GetPriorityClass(process); Require(priority != 0);
        Require(GetProcessAffinityMask(process, out nuint own, out system));
        var power = queryPower == null ? ReadPower(process) : queryPower(process);
        return new(priority, own, power.Value, power.Known, power.Known ? 0 : power.Error);
    }
    static PowerQuery ReadPower(SafeProcessHandle process)
    {
        var power = new Power { Version = 1 };
        bool known = GetProcessInformation(process, 4, ref power, 12);
        return new(power, known, known ? 0 : Marshal.GetLastWin32Error());
    }
    internal static nuint PickCores(nuint allowed, int count)
    {
        if (count == 0) return allowed;
        nuint picked = 0;
        for (int bit = 0; bit < IntPtr.Size * 8 && count > 0; bit++)
        {
            nuint flag = (nuint)1 << bit;
            if ((allowed & flag) != 0) { picked |= flag; count--; }
        }
        if (count != 0 || picked == 0) throw new InvalidOperationException("Số luồng vượt phạm vi CPU mà client được phép dùng.");
        return picked;
    }
    static void Cap(JobHandle job, int percent)
    {
        var value = new CpuRate { Flags = percent == 0 ? 0u : 5u, Rate = (uint)Math.Max(1, percent) * 100 };
        Require(SetInformationJobObject(job, 15, ref value, 8));
        Require(QueryInformationJobObject(job, 15, out var actual, 8, IntPtr.Zero));
        if (actual.Flags != value.Flags || (percent != 0 && actual.Rate != value.Rate))
            throw new InvalidOperationException("Windows chưa xác nhận giới hạn CPU.");
    }
    static void RestoreState(Entry entry, Snapshot snapshot, int cpu)
    {
        // Try every field even if restoring one fails.
        var errors = new List<Exception>();
        void Try(Action action) { try { action(); } catch (Exception ex) { errors.Add(ex); } }
        if (entry.Job != null) Try(() => Cap(entry.Job, cpu));
        if (snapshot.Affinity != 0) Try(() => Require(SetProcessAffinityMask(entry.Process, snapshot.Affinity)));
        Try(() => Require(SetPriorityClass(entry.Process, snapshot.Priority)));
        if (snapshot.PowerKnown) Try(() => { var power = snapshot.Power; Require(SetProcessInformation(entry.Process, 4, ref power, 12)); });
        if (errors.Count != 0) throw new AggregateException("Chưa hoàn tác đủ các giới hạn. Xem lỗi Windows; không đóng game.", errors);
    }
    public string Apply(PerformanceRow row, ResourceLimitOptions options) => ApplyChecked(row, options, false);
    public string ApplyGlobal(PerformanceRow row, ResourceLimitOptions options) => ApplyChecked(row, options, false, includeProtected: true);
    internal string ApplyChecked(PerformanceRow row, ResourceLimitOptions options, bool fixture, bool includeProtected = false)
    {
        ObjectDisposedException.ThrowIf(disposed, this); options.Validate();
        if (!includeProtected && protectedClients.Contains((row.Pid, row.StartTicks))) throw new InvalidOperationException("Client được đánh dấu MAIN; thao tác riêng chưa áp dụng. Chọn cấu hình chung để áp cả MAIN.");
        // Validate even when an entry exists, before touching its saved process handle.
        using var validation = Open(row, 0, fixture);
        var key = (row.Pid, row.StartTicks);
        if (!entries.TryGetValue(key, out var entry))
        {
            var handle = Open(row, SetInfo | SetQuota | Terminate, fixture);
            try { var original = Read(handle, out var system, powerReader); entry = new(handle, original, system); entries.Add(key, entry); }
            catch { handle.Dispose(); throw; }
        }
        var before = Read(entry.Process, out _, powerReader); var old = entry.Options;
        // Without a baseline, never write PowerThrottling or claim Eco was disabled.
        // The independent CPU/working-set limits still have their own read-back and undo.
        bool skipEco = !entry.Original.PowerKnown;
        if (options.Efficiency && !skipEco && !before.PowerKnown)
            throw new InvalidOperationException($"Windows chưa cho đọc lại EcoQoS đang quản lý (code={before.PowerError}); chưa thay giới hạn.");
        var effective = skipEco ? options with { Efficiency = false } : options;
        if (options.LogicalCores != 0 && GetActiveProcessorGroupCount() > 1)
            throw new InvalidOperationException("Máy có nhiều nhóm CPU; để Luồng = 0. Bản này chưa hỗ trợ chọn luồng qua nhiều nhóm.");
        nuint mask = PickCores(entry.Original.Affinity, options.LogicalCores);
        try
        {
            if (entry.Job == null && options.CpuPercent != 0)
            {
                var job = CreateJobObjectW(IntPtr.Zero, IntPtr.Zero);
                try { Require(!job.IsInvalid); Cap(job, options.CpuPercent); Require(AssignProcessToJobObject(job, entry.Process)); entry.Job = job; }
                catch { job.Dispose(); throw; }
            }
            else if (entry.Job != null) Cap(entry.Job, options.CpuPercent);
            if (mask != 0) Require(SetProcessAffinityMask(entry.Process, mask));
            Require(SetPriorityClass(entry.Process, effective.Efficiency ? 0x4000u : entry.Original.Priority));
            if (entry.Original.PowerKnown)
            {
                var power = effective.Efficiency ? new Power { Version = 1, Control = entry.Original.Power.Control | 1, State = entry.Original.Power.State | 1 } : entry.Original.Power;
                Require(SetProcessInformation(entry.Process, 4, ref power, 12));
            }
            var after = Read(entry.Process, out _, powerReader);
            if (after.Affinity != mask || (effective.Efficiency && (!after.PowerKnown || (after.Power.Control & after.Power.State & 1) == 0)))
                throw new InvalidOperationException("Windows chưa xác nhận CPU/Eco/luồng như yêu cầu.");
            _ = memory.Apply(row, options.WorkingSetMiB, fixture);
            entry.Options = effective;
            entry.GlobalOverride = includeProtected;
            entry.EcoSkipped = skipEco;
        }
        catch (Exception error)
        {
            try { RestoreState(entry, before, old.CpuPercent); }
            catch (Exception rollback) { throw new AggregateException("Áp dụng chưa xong và hoàn tác cũng có lỗi.", error, rollback); }
            throw;
        }
        if (skipEco) log?.Invoke($"ECO_SKIPPED pid={row.Pid} code={entry.Original.PowerError}");
        return $"PID {row.Pid}: {effective.Describe(skipEco)}. Windows đã nhận và đọc lại CPU/luồng/RAM." +
            (skipEco ? $" Cảnh báo: không đọc được EcoQoS (Windows code={entry.Original.PowerError}); đã bỏ qua riêng Eco và giữ nguyên trạng thái đó." : "");
    }
    public string Restore(PerformanceRow row)
    {
        if (!entries.TryGetValue((row.Pid, row.StartTicks), out var entry)) return $"PID {row.Pid}: chưa có giới hạn của tool.";
        if (WaitForSingleObject(entry.Process, 0) == 258) RestoreState(entry, entry.Original, 0);
        _ = memory.Restore(row);
        entry.Options = default;
        entry.GlobalOverride = false;
        entry.EcoSkipped = false;
        return $"PID {row.Pid}: đã trả CPU/Eco/luồng về trạng thái trước khi tool sửa.";
    }
    public string Summary(PerformanceRow row)
    {
        entries.TryGetValue((row.Pid, row.StartTicks), out var entry);
        if (IsProtected(row)) return entry?.GlobalOverride == true ? "MAIN · cấu hình chung · " + entry.Options.Describe(entry.EcoSkipped) : "MAIN · bảo vệ thao tác riêng";
        return entry != null && (entry.Options != default || entry.EcoSkipped) ? entry.Options.Describe(entry.EcoSkipped) : "Không có";
    }
    public bool HasWarning(PerformanceRow row) => entries.TryGetValue((row.Pid, row.StartTicks), out var entry) && entry.EcoSkipped;
    public bool IsProtected(PerformanceRow row) => protectedClients.Contains((row.Pid, row.StartTicks));
    public string Protect(PerformanceRow row, bool protect) => ProtectChecked(row, protect, false);
    internal string ProtectChecked(PerformanceRow row, bool protect, bool fixture)
    {
        using var validation = Open(row, 0, fixture);
        if (protect) { Restore(row); protectedClients.Add((row.Pid, row.StartTicks)); }
        else protectedClients.Remove((row.Pid, row.StartTicks));
        return $"PID {row.Pid}: {(protect ? "MAIN — đã hoàn tác và bảo vệ thao tác riêng/dọn RAM; chọn preset chung vẫn áp cả MAIN" : "đã bỏ MAIN; chưa tự áp lại giới hạn")}.";
    }
    public void Prune(IEnumerable<PerformanceRow>? liveRows = null)
    {
        memory.Prune();
        if (liveRows != null) { var live = liveRows.Select(row => (row.Pid, row.StartTicks)).ToHashSet(); protectedClients.RemoveWhere(key => !live.Contains(key)); }
        foreach (var pair in entries.ToArray()) if (WaitForSingleObject(pair.Value.Process, 0) == 0)
        { pair.Value.Dispose(); entries.Remove(pair.Key); protectedClients.Remove(pair.Key); }
    }
    public static string TrimOnce(PerformanceRow row)
    {
        using var handle = Open(row, SetQuota);
        var before = ProcessMemoryMetrics.Read(row.Pid, row.StartTicks);
        Require(K32EmptyWorkingSet(handle));
        var after = ProcessMemoryMetrics.Read(row.Pid, row.StartTicks);
        return $"PID {row.Pid}: dọn working set một lần, RAM tổng {before?.ResidentMiB:F0} → {after?.ResidentMiB:F0} MiB; commit {before?.CommitMiB:F0} → {after?.CommitMiB:F0} MiB. RAM có thể tăng lại khi game dùng.";
    }
    internal Snapshot Inspect(PerformanceRow row) => Read(entries[(row.Pid, row.StartTicks)].Process, out _, powerReader);
    internal CpuRate InspectCpu(PerformanceRow row)
    {
        var job = entries[(row.Pid, row.StartTicks)].Job ?? throw new InvalidOperationException("No owned job");
        Require(QueryInformationJobObject(job, 15, out var info, 8, IntPtr.Zero)); return info;
    }
    internal JobHandle ObserveJob(PerformanceRow row)
    {
        var job = entries[(row.Pid, row.StartTicks)].Job ?? throw new InvalidOperationException("No owned job");
        Require(DuplicateHandle(new(-1), job, new(-1), out var observer, 0, false, 2)); return observer;
    }
    internal static CpuRate ReadCpu(JobHandle job) { Require(QueryInformationJobObject(job, 15, out var value, 8, IntPtr.Zero)); return value; }
    internal static Snapshot ReadFixture(PerformanceRow row) { using var handle = Open(row, 0, true); return Read(handle, out _); }
    public void Dispose()
    {
        if (disposed) return; disposed = true;
        foreach (var pair in entries)
        {
            try { if (WaitForSingleObject(pair.Value.Process, 0) == 258) RestoreState(pair.Value, pair.Value.Original, 0); }
            catch (Exception ex) { log?.Invoke($"LIMIT_RESTORE_FAILED pid={pair.Key.Pid} type={ex.GetType().Name}"); }
            finally { pair.Value.Dispose(); }
        }
        entries.Clear(); protectedClients.Clear();
        memory.Dispose();
    }
}
