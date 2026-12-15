namespace RobloxMultiLab;

internal static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        // Retired: transfer races existing Roblox waiters. Refuse before
        // opening any synchronization object or application UI.
        if (args.FirstOrDefault() is "--guard-bridge" or "--resume-guard") return 2;
        if (args.Length == 2 && args[0] == "--launch-installation-check")
        {
            try
            {
                var chosen = RobloxLaunchPreflight.Resolve(CancellationToken.None).GetAwaiter().GetResult();
                using var lease = PlayerTrust.RequireRoblox(chosen.Path);
                File.WriteAllText(Path.GetFullPath(args[1]), System.Text.Json.JsonSerializer.Serialize(new { Ready = true, Production = true, chosen.Version, chosen.Path, Launched = false }));
                return 0;
            }
            catch (Exception ex) when (ex is AccountException or IOException or UnauthorizedAccessException)
            {
                File.WriteAllText(Path.GetFullPath(args[1]), System.Text.Json.JsonSerializer.Serialize(new { Ready = false, Code = (ex as AccountException)?.Code ?? ex.GetType().Name, Launched = false }));
                return 1;
            }
        }
        if (args.Length == 2 && args[0] == "--verify-installed-player")
        {
            try
            {
                string path = NativeClientLogin.FindInstalledPlayer();
                using var lease = PlayerTrust.RequireRoblox(path);
                File.WriteAllText(Path.GetFullPath(args[1]), System.Text.Json.JsonSerializer.Serialize(new { Verified = true, Publisher = "Roblox Corporation", Path = path }));
                return 0;
            }
            catch (Exception ex) when (ex is AccountException or IOException or UnauthorizedAccessException or System.Security.Cryptography.CryptographicException)
            {
                File.WriteAllText(Path.GetFullPath(args[1]), System.Text.Json.JsonSerializer.Serialize(new { Verified = false, Error = ex.GetType().Name }));
                return 1;
            }
        }
        if (args.Length == 2 && args[0] == "--licenses")
        {
            using var output = new StreamWriter(Path.GetFullPath(args[1]));
            var assembly = typeof(Program).Assembly;
            foreach (string name in assembly.GetManifestResourceNames().Where(name => name.StartsWith("RobloxMultiLab.Notices.", StringComparison.Ordinal)).Order())
            {
                using var input = assembly.GetManifestResourceStream(name)!; using var reader = new StreamReader(input);
                output.WriteLine(name); output.WriteLine(reader.ReadToEnd()); output.WriteLine();
            }
            return 0;
        }
        if (args.Length == 1 && args[0] == "--update-desktop-shortcut")
        { try { return AppShortcuts.Install(); } catch { return 1; } }
        if (args.Length == 5 && args[0] == "--memory-cap-probe" && int.TryParse(args[1], out int ramPid) && int.TryParse(args[2], out int ramMib) && int.TryParse(args[3], out int ramSeconds))
            return MemoryCapProbe.Run(ramPid, ramMib, ramSeconds, Path.GetFullPath(args[4]));
        if (args.Length == 3 && args[0] == "--memory-fixture")
        {
            using var ready = EventWaitHandle.OpenExisting(args[1]); using var stop = EventWaitHandle.OpenExisting(args[2]);
            byte[] allocated = GC.AllocateUninitializedArray<byte>(256 * 1024 * 1024);
            for (int i = 0; i < allocated.Length; i += 4096) allocated[i] = 1;
            ready.Set(); stop.WaitOne(30000); GC.KeepAlive(allocated); return 0;
        }
        if (args.Length == 3 && args[0] == "--web-dns-repair") return WebDnsRepair.RunHelper(args[1], args[2]);
        if (args.Length == 2 && args[0] == "--network-check")
        {
            var checks = new System.Collections.Concurrent.ConcurrentBag<NetworkCheck>();
            var progress = new NetworkProgress(checks);
            NetworkProbe.RunAsync(progress, CancellationToken.None).GetAwaiter().GetResult();
            File.WriteAllText(Path.GetFullPath(args[1]), System.Text.Json.JsonSerializer.Serialize(checks.OrderBy(check => check.Host), new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        if (args.Length == 3 && args[0] == "--limit-fixture")
        {
            using var ready = EventWaitHandle.OpenExisting(args[1]);
            using var stop = EventWaitHandle.OpenExisting(args[2]);
            ready.Set(); stop.WaitOne(15000); return 0;
        }
        if (args.Length == 2 && args[0] == "--gamepad-probe")
            return GamepadProbe.Run(Path.GetFullPath(args[1]));
        if (args.Length == 2 && args[0] == "--memory-snapshot")
        {
            File.WriteAllText(Path.GetFullPath(args[1]), System.Text.Json.JsonSerializer.Serialize(new
            { CapturedAt = DateTimeOffset.Now, Clients = WindowSizing.Scan() }, new System.Text.Json.JsonSerializerOptions { WriteIndented = true }));
            return 0;
        }
        if (args.Length == 2 && args[0] == "--self-test")
        {
            ApplicationConfiguration.Initialize();
            return SelfTests.Run(Path.GetFullPath(args[1]));
        }
        if (args.Length == 2 && args[0] == "--fixture")
        {
            // Self-authored, short-lived worker for lifecycle tests. No game API or UI.
            using var ready = new EventWaitHandle(false, EventResetMode.ManualReset, args[1]);
            ready.Set();
            Thread.Sleep(2500);
            return 0;
        }
        AppShortcuts.InitializeTaskbar();
        LabTheme.LoadPreference();
        ApplicationConfiguration.Initialize();
        if (args.Length == 1 && args[0] == "--preview-close-all")
        {
            // Visual preview only. No client enumeration or process termination.
            using var dialog = new CloseAllClientsDialog(3, preview: true);
            dialog.ShowDialog(); return 0;
        }
        if (args.Length == 1 && args[0] == "--click-lab")
        {
            // Temporary manual test host: no Roblox session guard or login data.
            using var lab = new Form { Text = "Multi Lab · thử Auto Click", ClientSize = new(1180, 720), MinimumSize = new(1000, 640), Padding = new(20), BackColor = LabTheme.Background };
            var panel = new AutoClickPanel(store: new ClickPlanStore(Path.Combine(Path.GetTempPath(), "MultiLabClickLab-" + Guid.NewGuid().ToString("N"), "points.json")));
            lab.Controls.Add(panel); bool done = false, finishing = false;
            lab.FormClosing += async (_, e) => { if (done) return; e.Cancel = true; if (finishing) return; finishing = true; await panel.ShutdownAsync(); done = true; lab.BeginInvoke(() => lab.Close()); };
            UiRendering.BufferTree(lab); Application.Run(lab); return 0;
        }
        if (args.Length == 1 && args[0] == "--afk-esc-trial")
        {
            using var trialGate = new Mutex(true, "Local\\MultiLabEscTrial-" + System.Diagnostics.Process.GetCurrentProcess().SessionId, out bool trialCreated);
            if (!trialCreated) return 2;
            try { Application.Run(new AfkTrialForm()); } finally { trialGate.ReleaseMutex(); }
            return 0;
        }
        if (args.Length == 1 && args[0] == "--preview")
        {
            Application.Run(new MainForm(preview: true));
            return 0;
        }
        // Shortcuts ask the existing application to show its page, then exit.
        // No helper process remains running for anti-AFK or memory tools.
        var request = args.FirstOrDefault() switch
        {
            "--anti-afk" => AppPage.Afk,
            "--anti-afk-background" => AppPage.BackgroundAfk,
            "--memory" => AppPage.Resources,
            "--accounts" => AppPage.Accounts,
            "--settings" => AppPage.Settings,
            "--auto-click" => AppPage.AutoClick,
            _ => AppPage.Main
        };
        string instanceName = AppActivation.InstanceName;
        using var gate = new Mutex(true, instanceName, out bool created);
        if (!created)
        {
            if (!AppActivation.Signal(request)) MessageBox.Show("Tool đang khởi động hoặc đang thoát. Đợi một chút rồi mở lại.", "Roblox Multi Lab");
            return 0;
        }
        try
        {
            string initialPage = request switch { AppPage.AutoClick => "click", AppPage.Resources => "resources", AppPage.Accounts => "accounts", AppPage.Settings => "settings", _ => "overview" };
            using var form = new MainForm(initialPage: initialPage, autoSession: true);
            using var activation = new AppActivation(form, form.ActivatePage);
            if (request is AppPage.Afk or AppPage.BackgroundAfk) form.Shown += (_, _) => form.ActivatePage(request);
            Application.Run(form);
        }
        finally { gate.ReleaseMutex(); }
        return 0;
    }
    sealed class NetworkProgress(System.Collections.Concurrent.ConcurrentBag<NetworkCheck> checks) : IProgress<NetworkCheck>
    { public void Report(NetworkCheck value) => checks.Add(value); }
}
