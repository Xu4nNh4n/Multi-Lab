using System.Diagnostics;
using System.Xml;

namespace RobloxMultiLab;

internal static class ResourceLimitTests
{
    public static readonly (string Name, Action Run)[] All =
    [
        ("CPU job, EcoQoS and affinity apply/read-back/restore on an owned worker without terminating it", NativeLimits),
        ("Unreadable EcoQoS preserves power state while CPU and RAM apply, read back and restore on an owned worker", UnreadableEco),
        ("An unreadable owned Eco state still refuses further changes when its earlier baseline was known", LostEcoRead),
        ("FPS startup preferences preserve unrelated fields and user edits during undo", GraphicsUndo),
        ("FPS repeated changes keep the first baseline and reject invalid XML or range", GraphicsValidation),
        ("Light and dark themes update existing controls with readable colors and keep preview read-only", Themes),
        ("Preview profiles remain read-only and startup does not apply a profile", QuickProfiles),
        ("Explicit quick profile activation targets every client without a grid selection", GlobalProfilePanel),
        ("Global policy applies new identities once, isolates failures and bounds retries", GlobalPolicy),
        ("Failed FPS save preserves active global policy and stop prevents new applications", GlobalPolicyFailure),
        ("Secondary scope apply button restores MAIN without changing the preset or startup FPS", SecondaryScopePanel),
        ("Secondary scope restores an owned MAIN worker and keeps the other worker capped, then all-client mode includes MAIN again", SecondaryNative),
        ("MAIN restore failures are isolated and retried without reapplying successful secondary clients", SecondaryFailure),
        ("Sidebar position caption never overlaps its dropdown on either side or at minimum window size", SidebarLayout)
        ,("Framed numeric editor preserves edited values, stepping, limits and change notifications", NumericEditor)
    ];
    static void Check(bool ok, string why) { if (!ok) throw new InvalidOperationException(why); }
    static void NumericEditor()
    {
        using var host = new Form(); using var field = new LabNumericUpDown { Minimum = 1, Maximum = 10, Value = 5, Width = 80, AccessibleName = "Test number" };
        host.Controls.Add(field); host.Show(); Application.DoEvents();
        var native = field.Controls.OfType<NumericUpDown>().Single(); int changes = 0; field.ValueChanged += (_, _) => changes++;
        native.Controls.OfType<TextBox>().Single().Text = "9";
        field.UpButton(); Check(field.Value == 10 && changes > 0, "typed value was not committed or change notifications lost");
        field.UpButton(); Check(field.Value == 10, "maximum was exceeded");
        field.Value = 1; field.DownButton(); Check(field.Value == 1, "minimum was exceeded");
        Check(field.Height >= 34 && native.Top > 0 && native.Bottom < field.Height, "numeric editor lost vertical padding");
        field.Maximum = 360; field.Value = 360;
        var edit = native.Controls.OfType<TextBox>().Single();
        Check(edit.Width >= TextRenderer.MeasureText("360", edit.Font, Size.Empty, TextFormatFlags.NoPadding).Width, "three-digit values are clipped");
        host.Close(); Application.DoEvents();
    }
    static void NativeLimits()
    {
        string name = "Local\\MultiLabLimitsTest-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-ready");
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-stop");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string argument in new[] { "--limit-fixture", name + "-ready", name + "-stop" }) start.ArgumentList.Add(argument);
        using var worker = Process.Start(start)!;
        try
        {
            Check(ready.WaitOne(5000), "worker not ready");
            var row = new PerformanceRow(worker.Id, worker.StartTime.ToUniversalTime().Ticks, 0, 0, 0, 0);
            var before = ClientResourceLimits.ReadFixture(row);
            using (var limits = new ClientResourceLimits())
            {
                bool refused = false;
                try { limits.Apply(row, new(20, false, 0)); } catch (InvalidOperationException) { refused = true; }
                Check(refused, "production limiter accepted a non-Roblox worker");
                limits.ApplyChecked(row, new(15, true, 1), true);
                var changed = limits.Inspect(row); var cap = limits.InspectCpu(row);
                Check(cap.Flags == 5 && cap.Rate == 1500, "CPU hard cap read-back wrong");
                Check(changed.Priority == 0x4000 && (changed.Power.Control & changed.Power.State & 1) == 1, "EcoQoS was not applied");
                Check(changed.Affinity == ClientResourceLimits.PickCores(before.Affinity, 1), "affinity changed outside original allowed cores");
                refused = false;
                try { limits.ApplyChecked(row with { StartTicks = row.StartTicks + 1 }, new(5, false, 0), true); } catch (InvalidOperationException) { refused = true; }
                Check(refused && limits.InspectCpu(row).Rate == 1500, "stale identity changed limits");
                limits.ApplyChecked(row, new(35, false, 0), true);
                Check(limits.InspectCpu(row).Rate == 3500 && limits.Inspect(row).Affinity == before.Affinity, "updating an existing cap failed");
                limits.Restore(row);
                Check(limits.InspectCpu(row).Flags == 0 && limits.Inspect(row) == before, "restore did not return exact original state");
                limits.ProtectChecked(row, true, true); refused = false;
                try { limits.ApplyChecked(row, new(5, true, 1), true); } catch (InvalidOperationException) { refused = true; }
                Check(refused && limits.Inspect(row) == before && limits.InspectCpu(row).Flags == 0, "MAIN protection allowed limits");
                Check(!limits.IsProtected(row with { StartTicks = row.StartTicks + 1 }), "MAIN protection transferred to a reused PID");
                limits.ApplyChecked(row, new(20, true, 1), true, includeProtected: true);
                Check(limits.IsProtected(row) && limits.InspectCpu(row).Rate == 2000 && limits.Summary(row).Contains("MAIN · cấu hình chung"), "explicit global profile skipped MAIN or concealed its limits");
                limits.ProtectChecked(row, true, true);
                Check(limits.Inspect(row) == before && limits.InspectCpu(row).Flags == 0 && !limits.Summary(row).Contains("cấu hình chung"), "re-protect did not restore MAIN");
                limits.ProtectChecked(row, false, true);
                limits.ApplyChecked(row, new(10, true, 1), true);
                using var observer = limits.ObserveJob(row);
                limits.Dispose();
                Check(ClientResourceLimits.ReadCpu(observer).Flags == 0, "exit left the CPU cap active");
                Check(ClientResourceLimits.ReadFixture(row) == before && !worker.HasExited, "exit did not restore state or killed the worker");
            }
        }
        finally { stop.Set(); worker.WaitForExit(5000); }
    }
    static void WithOwnedRamWorker(Action<Process, PerformanceRow> action)
    {
        string name = "Local\\MultiLabEcoFallbackTest-" + Guid.NewGuid().ToString("N");
        using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-ready");
        using var stop = new EventWaitHandle(false, EventResetMode.ManualReset, name + "-stop");
        var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
        foreach (string arg in new[] { "--memory-fixture", name + "-ready", name + "-stop" }) start.ArgumentList.Add(arg);
        using var worker = Process.Start(start)!;
        try
        {
            Check(ready.WaitOne(10000), "Eco worker not ready");
            action(worker, new(worker.Id, worker.StartTime.ToUniversalTime().Ticks, 0, 0, 0, 0));
        }
        finally { stop.Set(); worker.WaitForExit(5000); }
    }
    static void UnreadableEco() => WithOwnedRamWorker((worker, row) =>
    {
        var original = ClientResourceLimits.ReadFixture(row);
        using var memory = new ClientMemoryLimits(); var originalRam = memory.Inspect(row, true);
        foreach (int error in new[] { 87, 5 })
        {
            using var limits = new ClientResourceLimits(powerReader: _ => new(new() { Version = 1 }, false, error));
            long clock = 0; int applies = 0;
            var policy = new AllClientPerformance((client, options) => { applies++; return limits.ApplyChecked(client, options, true); },
                (_, _) => { }, _ => { }, () => clock, hasWarning: limits.HasWarning);
            var result = policy.Activate(new("VPS", new(15, true, 1, 200), 15, true), [row]);
            Check(result.Applied == 1 && result.Failed == 0 && result.Warnings == 1, "Eco fallback hid a warning or blocked CPU/RAM");
            Check(result.Message.Contains("code=" + error) && result.Message.Contains("cảnh báo 1"), "Windows failure code or batch warning was lost");
            var actual = ClientResourceLimits.ReadFixture(row); var cap = limits.InspectCpu(row);
            Check(cap.Flags == 5 && cap.Rate == 1500 && actual.Affinity == ClientResourceLimits.PickCores(original.Affinity, 1), "CPU/affinity not applied independently");
            Check(actual.Power.Equals(original.Power) && actual.Priority == original.Priority, "unknown Eco state or priority was overwritten");
            var ram = memory.Inspect(row, true);
            Check(ram.Maximum == 200 * 1048576 && (ram.Flags & 4) != 0, "RAM ceiling was not applied independently");
            Check(limits.HasWarning(row) && limits.Summary(row).Contains("Eco bỏ qua") && !limits.Summary(row).Contains("Eco bật"), "summary claimed Eco success");
            clock = 30000; Check(policy.Refresh([row]) == null && applies == 1, "successful fallback was retried as a client failure");
            bool stale = false;
            try { limits.ApplyChecked(row with { StartTicks = row.StartTicks + 1 }, new(25, true, 0, 160), true); }
            catch (InvalidOperationException) { stale = true; }
            Check(stale && memory.Inspect(row, true).Same(ram) && limits.InspectCpu(row).Rate == 1500, "fallback bypassed process identity checks");
            limits.Restore(row);
            Check(!limits.HasWarning(row) && limits.InspectCpu(row).Flags == 0 && ClientResourceLimits.ReadFixture(row) == original && memory.Inspect(row, true).Same(originalRam), "fallback restore changed power or left caps behind");
            limits.ApplyChecked(row, new(10, true, 1, 200), true);
            using var observer = limits.ObserveJob(row); limits.Dispose();
            Check(ClientResourceLimits.ReadCpu(observer).Flags == 0 && ClientResourceLimits.ReadFixture(row) == original && memory.Inspect(row, true).Same(originalRam) && !worker.HasExited,
                "disposal left fallback caps active or terminated the worker");
        }
    });
    static void LostEcoRead() => WithOwnedRamWorker((worker, row) =>
    {
        bool fail = false; var original = ClientResourceLimits.ReadFixture(row);
        using var limits = new ClientResourceLimits(powerReader: _ => fail
            ? new(new() { Version = 1 }, false, 5)
            : new(original.Power, true, 0));
        // No Eco mutation: simulate a later query failing after an established baseline.
        limits.ApplyChecked(row, new(15, false, 0), true); fail = true;
        bool refused = false;
        try { limits.ApplyChecked(row, new(5, true, 1), true); } catch (InvalidOperationException) { refused = true; }
        Check(refused && limits.InspectCpu(row).Rate == 1500 && ClientResourceLimits.ReadFixture(row) == original && !worker.HasExited,
            "a lost owned baseline was treated as an untouched unsupported Eco state");
        limits.Restore(row);
    });
    const string Xml = "<roblox><Item class='UserGameSettings'><Properties><int name='FramerateCap'>144</int><int name='GraphicsQualityLevel'>9</int><token name='SavedQualityLevel'>5</token><float name='MasterVolume'>0.7</float></Properties></Item></roblox>";
    static void WithFiles(Action<string, GraphicsSettings> run)
    {
        string folder = Path.Combine(Path.GetTempPath(), "MultiLabGraphicsTest-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder); string path = Path.Combine(folder, "settings.xml"); File.WriteAllText(path, Xml);
        try { run(path, new GraphicsSettings(path, Path.Combine(folder, "undo.json"))); }
        finally { foreach (string file in Directory.GetFiles(folder)) File.Delete(file); Directory.Delete(folder); }
    }
    static string Value(string text, string field) => GraphicsSettings.Parse(text).SelectSingleNode("//*[@name='" + field + "']")!.InnerText;
    static void GraphicsUndo() => WithFiles((path, graphics) =>
    {
        graphics.Apply(30, true);
        Check(Value(File.ReadAllText(path), "FramerateCap") == "30" && Value(File.ReadAllText(path), "MasterVolume") == "0.7", "FPS write corrupted unrelated preference");
        string edited = File.ReadAllText(path).Replace(">0.7<", ">0.9<").Replace("name=\"GraphicsQualityLevel\">1<", "name=\"GraphicsQualityLevel\">7<");
        File.WriteAllText(path, edited); graphics.Restore(); string restored = File.ReadAllText(path);
        Check(Value(restored, "FramerateCap") == "144" && Value(restored, "SavedQualityLevel") == "5", "owned settings not restored");
        Check(Value(restored, "GraphicsQualityLevel") == "7" && Value(restored, "MasterVolume") == "0.9", "undo overwrote a concurrent user edit");
    });
    static void GraphicsValidation() => WithFiles((path, graphics) =>
    {
        graphics.Apply(15, false); graphics.Apply(60, false); graphics.Restore();
        Check(Value(File.ReadAllText(path), "FramerateCap") == "144", "second change lost first baseline");
        graphics.Apply(30, false); File.WriteAllText(path, Xml.Replace(">144<", ">120<")); graphics.PrepareLaunch();
        Check(Value(File.ReadAllText(path), "FramerateCap") == "30", "launch did not reapply the selected startup FPS after an external rewrite");
        graphics.Restore(); Check(Value(File.ReadAllText(path), "FramerateCap") == "120", "launch reapplied FPS but lost the latest external baseline");
        foreach (int fps in new[] { 0, 361 })
        {
            bool refused = false; string before = File.ReadAllText(path);
            try { graphics.Apply(fps, false); } catch (ArgumentOutOfRangeException) { refused = true; }
            Check(refused && File.ReadAllText(path) == before, "invalid cap wrote configuration");
        }
        File.WriteAllText(path, "<!DOCTYPE roblox [<!ENTITY x SYSTEM 'file:///missing'>]><roblox>&x;</roblox>");
        bool dtd = false; try { graphics.Apply(30, true); } catch (XmlException) { dtd = true; }
        Check(dtd, "external XML entity not blocked");
    });
    static IEnumerable<Control> Descendants(Control root)
    { foreach (Control child in root.Controls) { yield return child; foreach (var nested in Descendants(child)) yield return nested; } }
    static void Themes()
    {
        bool original = LabTheme.IsLight;
        try
        {
            using var form = new MainForm(preview: true); form.Show(); Application.DoEvents();
            foreach (bool light in new[] { true, false })
            {
                LabTheme.SetLight(light);
                Check(form.BackColor == LabTheme.Background && form.BackColor.A == 255, "form retained previous theme or transparency");
                var grid = Descendants(form).OfType<DataGridView>().Single(grid => grid.AccessibleName == "Client và giới hạn phần cứng");
                Check(grid.DefaultCellStyle.ForeColor.ToArgb() == LabTheme.Text.ToArgb(), $"table theme stale light={light} actual={grid.DefaultCellStyle.ForeColor} wanted={LabTheme.Text}");
                var applyButtons = Descendants(form).OfType<Button>().Where(b => b.AccessibleName is "Áp dụng tất cả" or "Lưu cấu hình").ToArray();
                Check(applyButtons.Length == 2 && applyButtons.All(b => !b.Enabled), "preview exposed hardware/configuration mutation or lost an action");
                Check(Contrast(LabTheme.Text, LabTheme.Background) >= 7 && Contrast(LabTheme.Muted, LabTheme.Background) >= 4.5, "theme text contrast insufficient");
                var navigation = Descendants(form).OfType<LabButton>().Single(button => button.AccessibleName == "Tổng quan");
                using var pixels = new Bitmap(navigation.Width, navigation.Height);
                navigation.DrawToBitmap(pixels, navigation.ClientRectangle);
                foreach (var corner in new[] { new Point(0, 0), new Point(pixels.Width - 1, 0), new Point(0, pixels.Height - 1), new Point(pixels.Width - 1, pixels.Height - 1) })
                    Check(pixels.GetPixel(corner.X, corner.Y).ToArgb() == LabTheme.Sidebar.ToArgb(), "rounded button corners did not blend with the sidebar");
                Check(pixels.GetPixel(pixels.Width - 20, pixels.Height / 2).ToArgb() == LabTheme.AccentDim.ToArgb(), "selected button fill was lost while painting the corners");
            }
            form.Close(); Application.DoEvents();
        }
        finally { LabTheme.SetLight(original); }
    }
    static double Contrast(Color a, Color b)
    {
        double L(Color c)
        {
            double Part(byte v) { double s = v / 255d; return s <= .04045 ? s / 12.92 : Math.Pow((s + .055) / 1.055, 2.4); }
            return .2126 * Part(c.R) + .7152 * Part(c.G) + .0722 * Part(c.B);
        }
        return (Math.Max(L(a), L(b)) + .05) / (Math.Min(L(a), L(b)) + .05);
    }
    static void QuickProfiles()
    {
        int sideEffects = 0;
        using var limits = new ClientResourceLimits(); using var table = new DataGridView();
        using var panel = new ResourceToolsPanel(limits, table, () => { sideEffects++; return []; }, () => { sideEffects++; return []; }, _ => sideEffects++, () => sideEffects++, preview: true);
        foreach (int index in new[] { 0, 1, 2 })
        {
            panel.ActivatePreset(index); var draft = panel.Draft; var preset = PerformancePresets.All[index];
            Check(draft.Limits == preset.Limits && draft.Fps == preset.Fps && draft.LowestQuality == preset.LowestQuality, "quick card did not fill its advertised settings");
        }
        var dropdown = Descendants(panel).OfType<ComboBox>().Single(c => c.AccessibleName == "Cấu hình tối ưu nhanh");
        dropdown.SelectedIndex = 0;
        Check(panel.Draft.Fps == 15 && panel.Draft.Limits.CpuPercent == 10, "preset dropdown and cards diverged");
        Check(sideEffects == 0 && Descendants(panel).OfType<PresetCard>().Count(c => c.Selected) == 1, "choosing a preset applied or queried real clients");
    }
    static PerformanceRow FakeRow(int pid, long start = 1) => new(pid, start, 0, 0, 0, 0);
    static void GlobalProfilePanel()
    {
        int queries = 0, selectedQueries = 0, saves = 0; var applied = new List<(int Pid, ResourceLimitOptions Limits)>();
        var rows = new[] { FakeRow(11), FakeRow(22), FakeRow(33) };
        var policy = new AllClientPerformance((row, options) => { applied.Add((row.Pid, options)); return "ok"; }, (_, _) => saves++, _ => { });
        using var limits = new ClientResourceLimits(); using var table = new DataGridView();
        using var panel = new ResourceToolsPanel(limits, table, () => { selectedQueries++; return []; }, () => { queries++; return rows; }, _ => { }, () => { }, false, policy);
        Check(queries == 0 && saves == 0 && applied.Count == 0 && policy.Active == null, "opening the panel applied a default profile");
        foreach (int index in new[] { 0, 1, 2 })
        {
            applied.Clear(); panel.ActivatePreset(index);
            Check(applied.Select(item => item.Pid).SequenceEqual(new[] { 11, 22, 33 }) && applied.All(item => item.Limits == PerformancePresets.All[index].Limits), "preset did not apply to all clients");
            var target = Descendants(panel).OfType<ComboBox>().Single(c => c.AccessibleName == "Client nhận cấu hình");
            Check(target.SelectedItem!.ToString() == "Tất cả client · gồm MAIN", "preset did not select global scope");
        }
        Check(saves == 3 && selectedQueries == 0 && queries == 3, "global profile required row selection or saved repeatedly");
        panel.RefreshTargets(rows.Append(FakeRow(44)));
        Check(applied.Last().Pid == 44 && applied.Count == 4 && saves == 3, "new client did not receive active CPU policy independently of FPS");
    }
    static void GlobalPolicy()
    {
        long time = 0; int saves = 0; var calls = new Dictionary<(int, long), int>();
        var policy = new AllClientPerformance((row, _) =>
        {
            var key = (row.Pid, row.StartTicks); calls[key] = calls.GetValueOrDefault(key) + 1;
            if (row.Pid == 22) throw new InvalidOperationException("fixture denied");
            return "ok";
        }, (_, _) => saves++, _ => { }, () => time);
        var profile = new GlobalPerformanceProfile("test", new(20, true, 0), 30, true);
        var rows = new[] { FakeRow(11), FakeRow(22), FakeRow(33) };
        var first = policy.Activate(profile, rows);
        Check(first.Applied == 2 && first.Failed == 1 && calls.Count == 3, "a failed client blocked the remainder");
        Check(policy.Refresh(rows) == null, "transient failure retried without backoff");
        time = 10000; Check(policy.Refresh(rows)?.Failed == 1, "first retry missing");
        time = 20000; Check(policy.Refresh(rows)?.Failed == 1, "second retry missing");
        time = 30000; Check(policy.Refresh(rows) == null && calls[(22, 1)] == 3, "retry was not bounded");
        Check(calls[(11, 1)] == 1 && calls[(33, 1)] == 1, "successful clients were reapplied every tick");
        policy.Refresh(rows.Append(FakeRow(11, 2)));
        Check(calls[(11, 2)] == 1 && saves == 1, "PID reuse was skipped or refresh rewrote FPS");
    }
    static void GlobalPolicyFailure()
    {
        bool deny = false; int applied = 0;
        var policy = new AllClientPerformance((_, _) => { applied++; return "ok"; }, (_, _) => { if (deny) throw new IOException("fixture save failure"); }, _ => { });
        var first = new GlobalPerformanceProfile("first", new(10, true, 0), 15, true);
        policy.Activate(first, [FakeRow(11)]); deny = true; bool refused = false;
        try { policy.Activate(new("second", new(0, false, 0), 60, false), [FakeRow(22)]); } catch (IOException) { refused = true; }
        Check(refused && policy.Active == first && applied == 1, "failed save replaced active policy or touched CPU");
        policy.Stop(); Check(policy.Refresh([FakeRow(33)]) == null && applied == 1 && policy.Active == null, "stop still applied limits to new clients");
    }
    static void SecondaryScopePanel()
    {
        int saves = 0; var restored = new List<int>(); var applied = new List<(int Pid, ResourceLimitOptions Limits)>();
        var rows = new[] { FakeRow(11), FakeRow(22), FakeRow(33) };
        var policy = new AllClientPerformance((row, options) => { applied.Add((row.Pid, options)); return "apply"; }, (_, _) => saves++, _ => { },
            isMain: row => row.Pid == 11, restoreMain: row => { restored.Add(row.Pid); return "restore"; });
        using var limits = new ClientResourceLimits(); using var table = new DataGridView();
        using var panel = new ResourceToolsPanel(limits, table, () => [], () => rows, _ => { }, () => { }, false, policy);
        using var host = new Form(); host.Controls.Add(panel); host.Show(); Application.DoEvents();
        panel.ActivatePreset(0);
        var scope = Descendants(panel).OfType<ComboBox>().Single(combo => combo.AccessibleName == "Client nhận cấu hình");
        scope.SelectedIndex = 2;
        Check(applied.Count == 3 && restored.Count == 0 && !policy.SecondaryOnly, "scope selection mutated clients before Apply");
        applied.Clear();
        Descendants(panel).OfType<Button>().Single(button => button.AccessibleName == "Áp dụng CPU / Eco").PerformClick();
        Check(policy.SecondaryOnly && restored.SequenceEqual(new[] { 11 }), "Apply did not restore MAIN");
        Check(applied.Select(item => item.Pid).SequenceEqual(new[] { 22, 33 }) && applied.All(item => item.Limits == PerformancePresets.All[0].Limits), "secondary clients lost the RAM profile");
        Check(saves == 1 && panel.Draft.Limits == PerformancePresets.All[0].Limits, "secondary scope changed startup FPS or the draft");
        panel.RefreshTargets(rows.Append(FakeRow(44)));
        Check(applied.Count == 3 && applied.Last().Pid == 44 && restored.Count == 1, "refresh recapped MAIN or missed a new secondary client");
        panel.ActivatePreset(0);
        Check(!policy.SecondaryOnly && applied.TakeLast(3).Select(item => item.Pid).SequenceEqual(new[] { 11, 22, 33 }) && scope.SelectedIndex == 0 && saves == 2, "top card no longer applies all clients including MAIN");
        host.Close(); Application.DoEvents();
    }
    static void SecondaryNative()
    {
        string name = "Local\\MultiLabSecondaryTest-" + Guid.NewGuid().ToString("N");
        var workers = new List<Process>(); var stops = new List<EventWaitHandle>();
        try
        {
            for (int i = 0; i < 2; i++)
            {
                using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, name + i + "-ready");
                var stop = new EventWaitHandle(false, EventResetMode.ManualReset, name + i + "-stop"); stops.Add(stop);
                var start = new ProcessStartInfo(Environment.ProcessPath!) { UseShellExecute = false, CreateNoWindow = true, WindowStyle = ProcessWindowStyle.Hidden };
                foreach (string argument in new[] { "--limit-fixture", name + i + "-ready", name + i + "-stop" }) start.ArgumentList.Add(argument);
                workers.Add(Process.Start(start)!); Check(ready.WaitOne(5000), "secondary test worker not ready");
            }
            var rows = workers.Select(worker => new PerformanceRow(worker.Id, worker.StartTime.ToUniversalTime().Ticks, 0, 0, 0, 0)).ToArray();
            var mainBefore = ClientResourceLimits.ReadFixture(rows[0]);
            using var limits = new ClientResourceLimits(); limits.ProtectChecked(rows[0], true, true);
            int saves = 0;
            var policy = new AllClientPerformance((row, options) => limits.ApplyChecked(row, options, true, includeProtected: true), (_, _) => saves++, _ => { },
                isMain: limits.IsProtected, restoreMain: limits.Restore);
            var profile = new GlobalPerformanceProfile("RAM", PerformancePresets.All[0].Limits, 15, true);
            Check(policy.Activate(profile, rows).Applied == 2 && limits.InspectCpu(rows[0]).Rate == 1000, "initial all-client profile skipped MAIN");
            var batch = policy.ActivateSecondary(profile, rows);
            Check(batch.Failed == 0 && batch.Restored == 1 && batch.Applied == 1, "secondary switch did not complete");
            Check(limits.InspectCpu(rows[0]).Flags == 0 && limits.Inspect(rows[0]) == mainBefore, "MAIN was not restored exactly");
            var secondary = limits.Inspect(rows[1]);
            Check(limits.InspectCpu(rows[1]).Rate == 1000 && secondary.Priority == 0x4000 && (secondary.Power.State & secondary.Power.Control & 1) == 1, "secondary worker did not keep RAM CPU/Eco settings");
            Check(policy.Refresh(rows) == null && saves == 1 && workers.All(worker => !worker.HasExited), "refresh changed FPS, recapped MAIN or terminated a worker");
            Check(policy.Activate(profile, rows).Applied == 2 && limits.IsProtected(rows[0]) && limits.InspectCpu(rows[0]).Rate == 1000, "all-client mode could not include MAIN again");
        }
        finally
        {
            foreach (var stop in stops) stop.Set();
            foreach (var worker in workers) { worker.WaitForExit(5000); worker.Dispose(); }
            foreach (var stop in stops) stop.Dispose();
        }
    }
    static void SecondaryFailure()
    {
        long time = 0; int restores = 0, applies = 0, saves = 0;
        var main = FakeRow(11); var secondary = FakeRow(22);
        var policy = new AllClientPerformance((_, _) => { applies++; return "apply"; }, (_, _) => saves++, _ => { }, () => time,
            isMain: row => row.Pid == 11, restoreMain: _ => { restores++; if (restores == 1) throw new IOException("fixture restore denied"); return "restore"; });
        var profile = new GlobalPerformanceProfile("RAM", new(10, true, 0), 15, true);
        var batch = policy.ActivateSecondary(profile, [main, secondary]);
        Check(batch.Failed == 1 && batch.Applied == 1 && batch.Restored == 0 && batch.Message.Contains("chưa trả MAIN về ban đầu"), "MAIN restore failure was hidden or blocked the secondary");
        Check(policy.Refresh([main, secondary]) == null, "MAIN restore retried too quickly");
        time = 10000;
        Check(policy.Refresh([main, secondary])?.Restored == 1 && applies == 1 && saves == 0, "MAIN retry reapplied secondary settings or wrote FPS");
    }
    static void SidebarLayout()
    {
        using var form = new MainForm(preview: true); form.Show(); Application.DoEvents();
        Descendants(form).OfType<Button>().Single(button => button.Text == "Thiết lập").PerformClick(); Application.DoEvents();
        var controls = Descendants(form).ToArray();
        var caption = controls.OfType<Label>().Single(label => label.Text == "Vị trí thanh điều hướng");
        var dropdown = controls.OfType<ComboBox>().Single(combo => combo.AccessibleName == "Vị trí sidebar");
        foreach (var size in new[] { form.Size, form.MinimumSize })
        foreach (bool right in new[] { false, true })
        {
            form.Size = size; form.SetSidebarSide(right); Application.DoEvents();
            Check(!caption.Bounds.IntersectsWith(dropdown.Bounds), "caption paints over dropdown value after resize");
            Check(!caption.UseMnemonic && dropdown.Width >= 200, "labels or dropdown became unreadable");
        }
        form.Close(); Application.DoEvents();
    }
}
