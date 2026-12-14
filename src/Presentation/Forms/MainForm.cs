using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace RobloxMultiLab;

internal sealed class MainForm : Form
{
    [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);
    readonly bool preview;
    readonly ClientResourceLimits limiter;
    ResourceToolsPanel? resourceTools;
    readonly CpuUsageTracker cpuUsage = new();
    readonly SessionController controller;
    readonly ClientMonitor monitor;
    readonly GuestClientSession guestSession = new();
    readonly CookieAccountVault cookieVault = new(CookieAccountVault.DefaultPath);
    readonly AccountAvatars avatars = new();
    readonly Dictionary<(int Pid, long Start), CookieAccount> launchedAccounts = [];
    readonly CancellationTokenSource operationLifetime = new();
    readonly LabButton closeAllClients = LabTheme.Button("Đóng tất cả client", false, 200);
    bool closingClients, cookieLaunchPending;
    readonly Func<int> guardClientCount;
    readonly System.Windows.Forms.Timer timer = new() { Interval = 1200 };
    readonly System.Windows.Forms.Timer sizeKeeper = new() { Interval = 250 };
    readonly NotifyIcon tray = new();
    readonly Dictionary<string, Panel> pages = [];
    readonly Dictionary<string, LabButton> navigation = [];
    readonly Dictionary<int, ClientCard> cards = [];
    readonly Dictionary<int, DwmPreview> pictures = [];
    readonly HashSet<int> windowOperations = [];
    readonly List<string> lines = [];
    readonly FlowLayoutPanel clientFlow = new() { Dock = DockStyle.Fill, AutoScroll = true, WrapContents = true, BackColor = LabTheme.Background };
    readonly TextBox journal = new();
    readonly Label pageTitle = LabTheme.Label("Cửa sổ Roblox", LabTheme.Heading);
    readonly Label pageSubtitle = LabTheme.Label("Các phiên đang chạy trên máy của bạn", LabTheme.Small, LabTheme.Muted);
    readonly MotionAccentStrip pageAccent = new() { Dock = DockStyle.Bottom, Height = 3 };
    readonly Label status = LabTheme.Label("", LabTheme.Bold), detail = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly Label clientCount = LabTheme.Label("", LabTheme.Bold);
    readonly Label footer = LabTheme.Label("", LabTheme.Small, LabTheme.Muted), updated = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly Label sidebarMode = LabTheme.Label("", LabTheme.Small, LabTheme.Accent);
    readonly MetricPanel running = new("CLIENT ĐANG CHẠY", "—", "Theo dõi tiến trình Roblox");
    readonly MetricPanel resident = new("RAM RIÊNG ĐANG DÙNG", "—", "Không gồm trang RAM dùng chung");
    readonly MetricPanel committed = new("BỘ NHỚ ĐÃ CẤP PHÁT", "—", "Private commit · chưa phải RAM vật lý");
    readonly LabButton arm = LabTheme.Button("Bật nhiều cửa sổ", true, 185);
    readonly LabButton stop = LabTheme.Button("Dừng phiên", false, 132);
    readonly LabButton addClient = LabTheme.Button("+  Thêm cửa sổ", true, 178);
    readonly CheckBox closeToTray = new LabCheckBox { Text = "Nút X đưa tool vào khay hệ thống", Checked = true, AutoSize = true, ForeColor = LabTheme.Text };
    readonly DataGridView resources = new();
    readonly Panel emptyClients = new() { Width = 900, Height = 260 };
    readonly ToolTip tips = new();
    readonly string logPath, dataFolder;
    RunState lastState = (RunState)(-1);
    string currentPage = "overview", signature = "", toast = "";
    DateTime toastUntil;
    bool exitRequested;
    bool shutdownPending, afkShutdownComplete;
    AntiAfkPanel? afkPanel;
    AutoClickPanel? autoClickPanel;
    CookieAccountsPanel? cookieAccounts;
    TableLayoutPanel? shellLayout, contentBody;
    WallpaperPanel? sidebarHost, imageHost;
    readonly BrandPicture brandPicture = new() { DecorativeMotion = true };
    readonly List<Bitmap> appearanceImages = [];
    Icon? ownIcon, ownTrayIcon;
    LabButton? themeToggle;
    string desktopIconPath = "", lastDesktopChoice = "";
    bool sidebarOnRight;
    readonly string initialPage;
    internal AntiAfkPanel? AfkPanel => afkPanel;

    public MainForm(bool preview = false, SessionController? session = null, string initialPage = "overview", Func<int>? guardClientCount = null, bool autoSession = false)
    {
        this.preview = preview;
        this.initialPage = initialPage;
        SuspendLayout();
        limiter = new ClientResourceLimits(Log);
        Text = preview ? "Roblox Multi Lab • Xem thử giao diện mới" : "Roblox Multi Lab";
        Font = LabTheme.Body; ForeColor = LabTheme.Text; BackColor = LabTheme.Background;
        ClientSize = new Size(1320, 900); MinimumSize = new Size(1160, 820);
        StartPosition = FormStartPosition.CenterScreen; AutoScaleMode = AutoScaleMode.Dpi;
        DoubleBuffered = true;
        dataFolder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "RobloxMultiLabCSharp");
        Directory.CreateDirectory(dataFolder);
        try { string layoutPath = Path.Combine(dataFolder, "sidebar-side.txt"); sidebarOnRight = File.Exists(layoutPath) && new FileInfo(layoutPath).Length < 32 && File.ReadAllText(layoutPath).Trim() == "right"; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        logPath = Path.Combine(dataFolder, "session-" + DateTime.Now.ToString("yyyyMMdd-HHmmss") + "-" + Environment.ProcessId + ".log");
        controller = session ?? new SessionController(mode => InstanceGuard.Acquire(mode, "ROBLOX_singletonMutex", "ROBLOX_singletonEvent"), () =>
        {
            var held = InstanceGuard.AcquireAvailableMutex("ROBLOX_singletonMutex");
            Log("LIVE_GUARD_ACQUIRED source=" + held.Source); return held;
        });
        monitor = new ClientMonitor(Log);
        this.guardClientCount = guardClientCount ?? (() => monitor.ScanRoblox().Count);
        BuildShell(); BuildTray(); UiRendering.BufferTree(this);
        LabTheme.Changed += ThemeChanged;
        ApplyAppearance(AppearanceStore.Current().LoadOrDefault());
        timer.Tick += (_, _) => RefreshClients();
        sizeKeeper.Tick += (_, _) => { if (!preview) WindowSizing.MaintainRequested(Log); };
        Shown += (_, _) => { Log("APP_START v" + Application.ProductVersion + " preview=" + preview); if (!preview && autoSession) { controller.ArmDefault(this.guardClientCount()); Log("AUTO_SESSION mode=" + controller.Mode); } RefreshClients(); timer.Start(); if (!preview) sizeKeeper.Start(); };
        Resize += (_, _) => { timer.Interval = WindowState == FormWindowState.Minimized ? 5000 : 1200; UpdatePictures(); };
        Move += (_, _) => UpdatePictures();
        VisibleChanged += (_, _) => { timer.Interval = Visible && WindowState != FormWindowState.Minimized ? 1200 : 5000; UpdatePictures(); };
        FormClosing += async (_, e) =>
        {
            if (!preview && e.CloseReason == CloseReason.UserClosing && controller.MustKeepRunning(this.guardClientCount()))
            {
                e.Cancel = true; exitRequested = false; HideToTray();
                Toast("Còn Roblox đang chạy. Tool giữ phiên trong khay; kết thúc các game trước khi thoát hoặc cập nhật tool.");
                Log("EXIT_DEFERRED reason=active_clients_guard_held"); return;
            }
            if (!exitRequested && !preview && closeToTray.Checked && e.CloseReason == CloseReason.UserClosing)
            { e.Cancel = true; HideToTray(); return; }
            if ((afkPanel != null || autoClickPanel != null || cookieAccounts?.Busy == true) && !afkShutdownComplete)
            {
                e.Cancel = true;
                if (shutdownPending) return;
                shutdownPending = true; Enabled = false;
                if (cookieAccounts != null) await cookieAccounts.ShutdownAsync();
                if (afkPanel != null) await afkPanel.ShutdownAsync();
                if (autoClickPanel != null) await autoClickPanel.ShutdownAsync();
                afkShutdownComplete = true;
                // Re-enter closing after the first FormClosing event has returned.
                BeginInvoke(() => Close());
            }
        };
        FormClosed += (_, _) =>
        {
            operationLifetime.Cancel(); operationLifetime.Dispose(); avatars.Dispose();
            guestSession.Dispose();
            timer.Stop(); sizeKeeper.Stop(); sizeKeeper.Dispose(); foreach (var picture in pictures.Values) picture.Dispose(); pictures.Clear();
            LabTheme.Changed -= ThemeChanged;
            limiter.Dispose(); tray.Visible = false; tray.ContextMenuStrip?.Dispose(); tray.Dispose(); tips.Dispose(); controller.Dispose(); monitor.Dispose(); timer.Dispose();
            ownIcon?.Dispose(); ownTrayIcon?.Dispose(); foreach (var image in appearanceImages) image.Dispose(); appearanceImages.Clear();
        };
        ResumeLayout(true); UpdateStatus();
    }
    protected override void OnHandleCreated(EventArgs e)
    {
        base.OnHandleCreated(e);
        UpdateDarkTitle();
    }
    void UpdateDarkTitle() { if (IsHandleCreated) { int dark = LabTheme.IsLight ? 0 : 1; DwmSetWindowAttribute(Handle, 20, ref dark, sizeof(int)); } }
    void ThemeChanged()
    {
        UpdateDarkTitle(); if (themeToggle != null) themeToggle.Text = LabTheme.IsLight ? "◐  Chuyển tông tối" : "◑  Chuyển tông sáng";
        sidebarHost?.Invalidate(true); imageHost?.Invalidate(true);
    }
    void ApplyAppearance(AppearanceSettings settings)
    {
        settings.Validate();
        UiMotion.Configure(settings.MotionEnabled, settings.MotionLevel);
        if (LabTheme.IsLight != (settings.Theme == "light") || LabTheme.AccentName != settings.Accent) LabTheme.SetAppearance(settings.Theme == "light", settings.Accent);
        var store = AppearanceStore.Current(); var loaded = new List<Bitmap>();
        Bitmap? Read(string slot, int max)
        {
            try { var image = store.Read(settings.Image(slot), max); if (image != null) loaded.Add(image); return image; }
            catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { Log("APPEARANCE_IMAGE_FAILED slot=" + slot); return null; }
        }
        var fallback = AppearanceImages.DefaultLogo(); loaded.Add(fallback);
        var appImage = Read("app", 512) ?? fallback;
        var trayImage = Read("tray", 256) ?? appImage;
        var logo = Read("logo", 256) ?? appImage;
        var nextIcon = AppearanceImages.Icon(appImage, 64, settings.Image("app").Fit);
        var nextTray = AppearanceImages.Icon(trayImage, 32, settings.Image("tray").File.Length == 0 ? settings.Image("app").Fit : settings.Image("tray").Fit);
        var oldIcon = ownIcon; var oldTray = ownTrayIcon; Icon = ownIcon = nextIcon; tray.Icon = ownTrayIcon = nextTray; oldIcon?.Dispose(); oldTray?.Dispose();
        brandPicture.Artwork = logo; brandPicture.Fit = settings.Image("logo").File.Length == 0 ? settings.Image("app").Fit : settings.Image("logo").Fit; brandPicture.Invalidate();
        if (sidebarHost != null) { sidebarHost.Artwork = Read("sidebar", 1600); sidebarHost.Placement = settings.Image("sidebar"); sidebarHost.Invalidate(true); }
        if (imageHost != null) { imageHost.Artwork = Read("background", 1600); imageHost.Placement = settings.Image("background"); imageHost.Invalidate(true); }
        foreach (var image in appearanceImages) image.Dispose(); appearanceImages.Clear(); appearanceImages.AddRange(loaded);
        if (!preview)
        {
            try
            {
                string choice = settings.Image("app").File + ":" + settings.Image("app").Fit;
                if (desktopIconPath.Length == 0 || choice != lastDesktopChoice)
                {
                    Directory.CreateDirectory(store.ImagesPath);
                    desktopIconPath = Path.Combine(store.ImagesPath, settings.Image("app").File.Length == 0 ? "default-app.ico" : "icon-" + Guid.NewGuid().ToString("N") + ".ico");
                    if (settings.Image("app").File.Length == 0) { if (!File.Exists(desktopIconPath)) File.WriteAllBytes(desktopIconPath, AppearanceImages.DefaultIcon()); }
                    else AppearanceImages.ExportIcon(appImage, desktopIconPath, settings.Image("app").Fit);
                    lastDesktopChoice = choice;
                }
                AppShortcuts.Update(desktopIconPath, false);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException or InvalidOperationException) { Log("APPEARANCE_SHORTCUT_FAILED type=" + ex.GetType().Name); }
        }
    }
    void UpdateDesktopShortcut()
    {
        if (preview) return;
        AppShortcuts.Update(desktopIconPath, true);
    }
    internal bool SidebarOnRight => sidebarOnRight;
    internal void SetSidebarSide(bool right, bool persist = false)
    {
        sidebarOnRight = right;
        if (shellLayout == null || sidebarHost == null || contentBody == null) return;
        shellLayout.SuspendLayout();
        shellLayout.ColumnStyles[0].SizeType = right ? SizeType.Percent : SizeType.Absolute;
        shellLayout.ColumnStyles[0].Width = right ? 100 : 216;
        shellLayout.ColumnStyles[1].SizeType = right ? SizeType.Absolute : SizeType.Percent;
        shellLayout.ColumnStyles[1].Width = right ? 216 : 100;
        shellLayout.SetCellPosition(sidebarHost, new(right ? 1 : 0, 0));
        shellLayout.SetCellPosition(contentBody, new(right ? 0 : 1, 0));
        shellLayout.ResumeLayout(true); LayoutCards();
        if (persist)
        {
            try { File.WriteAllText(Path.Combine(dataFolder, "sidebar-side.txt"), right ? "right" : "left"); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Đã đổi vị trí menu nhưng chưa lưu được lựa chọn."); }
        }
    }
    protected override void OnHandleDestroyed(EventArgs e)
    {
        foreach (var picture in pictures.Values) picture.Dispose(); pictures.Clear();
        base.OnHandleDestroyed(e);
    }

    void BuildShell()
    {
        shellLayout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = Padding.Empty };
        shellLayout.ColumnStyles.Add(new(SizeType.Absolute, 216)); shellLayout.ColumnStyles.Add(new(SizeType.Percent, 100)); Controls.Add(shellLayout);
        sidebarHost = new WallpaperPanel { Dock = DockStyle.Fill, BackColor = LabTheme.Sidebar, Margin = Padding.Empty, AccessibleName = "Thanh điều hướng" };
        brandPicture.SetBounds(20, 27, 42, 42); brandPicture.AccessibleName = "Logo Multi Lab";
        var brand = LabTheme.Label("Multi Lab", new Font("Segoe UI Semibold", 17)); brand.SetBounds(72, 28, 130, 42);
        var tagline = LabTheme.Label("Quản lý cửa sổ Roblox", LabTheme.Small, LabTheme.Muted); tagline.SetBounds(24, 75, 175, 24);
        var section = LabTheme.Label("KHÔNG GIAN LÀM VIỆC", new Font("Segoe UI", 8), LabTheme.Muted); section.SetBounds(24, 128, 180, 22);
        var sparkles = new SidebarSparkles { Bounds = new Rectangle(18, 104, 180, 14) };
        sidebarHost.Controls.AddRange([brandPicture, brand, tagline, section, sparkles]);
        string[] keys = ["overview", "accounts", "resources", "afk", "click", "connection", "settings", "logs"];
        string[] names = ["Tổng quan", "Kho tài khoản", "Hiệu năng", "Anti-AFK", "Auto Click", "Kết nối / CAPTCHA", "Thiết lập", "Nhật ký"];
        for (int i = 0; i < keys.Length; i++)
        {
            string key = keys[i]; var button = LabTheme.Button(names[i], false, 184);
            button.SetBounds(16, 166 + i * 52, 184, 42); button.TextAlign = ContentAlignment.MiddleLeft;
            button.Click += (_, _) => ShowPage(key); navigation.Add(key, button); sidebarHost.Controls.Add(button);
        }
        var bottom = new Panel { Dock = DockStyle.Bottom, Height = 196 };
        sidebarMode.SetBounds(24, 8, 175, 28);
        var theme = LabTheme.Button(LabTheme.IsLight ? "◐  Chuyển tông tối" : "◑  Chuyển tông sáng", false, 184);
        themeToggle = theme;
        theme.SetBounds(16, 48, 184, 37); theme.AccessibleName = "Đổi giao diện sáng tối";
        theme.Click += (_, _) =>
        {
            try { LabTheme.SetLight(!LabTheme.IsLight, persist: !preview); theme.Text = LabTheme.IsLight ? "◐  Chuyển tông tối" : "◑  Chuyển tông sáng"; UpdateDarkTitle(); }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { Toast("Đã đổi giao diện nhưng chưa lưu được lựa chọn."); }
        };
        var hide = LabTheme.Button("Ẩn tool vào khay", false, 184); hide.SetBounds(16, 96, 184, 37); hide.Click += (_, _) => HideToTray();
        var version = LabTheme.Label("Phiên bản " + Application.ProductVersion.Split('+')[0], LabTheme.Small, LabTheme.Muted); version.SetBounds(24, 150, 180, 25);
        bottom.Controls.AddRange([sidebarMode, theme, hide, version]); sidebarHost.Controls.Add(bottom); shellLayout.Controls.Add(sidebarHost, 0, 0);
        contentBody = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 3, Padding = new(26, 26, 26, 12), Margin = Padding.Empty };
        contentBody.RowStyles.Add(new(SizeType.Absolute, 83)); contentBody.RowStyles.Add(new(SizeType.Percent, 100)); contentBody.RowStyles.Add(new(SizeType.Absolute, 30)); shellLayout.Controls.Add(contentBody, 1, 0);
        var header = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        pageTitle.SetBounds(0, 0, 580, 41); pageSubtitle.SetBounds(2, 46, 710, 25);
        var actions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 188, Padding = new(0, 8, 0, 0) };
        addClient.Click += (_, _) => OpenGuest(); actions.Controls.Add(addClient);
        header.Controls.AddRange([pageTitle, pageSubtitle, actions, pageAccent]); contentBody.Controls.Add(header);
        header.SizeChanged += (_, _) => pageTitle.Width = pageSubtitle.Width = Math.Max(200, header.ClientSize.Width - 205);
        var host = imageHost = new WallpaperPanel { Dock = DockStyle.Fill, Margin = Padding.Empty, BackColor = LabTheme.Background }; contentBody.Controls.Add(host);
        pages.Add("overview", BuildOverview()); pages.Add("resources", BuildResources()); pages.Add("afk", BuildAntiAfk());
        pages.Add("settings", BuildSettings()); pages.Add("logs", BuildLogs());
        pages.Add("click", new Panel());
        var connection = new Panel(); connection.Controls.Add(new ConnectionPanel(preview, Log)); pages.Add("connection", connection);
        pages.Add("accounts", BuildAccounts());
        foreach (var page in pages.Values) { page.Visible = false; page.Dock = DockStyle.Fill; TransparentLayouts(page); host.Controls.Add(page); }
        var statusBar = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        footer.Dock = DockStyle.Fill; updated.Dock = DockStyle.Right; updated.Width = 158; updated.TextAlign = ContentAlignment.MiddleRight;
        statusBar.Controls.AddRange([footer, updated]); contentBody.Controls.Add(statusBar);
        SetSidebarSide(sidebarOnRight); ShowPage(initialPage);
    }

    Panel BuildOverview()
    {
        var layout = new TableLayoutPanel { ColumnCount = 1, RowCount = 5, Margin = Padding.Empty };
        layout.RowStyles.Add(new(SizeType.Absolute, 80)); layout.RowStyles.Add(new(SizeType.Absolute, 104));
        layout.RowStyles.Add(new(SizeType.Absolute, 58)); layout.RowStyles.Add(new(SizeType.Percent, 100)); layout.RowStyles.Add(new(SizeType.Absolute, 0));
        var banner = new LabPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 13), Padding = new Padding(16, 8, 16, 8) };
        var stripe = new Panel { Dock = DockStyle.Left, Width = 3, BackColor = LabTheme.Accent };
        var bannerText = new Panel { Dock = DockStyle.Fill, Padding = new Padding(12, 0, 0, 0) };
        status.Dock = DockStyle.Top; status.Height = 26; detail.Dock = DockStyle.Fill;
        bannerText.Controls.Add(detail); bannerText.Controls.Add(status);
        banner.Controls.Add(bannerText); banner.Controls.Add(stripe); layout.Controls.Add(banner);
        var metrics = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = Padding.Empty };
        foreach (var metric in new[] { running, resident, committed })
        { metrics.ColumnStyles.Add(new(SizeType.Percent, 33.333f)); metric.Dock = DockStyle.Fill; metric.Margin = new Padding(0, 0, 12, 12); metrics.Controls.Add(metric); }
        committed.Margin = new Padding(0, 0, 0, 12); layout.Controls.Add(metrics);
        var line = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = new Padding(0, 6, 0, 12) };
        clientCount.Dock = DockStyle.Fill; clientCount.TextAlign = ContentAlignment.MiddleLeft;
        var clientActions = new FlowLayoutPanel { Dock = DockStyle.Right, Width = 315, WrapContents = false, Margin = Padding.Empty, Padding = Padding.Empty };
        var refresh = LabTheme.Button("Làm mới", false, 103); refresh.Height = 36; refresh.Margin = new Padding(0, 0, 12, 0); refresh.Click += (_, _) => RefreshClients();
        closeAllClients.Dock = DockStyle.None; closeAllClients.Height = 36; closeAllClients.Margin = Padding.Empty;
        closeAllClients.Enabled = !preview; closeAllClients.Click += async (_, _) => await CloseAllAsync();
        clientActions.Controls.AddRange([refresh, closeAllClients]); line.Controls.AddRange([clientCount, clientActions]); layout.Controls.Add(line);
        clientFlow.SizeChanged += (_, _) => LayoutCards(); clientFlow.Scroll += (_, _) => UpdatePictures(); layout.Controls.Add(clientFlow);
        var emptyIcon = LabTheme.Label("▧", new Font("Segoe UI", 44), LabTheme.Muted); emptyIcon.SetBounds(24, 22, 140, 90);
        var emptyTitle = LabTheme.Label("Sẵn sàng cho phiên chơi mới", new Font("Segoe UI Semibold", 19)); emptyTitle.SetBounds(170, 35, 650, 45);
        var emptyBody = LabTheme.Label("Phiên nhiều cửa sổ tự chuẩn bị khi mở tool. Thêm tài khoản bằng cookie để bắt đầu.", LabTheme.Body, LabTheme.Muted); emptyBody.SetBounds(172, 84, 740, 30);
        var setup = LabTheme.Button("Mở kho tài khoản", true, 190); setup.SetBounds(172, 133, 190, 40); setup.Click += (_, _) => ShowPage("accounts");
        emptyClients.Controls.AddRange([emptyIcon, emptyTitle, emptyBody, setup]); clientFlow.Controls.Add(emptyClients);
        emptyClients.SizeChanged += (_, _) => { emptyTitle.Width = emptyBody.Width = Math.Max(200, emptyClients.Width - 190); emptyBody.Height = 48; setup.Top = 143; };
        var guide = new LabPanel { Dock = DockStyle.Fill, Margin = new Padding(0, 7, 0, 0) };
        var guideTitle = LabTheme.Label(preview ? "Giao diện mới, phiên chơi hiện tại được giữ nguyên" : "Bắt đầu một phiên nhiều cửa sổ", LabTheme.Bold);
        guideTitle.SetBounds(16, 10, 850, 23); guideTitle.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        var guideBody = LabTheme.Label(preview ? "Đây là bản xem thử riêng. Tiếp tục dùng tool cũ để mở thêm client trong lượt chơi này." : "Bật phiên trước client đầu tiên  →  Thêm cửa sổ  →  Tự đăng nhập trong Roblox. Giữ Multi Lab mở khi chơi.", LabTheme.Small, LabTheme.Muted);
        guideBody.SetBounds(16, 36, 850, 26); guideBody.Anchor = guideTitle.Anchor;
        guide.Controls.AddRange([guideTitle, guideBody]); layout.Controls.Add(guide); return layout;
    }

    Panel BuildAntiAfk()
    {
        var page = new Panel();
        if (preview)
        {
            var note = LabTheme.Label("Anti-AFK tích hợp trong cửa sổ chính, dùng chung một tiến trình và biểu tượng khay.\nBản xem thử chỉ đọc; mở Run.cmd để chọn client và bật anti-AFK.", LabTheme.Body, LabTheme.Muted);
            note.Dock = DockStyle.Fill; page.Controls.Add(note);
        }
        return page;
    }
    internal void OpenAfk(bool? experimental = null)
    {
        if (preview) return;
        ShowFromTray(); ShowPage("afk");
        if (experimental.HasValue) afkPanel!.SelectMode(experimental.Value);
    }
    void EnsureAfk()
    {
        if (preview || afkPanel != null) return;
        afkPanel = new AntiAfkPanel(); afkPanel.HideRequested += HideToTray;
        afkPanel.Starting += () => autoClickPanel?.StopFromHost();
        pages["afk"].Controls.Add(afkPanel);
        Log("AFK_INTEGRATED pid=" + Environment.ProcessId);
    }
    void EnsureClick()
    {
        if (autoClickPanel != null) return;
        autoClickPanel = new AutoClickPanel(preview); autoClickPanel.Starting += () => afkPanel?.StopFromHost();
        pages["click"].Controls.Add(autoClickPanel);
        Log("AUTO_CLICK_INTEGRATED pid=" + Environment.ProcessId);
    }
    Panel BuildResources()
    {
        var panel = new Panel();
        resources.Dock = DockStyle.Fill; resources.ReadOnly = true; resources.AllowUserToAddRows = resources.AllowUserToDeleteRows = false;
        resources.RowHeadersVisible = false; resources.AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill;
        resources.BackgroundColor = LabTheme.Surface; resources.BorderStyle = BorderStyle.None; resources.GridColor = LabTheme.Stroke;
        resources.DefaultCellStyle = new() { BackColor = LabTheme.Surface, ForeColor = LabTheme.Text, SelectionBackColor = LabTheme.AccentDim, SelectionForeColor = LabTheme.Text, Padding = new Padding(10, 5, 6, 5) };
        resources.ColumnHeadersDefaultCellStyle = new() { BackColor = LabTheme.Raised, ForeColor = LabTheme.Muted, Font = LabTheme.Bold, Padding = new Padding(10, 0, 0, 0) };
        resources.EnableHeadersVisualStyles = false; resources.ColumnHeadersHeight = 44; resources.RowTemplate.Height = 43;
        resources.SelectionMode = DataGridViewSelectionMode.FullRowSelect; resources.MultiSelect = true;
        resources.AccessibleName = "Client và giới hạn phần cứng";
        foreach (string column in new[] { "PID", "CPU", "RAM riêng", "RAM tổng", "Cấp phát", "Kích thước", "Cửa sổ", "Giới hạn" }) resources.Columns.Add(column, column);
        resourceTools = new ResourceToolsPanel(limiter, resources,
            () => resources.SelectedRows.Cast<DataGridViewRow>().Select(row => row.Tag).OfType<PerformanceRow>().ToArray(),
            () => resources.Rows.Cast<DataGridViewRow>().Select(row => row.Tag).OfType<PerformanceRow>().ToArray(),
            Log, () => { using var form = new MemoryForm(); form.ShowDialog(this); }, preview);
        panel.Controls.Add(resourceTools); return panel;
    }

    Panel BuildSettings()
    {
        var panel = new Panel { AutoScroll = true };
        var flow = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, FlowDirection = FlowDirection.TopDown, WrapContents = false };
        panel.Controls.Add(flow);
        var appearanceCard = new LabPanel { Width = 890, Height = 690, Padding = new(0), Margin = new Padding(0, 0, 0, 18) };
        var appearancePanel = new AppearancePanel(preview, ApplyAppearance, UpdateDesktopShortcut) { Dock = DockStyle.Fill }; appearanceCard.Controls.Add(appearancePanel); flow.Controls.Add(appearanceCard);
        var session = new LabPanel { Width = 890, Height = 355, Margin = new Padding(0, 0, 0, 18) };
        var title = LabTheme.Label("Phiên nhiều cửa sổ", LabTheme.Bold); title.SetBounds(18, 16, 800, 28);
        var explain = LabTheme.Label("Tự bật khi khởi động Multi Lab. Chỉ dùng cơ chế giữ tên Event; không cần chọn chế độ. Nếu game có trước tool, phiên sẽ chờ bạn kết thúc game.", LabTheme.Small, LabTheme.Muted); explain.SetBounds(18, 51, 845, 45);
        arm.Text = "Thử bật lại phiên"; arm.SetBounds(18, 116, 185, 40); stop.SetBounds(214, 116, 132, 40);
        arm.Click += (_, _) => { if (!preview) { controller.ArmDefault(guardClientCount()); Log("ARM mode=" + controller.Mode); RefreshClients(); } };
        stop.Click += (_, _) =>
        {
            if (cookieLaunchPending) { Toast("Đang mở account; hãy hủy hàng đợi và chờ trước khi dừng phiên."); return; }
            if (preview) return;
            if (!controller.TryStop(guardClientCount()))
            {
                Log("STOP_DEFERRED reason=active_clients_guard_held");
                Toast("Còn Roblox đang chạy. Kết thúc các game trước khi dừng phiên để tránh làm client khác tự thoát."); return;
            }
            Log("STOP"); UpdateStatus();
        };
        var scope = LabTheme.Label("Giữ tool trong khay khi còn game. Dừng phiên chỉ được thực hiện khi các client đã đóng.", LabTheme.Small, LabTheme.Muted); scope.SetBounds(18, 178, 845, 42);
        session.Controls.AddRange([title, explain, arm, stop, scope]); flow.Controls.Add(session);
        var savedLogin = LabTheme.Button("Mở bằng phiên đã lưu", false, 240); savedLogin.SetBounds(18, 245, 240, 36); savedLogin.Enabled = !preview;
        savedLogin.Click += (_, _) => { if (!preview) { if (guestSession.Active) Toast("Đang bảo vệ cửa sổ trống. Kết thúc các client trước khi dùng lại phiên đã lưu."); else OpenNative(); } };
        var guestNote = LabTheme.Label("Thêm cửa sổ: thử mở đăng nhập trống bằng khóa dữ liệu chung. Giữ tool mở; phiên mới chưa được lưu riêng để reconnect. Khóa được gỡ khi mọi client đã đóng.", LabTheme.Small, LabTheme.Muted); guestNote.SetBounds(18, 293, 845, 48);
        session.Controls.AddRange([savedLogin, guestNote]);
        var afk = new LabPanel { Width = 890, Height = 155, Margin = new Padding(0, 0, 0, 18) };
        var afkTitle = LabTheme.Label("Anti-AFK khi treo máy", LabTheme.Bold); afkTitle.SetBounds(18, 14, 800, 26);
        var afkText = LabTheme.Label("Chọn client ngay trong trang Anti-AFK. Chạy chung tiến trình, dùng chung biểu tượng khay; mặc định tắt.", LabTheme.Small, LabTheme.Muted); afkText.SetBounds(18, 47, 845, 40);
        var afkOpen = LabTheme.Button("Mở bảng Anti-AFK", false, 195); afkOpen.SetBounds(18, 101, 195, 36); afkOpen.Enabled = !preview;
        afkOpen.Click += (_, _) => OpenAfk(false);
        var afkBackground = LabTheme.Button("Thử nền không focus", false, 215); afkBackground.SetBounds(225, 101, 215, 36); afkBackground.Enabled = !preview;
        afkBackground.Click += (_, _) => OpenAfk(true);
        afk.Controls.AddRange([afkTitle, afkText, afkOpen, afkBackground]); flow.Controls.Add(afk);
        var app = new LabPanel { Width = 890, Height = 236, Margin = new Padding(0, 0, 0, 18) };
        var appTitle = LabTheme.Label("Cửa sổ Multi Lab", LabTheme.Bold); appTitle.SetBounds(18, 15, 800, 27);
        closeToTray.SetBounds(18, 57, 600, 30);
        if (preview) { closeToTray.Checked = false; closeToTray.Enabled = false; closeToTray.Text = "Nút X đóng bản xem thử"; }
        var positionLabel = LabTheme.Label("Vị trí thanh điều hướng", LabTheme.Small, LabTheme.Muted); positionLabel.SetBounds(18, 103, 200, 24);
        var position = new LabComboBox { Width = 210, AccessibleName = "Vị trí sidebar" }; position.Items.AddRange(["Bên trái", "Bên phải"]); position.SelectedIndex = sidebarOnRight ? 1 : 0; position.SetBounds(230, 98, 210, 34);
        position.SelectedIndexChanged += (_, _) => SetSidebarSide(position.SelectedIndex == 1, persist: !preview);
        var appNote = LabTheme.Label(preview ? "Bản xem thử không lưu thay đổi bố cục. Nút X đóng bản xem thử." : "Sidebar có thể đặt ở hai bên. Đổi vị trí hoặc ẩn tool vẫn giữ phiên chơi và lịch Anti-AFK.", LabTheme.Small, LabTheme.Muted); appNote.SetBounds(18, 158, 845, 48);
        app.Controls.AddRange([appTitle, closeToTray, positionLabel, position, appNote]); flow.Controls.Add(app);
        var info = new LabPanel { Width = 890, Height = 125 };
        var infoTitle = LabTheme.Label("Đăng nhập trực tiếp trong Roblox", LabTheme.Bold); infoTitle.SetBounds(18, 15, 820, 27);
        var infoBody = LabTheme.Label("Thêm tài khoản bằng cookie, lưu tên và avatar vào danh sách. Chọn acc để Đăng nhập hoặc mở lần lượt tất cả. Thêm cửa sổ vẫn mở đăng nhập trống. Chưa tự reconnect.", LabTheme.Small, LabTheme.Muted); infoBody.SetBounds(18, 53, 845, 55);
        info.Controls.AddRange([infoTitle, infoBody]); flow.Controls.Add(info);
        foreach (Control card in flow.Controls)
        foreach (Control child in card.Controls)
            if (child is Label && !ReferenceEquals(child, positionLabel)) child.Anchor = AnchorStyles.Left | AnchorStyles.Top | AnchorStyles.Right;
        panel.SizeChanged += (_, _) => { foreach (Control card in flow.Controls) card.Width = Math.Max(690, panel.ClientSize.Width - 22); };
        return panel;
    }
    static void TransparentLayouts(Control control)
    {
        if (control is LabPanel or DataGridView or NativeAccountsPanel or AppearancePanel) return;
        if (control is Panel or UserControl) control.BackColor = Color.Transparent;
        foreach (Control child in control.Controls) TransparentLayouts(child);
    }

    Panel BuildLogs()
    {
        var panel = new Panel(); var tools = new FlowLayoutPanel { Dock = DockStyle.Top, Height = 62, FlowDirection = FlowDirection.RightToLeft };
        var copy = LabTheme.Button("Sao chép nhật ký", false, 170); copy.Click += (_, _) => { try { Clipboard.SetText(string.Join(Environment.NewLine, lines)); Toast("Đã sao chép nhật ký."); } catch (Exception ex) { Log("COPY_FAILED type=" + ex.GetType().Name); } };
        var folder = LabTheme.Button("Mở thư mục log", false, 165); folder.Click += (_, _) => Open(dataFolder); tools.Controls.AddRange([copy, folder]);
        journal.Dock = DockStyle.Fill; journal.Multiline = true; journal.ReadOnly = true; journal.WordWrap = false;
        journal.ScrollBars = ScrollBars.Both; journal.BorderStyle = BorderStyle.None; journal.BackColor = LabTheme.Surface; journal.ForeColor = LabTheme.Muted; journal.Font = new Font("Consolas", 9);
        journal.AccessibleName = "Nhật ký trạng thái Multi Lab";
        panel.Controls.Add(journal); panel.Controls.Add(tools); return panel;
    }

    void BuildTray()
    {
        var menu = new LabContextMenu(); menu.Items.Add("Mở Multi Lab", null, (_, _) => ShowFromTray());
        var afkItem = menu.Items.Add("Mở Anti-AFK", null, (_, _) => OpenAfk()); afkItem.Enabled = !preview;
        var afkStop = menu.Items.Add("Dừng Anti-AFK", null, (_, _) => afkPanel?.StopFromHost()); afkStop.Enabled = !preview;
        menu.Items.Add("Mở Auto Click", null, (_, _) => { ShowFromTray(); ShowPage("click"); });
        var clickStop = menu.Items.Add("Dừng Auto Click · F9", null, (_, _) => autoClickPanel?.StopFromHost()); clickStop.Enabled = !preview;
        menu.Items.Add("Làm mới danh sách", null, (_, _) => RefreshClients()); menu.Items.Add(new ToolStripSeparator());
        menu.Items.Add("Thoát tool", null, (_, _) => RequestExit());
        tray.Icon = SystemIcons.Application; tray.ContextMenuStrip = menu; tray.Text = "Roblox Multi Lab"; tray.Visible = true;
        tray.DoubleClick += (_, _) => ShowFromTray();
    }
    internal void HideToTray() { Hide(); Toast("Tool đang chạy trong khay hệ thống."); Log("APP_HIDDEN_TO_TRAY"); }
    internal void ShowFromTray() { Show(); if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal; Activate(); RefreshClients(); }
    internal void RequestExit() { exitRequested = true; Close(); }
    internal void ActivatePage(AppPage page)
    {
        if (shutdownPending) return;
        if (page is AppPage.Afk or AppPage.BackgroundAfk) OpenAfk(page == AppPage.BackgroundAfk);
        else { ShowFromTray(); ShowPage(page == AppPage.AutoClick ? "click" : page == AppPage.Resources ? "resources" : page == AppPage.Accounts ? "accounts" : page == AppPage.Settings ? "settings" : "overview"); }
    }
    void ShowPage(string name)
    {
        bool animatePage = currentPage != name && IsHandleCreated;
        if (name == "afk") EnsureAfk();
        if (name == "click") EnsureClick();
        if (name == "accounts") cookieAccounts?.Reload();
        currentPage = name;
        addClient.Visible = name != "accounts";
        imageHost?.SuspendLayout();
        try
        {
            foreach (var pair in pages) if (pair.Key != name) pair.Value.Visible = false;
            if (pages.TryGetValue(name, out var page)) { page.Visible = true; page.BringToFront(); }
        }
        finally { imageHost?.ResumeLayout(true); }
        foreach (var pair in navigation) { pair.Value.Selected = pair.Key == name; pair.Value.Invalidate(); }
        (pageTitle.Text, pageSubtitle.Text) = name switch
        {
            "resources" => ("Hiệu năng & tối ưu", "Chọn một cấu hình để áp dụng cho tất cả client, gồm MAIN"),
            "accounts" => ("Kho tài khoản", "Lưu phiên cookie có mã hóa · chọn account rồi mở Roblox khi cần"),
            "afk" => ("Anti-AFK", "Chạy trong tool · một tiến trình · một biểu tượng khay"),
            "click" => ("Auto Click", "Bấm theo thứ tự điểm đã chọn · dùng chuột thật · F9 để dừng"),
            "connection" => ("Kết nối & CAPTCHA", "Kiểm tra và hỗ trợ DNS ngay trong tool · giữ IP hiện tại"),
            "settings" => ("Thiết lập", "Phiên nhiều cửa sổ và hành vi của tool"),
            "logs" => ("Nhật ký", "Trạng thái ứng dụng được lưu trên máy này"),
            _ => ("Cửa sổ Roblox", "Các phiên đang chạy trên máy của bạn")
        };
        if (animatePage && UiMotion.Expanded)
        {
            pageAccent.Play();
            pageTitle.ForeColor = LabTheme.Muted;
            UiMotion.Animate(pageTitle, t => pageTitle.ForeColor = UiMotion.Blend(LabTheme.Muted, LabTheme.Text, t), 220, "page-title");
        }
        UpdatePictures();
    }
    void Open(string destination)
    {
        try { Process.Start(new ProcessStartInfo(destination) { UseShellExecute = true }); }
        catch (Exception ex) { Log("OPEN_FAILED type=" + ex.GetType().Name); Toast("Chưa mở được mục đã chọn."); }
    }
    void OpenNative()
    {
        if (preview) return;
        if (cookieLaunchPending) { Toast("Đang chờ client đăng nhập ổn định. Chưa mở cửa sổ khác."); return; }
        try { int pid = NativeClientLogin.Open(() => controller.State, () => GraphicsSettings.ForCurrentUser().PrepareLaunch()); Log("NATIVE_OPEN pid=" + pid + " credentials=false guard=" + controller.State); RefreshClients(); }
        catch (AccountException ex) { Log("NATIVE_OPEN_REFUSED code=" + ex.Code); Toast(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException or System.Text.Json.JsonException or System.Xml.XmlException)
        { Log("NATIVE_OPEN_FAILED type=" + ex.GetType().Name); Toast("Chưa mở được Roblox. Xem nhật ký để kiểm tra."); }
    }
    Panel BuildAccounts()
    {
        var root = new Panel();
        cookieAccounts = new CookieAccountsPanel(preview, cookieVault, OpenSavedCookieAsync, PauseInputForLoginAsync, preview ? null : avatars, ValidateBatchClients);
        root.Controls.Add(cookieAccounts); return root;
    }
    async Task PauseInputForLoginAsync()
    {
        if (autoClickPanel != null) await autoClickPanel.StopForLoginAsync();
        if (afkPanel != null) await afkPanel.StopForLoginAsync();
        if (IsDisposed || Disposing || shutdownPending) throw new OperationCanceledException();
    }
    async Task<(int Pid, string User)> OpenSavedCookieAsync(Guid id, CancellationToken token)
    {
        if (preview) throw new AccountException("Bản xem trước không đăng nhập.");
        if (cookieLaunchPending) throw new AccountException("Đang chờ client trước ổn định. Chưa mở thêm account.", "COOKIE_LAUNCH_BUSY");
        cookieLaunchPending = true;
        using var startupLease = guestSession.KeepDuringLaunch();
        try
        {
            if (closingClients) throw new AccountException("Đang đóng các client. Chưa mở account mới.", "COOKIE_CLOSING_BATCH");
            await PauseInputForLoginAsync(); token.ThrowIfCancellationRequested();
            bool holding = controller.State == RunState.Holding;
            CookieTicketLaunch.RequireReady(guardClientCount(), controller.State);
            var requested = cookieVault.Get(id);
            foreach (var known in launchedAccounts.Where(p => p.Value.UserId == requested.UserId).ToArray())
            {
                try { using var existing = Process.GetProcessById(known.Key.Pid); if (!existing.HasExited && existing.StartTime.ToUniversalTime().Ticks == known.Key.Start) throw new AccountException("@" + requested.Username + " đã có client PID " + known.Key.Pid + " đang chạy.", "COOKIE_ALREADY_RUNNING"); }
                catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException) { }
            }
            var baseline = WindowsStartupProbe.Capture();
            RobloxLaunchPreflight.RequireNoInstaller(baseline.Installer);
            cookieAccounts?.SetLaunchStatus("Đang kiểm tra bản Roblox trước khi xin vé; chưa mở client…");
            var selected = await RobloxLaunchPreflight.Resolve(token);
            using (PlayerTrust.RequireRoblox(selected.Path)) { }
            Log("COOKIE_LAUNCH_BUILD production=true version=" + selected.Version);
            using var api = new CookieImportClient();
            var grant = await SavedCookieLogin.GetGrant(cookieVault, id, api, token);
            token.ThrowIfCancellationRequested();
            if (holding && controller.State != RunState.Holding)
                throw new AccountException("Phiên nhiều cửa sổ đã dừng. Chưa mở Roblox.", "COOKIE_GUARD_CHANGED");
            CookieTicketLaunch.RequireReady(guardClientCount(), controller.State);
            var current = cookieVault.Get(id);
            if (current.UserId != grant.User.Id || current.Status != "ready")
                throw new AccountException("Account trong kho đã thay đổi. Chưa mở Roblox; hãy chọn lại account.", "COOKIE_ACCOUNT_CHANGED");
            ClientStartup.RequirePreserved(WindowsStartupProbe.Capture(), baseline.Clients);
            int Start(Func<RunState> state) => CookieTicketLaunch.Open(grant, current.PlaceId, state,
                () => GraphicsSettings.ForCurrentUser().PrepareLaunch(), token, selected.Path);
            int pid = controller.State == RunState.Holding
                ? guestSession.Open(() => controller.State, launch: Start)
                : Start(() => controller.State);
            Log("COOKIE_SAVED_STARTED pid=" + pid + " account_verified_in_client=false");
            StartupProcess target;
            try { using var started = Process.GetProcessById(pid); target = new(pid, started.StartTime.ToUniversalTime().Ticks, false); }
            catch (Exception ex) when (ex is ArgumentException or System.ComponentModel.Win32Exception or InvalidOperationException)
            { throw new AccountException("Client vừa mở đã thoát hoặc chưa đọc được trạng thái. Đã dừng hàng đợi.", "COOKIE_CLIENT_EXITED"); }
            launchedAccounts[(pid, target.Started)] = current; _ = LoadClientAvatar(current.UserId);
            RefreshClients();
            cookieAccounts?.SetLaunchStatus("Đã mở PID " + pid + "; đang theo dõi cửa sổ ít nhất 20 giây trước account kế tiếp…");
            await ClientStartup.Wait(target, baseline.Clients, WindowsStartupProbe.Capture, token);
            // A transient metrics-read failure during startup must not erase the
            // account binding after the PID/start identity has been observed.
            launchedAccounts[(pid, target.Started)] = current;
            Log("COOKIE_WINDOW_STABLE pid=" + pid + " account_verified_in_client=false");
            RefreshClients(); return (pid, grant.User.Name);
        }
        catch (AccountException ex) { Log("COOKIE_SAVED_REFUSED code=" + ex.Code); throw; }
        finally { cookieLaunchPending = false; if (!IsDisposed && !Disposing) UpdateStatus(); }
    }
    void ValidateBatchClients(IReadOnlyList<int> pids)
    {
        var snapshot = WindowsStartupProbe.Capture();
        RobloxLaunchPreflight.RequireNoInstaller(snapshot.Installer);
        foreach (int pid in pids)
            if (!launchedAccounts.Keys.Any(key => key.Pid == pid && snapshot.Clients.Any(p => p.Pid == pid && p.Started == key.Start)))
                throw new AccountException("Client đã mở trước đó vừa thoát hoặc đổi tiến trình. Đã dừng đăng nhập tất cả; không mở tiếp hoặc tự thử lại.", "COOKIE_EXISTING_CLIENT_EXITED");
    }
    void OpenGuest()
    {
        if (preview) return;
        if (cookieLaunchPending) { Toast("Đang chờ client đăng nhập ổn định. Chưa mở cửa sổ khác."); return; }
        try
        {
            int pid = guestSession.Open(() => controller.State);
            Log("GUEST_NATIVE_STARTED pid=" + pid + " storage=protected credentials=false guard=" + controller.Mode + " verified=false");
            Toast("Đã khởi động client thử, chưa xác nhận màn đăng nhập. Giữ tool mở để bảo vệ dữ liệu đăng nhập chung."); RefreshClients();
        }
        catch (AccountException ex) { Log("GUEST_NATIVE_REFUSED code=" + ex.Code); Toast(ex.Message); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception or InvalidOperationException)
        { Log("GUEST_NATIVE_FAILED type=" + ex.GetType().Name); Toast("Chưa mở được cửa sổ trống. File đăng nhập có thể đang được client khác sử dụng; chưa xóa hay sửa file."); }
    }
    async Task LoadClientAvatar(long userId)
    {
        try { await avatars.Get(userId); if (!IsDisposed && !Disposing) RefreshClients(); }
        catch (Exception) { }
    }
    async void CloseClient(ClientCard card)
    {
        if (preview || closingClients || card.ProcessTarget is not { } target || !windowOperations.Add(target.Pid)) return;
        card.SetBusy(true);
        try
        {
            if (cookieAccounts != null) await cookieAccounts.StopOpeningAsync();
            if (autoClickPanel != null) await autoClickPanel.StopForLoginAsync();
            afkPanel?.PauseForClosing(new(target.Pid, target.StartTicks, IntPtr.Zero));
            var result = await ClientClosing.Close(target, operationLifetime.Token);
            if (!IsDisposed) Toast(result.ProcessExited ? "Đã kết thúc hẳn client PID " + target.Pid : "Đã gửi lệnh kết thúc PID " + target.Pid + "; chưa xác nhận tiến trình đã thoát.");
            Log("CLIENT_TERMINATE pid=" + target.Pid + " exited=" + result.ProcessExited);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { if (!IsDisposed) { Log("CLIENT_CLOSE_FAILED type=" + ex.GetType().Name); Toast("Chưa đóng được client. Phiên có thể đã đổi hoặc Windows từ chối yêu cầu."); } }
        finally { windowOperations.Remove(target.Pid); if (!card.IsDisposed) card.SetBusy(false); if (!IsDisposed) RefreshClients(); }
    }
    async Task CloseAllAsync()
    {
        if (preview || closingClients) return;
        ClientProcessTarget[] targets;
        try { targets = ClientClosing.Snapshot(); }
        catch (Exception) { Toast("Chưa đọc được danh sách client. Không gửi yêu cầu đóng."); return; }
        if (targets.Length == 0) { Toast("Không có tiến trình client Roblox để kết thúc."); return; }
        if (MessageBox.Show(this, $"Kết thúc hẳn {targets.Length} tiến trình client Roblox, gồm client đang ẩn dưới khay?\nCác client này sẽ thoát game ngay.", "Đóng tất cả client", MessageBoxButtons.YesNo, MessageBoxIcon.Warning) != DialogResult.Yes) return;
        closingClients = true; closeAllClients.Enabled = false; var token = operationLifetime.Token;
        try
        {
            if (cookieAccounts != null) await cookieAccounts.StopOpeningAsync();
            if (autoClickPanel != null) await autoClickPanel.StopForLoginAsync();
            int closed = 0, failed = 0;
            foreach (var target in targets)
            {
                token.ThrowIfCancellationRequested(); afkPanel?.PauseForClosing(new(target.Pid, target.StartTicks, IntPtr.Zero));
                try { var result = await ClientClosing.Close(target, token); if (result.ProcessExited) closed++; else failed++; }
                catch (OperationCanceledException) { throw; }
                catch (Exception) { failed++; }
                if (!IsDisposed) Toast($"Đóng client: {closed}/{targets.Length} · chưa đóng {failed}.");
            }
            if (!IsDisposed) Log("CLIENT_TERMINATE_ALL requested=" + targets.Length + " closed=" + closed + " pending=" + failed);
        }
        catch (OperationCanceledException) { }
        finally { closingClients = false; if (!IsDisposed) RefreshClients(); }
    }
    async void WindowAction(ClientCard card, ClientWindowAction action)
    {
        if (preview || card.Target == null || !windowOperations.Add(card.Row.Pid)) return;
        card.SetBusy(true);
        try
        {
            var before = WindowActionSnapshot();
            long foregroundBefore = ClientWindows.GetForegroundWindow().ToInt64();
            var observed = new HashSet<long> { foregroundBefore };
            Log("WINDOW_ACTION_BEGIN pid=" + card.Row.Pid + " action=" + action + " foreground=" + foregroundBefore);
            await ClientWindows.Apply(card.Target, action);
            observed.Add(ClientWindows.GetForegroundWindow().ToInt64());
            RefreshClients();
            // Read-only observation after the action; never restore or force focus.
            for (int i = 0; i < 75 && !IsDisposed; i++)
            {
                await Task.Delay(20);
                observed.Add(ClientWindows.GetForegroundWindow().ToInt64());
            }
            if (IsDisposed) return;
            Log("WINDOW_ACTION " + System.Text.Json.JsonSerializer.Serialize(new
            {
                Pid = card.Row.Pid, Action = action.ToString(), ForegroundBefore = foregroundBefore,
                ForegroundObserved = observed.Order().ToArray(), FocusUnchanged = observed.All(h => h == foregroundBefore),
                Before = before, After = WindowActionSnapshot()
            }));
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException)
        { Toast(ex.Message); Log("WINDOW_ACTION_FAILED type=" + ex.GetType().Name); }
        finally { windowOperations.Remove(card.Row.Pid); if (!card.IsDisposed) card.SetBusy(false); }
    }
    static object[] WindowActionSnapshot() => WindowSizing.Scan().Select(row =>
    {
        var target = ClientWindows.Capture(row);
        return (object)new
        {
            row.Pid, row.StartTicks, row.ResidentMiB, row.PrivateResidentMiB, row.CommitMiB, row.Width, row.Height,
            Window = target?.Window.ToInt64() ?? 0,
            Minimized = target != null && ClientWindows.IsIconic(target.Window)
        };
    }).ToArray();
    void ResizeClient(ClientCard card)
    {
        if (preview || card.Performance == null) return;
        try
        {
            if (WindowSizing.IsHolding(card.Performance))
            { WindowSizing.StopHolding(card.Performance); Toast("Đã bỏ giữ kích thước. Bạn có thể kéo giãn cửa sổ."); Log("SIZE_UNLOCK pid=" + card.Row.Pid); }
            else { Toast(WindowSizing.Resize(card.Performance, 320, 240)); Log("RESIZE_REQUEST pid=" + card.Row.Pid); }
            RefreshClients();
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { Toast(ex.Message); }
    }
    void RestoreClientSize(ClientCard card)
    {
        if (preview || card.Performance == null) return;
        try { Toast(WindowSizing.Restore(card.Performance)); Log("RESTORE_SIZE pid=" + card.Row.Pid); RefreshClients(); }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception or ArgumentException) { Toast(ex.Message); }
    }
    void LayoutCards()
    {
        if (clientFlow.ClientSize.Width < 100) return;
        int available = clientFlow.ClientSize.Width - SystemInformation.VerticalScrollBarWidth - 2;
        int columns = Math.Max(1, available / 292), width = Math.Max(270, (available - columns * 16) / columns);
        emptyClients.Width = Math.Max(320, available - 16);
        foreach (var card in cards.Values) card.Width = width;
        UpdatePictures();
    }
    void UpdatePictures()
    {
        if (!IsHandleCreated) return;
        foreach (var pair in cards)
        {
            var card = pair.Value; var source = card.Target?.Window ?? IntPtr.Zero;
            if (pictures.TryGetValue(pair.Key, out var prior) && prior.Source != source) { prior.Dispose(); pictures.Remove(pair.Key); }
            if (source == IntPtr.Zero) continue;
            if (!pictures.TryGetValue(pair.Key, out var picture)) { picture = new DwmPreview(Handle, source); pictures.Add(pair.Key, picture); }
            var top = PointToClient(card.PreviewArea.PointToScreen(Point.Empty));
            var rect = new Rectangle(top, card.PreviewArea.ClientSize);
            var viewport = new Rectangle(PointToClient(clientFlow.PointToScreen(Point.Empty)), clientFlow.ClientSize);
            bool visible = Visible && WindowState != FormWindowState.Minimized && currentPage == "overview" && card.CanPreview && viewport.Contains(rect);
            picture.Place(rect, visible, new Size(card.Performance?.Width ?? 0, card.Performance?.Height ?? 0));
        }
    }
    void RefreshClients()
    {
        try
        {
            var rows = monitor.ScanRoblox();
            if (!preview) guestSession.ReleaseWhenEmpty(rows.Count);
            if (!preview) controller.Tick(rows.Count);
            var performance = WindowSizing.Scan().ToDictionary(r => r.Pid);
            cpuUsage.Keep(performance.Values);
            foreach (int pid in performance.Keys.ToArray()) performance[pid] = performance[pid] with { CpuPercent = cpuUsage.Read(performance[pid]) };
            string next = string.Join(",", rows.Select(r => r.Pid));
            if (next != signature) { signature = next; Log("CLIENTS [" + next + "]"); }
            foreach (int pid in cards.Keys.Except(rows.Select(r => r.Pid)).ToArray())
            {
                if (pictures.Remove(pid, out var image)) image.Dispose();
                clientFlow.Controls.Remove(cards[pid]); cards[pid].Dispose(); cards.Remove(pid);
            }
            foreach (var row in rows)
            {
                if (!cards.TryGetValue(row.Pid, out var card))
                {
                    card = new ClientCard(row, preview); card.WindowAction += WindowAction; card.ResizeAction += ResizeClient; card.RestoreSizeAction += RestoreClientSize; card.CloseAction += CloseClient;
                    card.ResourceAction += selected =>
                    {
                        ShowPage("resources"); resources.ClearSelection();
                        foreach (DataGridViewRow resourceRow in resources.Rows) resourceRow.Selected = resourceRow.Tag is PerformanceRow p && selected.Performance is { } wanted && p.Pid == wanted.Pid && p.StartTicks == wanted.StartTicks;
                    };
                    cards.Add(row.Pid, card); clientFlow.Controls.Add(card);
                }
                performance.TryGetValue(row.Pid, out var value); card.UpdateRow(row, value); card.SetLimits(value == null ? "" : limiter.Summary(value));
                CookieAccount? account = value != null && launchedAccounts.TryGetValue((row.Pid, value.StartTicks), out var knownAccount) ? knownAccount : null;
                card.SetAccount(account, account == null ? null : avatars.Peek(account.UserId));
            }
            foreach (var key in launchedAccounts.Keys.Where(k => !performance.TryGetValue(k.Pid, out var p) || p.StartTicks != k.Start).ToArray()) launchedAccounts.Remove(key);
            running.UpdateValue(rows.Count.ToString(), $"{cards.Values.Count(c => c.Target != null)} client có cửa sổ");
            bool privateKnown = performance.Count == rows.Count && performance.Values.All(p => p.PrivateResidentMiB.HasValue);
            resident.UpdateValue(privateKnown ? LabTheme.Memory(performance.Values.Sum(p => p.PrivateResidentMiB!.Value)) : "—");
            committed.UpdateValue(LabTheme.Memory(performance.Values.Sum(p => p.CommitMiB)));
            clientCount.Text = rows.Count == 0 ? "Chưa có client Roblox đang chạy" : $"Các client hiện tại   /   {rows.Count:00}";
            limiter.Prune(performance.Values);
            resourceTools?.RefreshTargets(performance.Values);
            var entries = new List<(object Identity, object?[] Values, object? Tag)>();
            foreach (var row in rows)
            {
                performance.TryGetValue(row.Pid, out var p);
                object identity = (row.Pid, p?.StartTicks ?? 0);
                object?[] values = [row.Pid, p?.CpuPercent is double usage ? usage.ToString("0.0") + "%" : "—", p?.PrivateResidentMiB is double ram ? LabTheme.Memory(ram) : "—", p == null ? "—" : LabTheme.Memory(p.ResidentMiB), p == null ? "—" : LabTheme.Memory(p.CommitMiB), p == null ? "—" : $"{p.Width} × {p.Height}", cards[row.Pid].Target == null ? "Chờ cửa sổ" : ClientWindows.IsIconic(cards[row.Pid].Target!.Window) ? "Thu nhỏ" : "Hiển thị", p == null ? "—" : limiter.Summary(p)];
                entries.Add((identity, values, p));
            }
            UiRendering.UpdateRows(resources, entries);
            emptyClients.Visible = rows.Count == 0;
            tray.Text = $"Multi Lab · {rows.Count} client"; updated.Text = "Cập nhật " + DateTime.Now.ToString("HH:mm:ss");
            LayoutCards(); UpdateStatus();
        }
        catch (Exception ex) { Log("SCAN_FAILED type=" + ex.GetType().Name); Toast("Chưa đọc được danh sách client. Phiên giữ khóa không thay đổi."); }
    }
    void UpdateStatus()
    {
        if (lastState != controller.State) { lastState = controller.State; Log("STATE " + controller.State + " mode=" + controller.Mode); }
        bool busy = controller.State is RunState.Waiting or RunState.Holding;
        arm.Enabled = !preview && !busy; stop.Enabled = !preview && (busy || controller.State == RunState.Error);
        addClient.Enabled = !preview && controller.State == RunState.Holding && !closingClients && !cookieLaunchPending;
        closeAllClients.Enabled = !preview && !closingClients && cards.Count != 0;
        (status.Text, detail.Text) = preview ? ("Đang xem thử giao diện mới", "Dữ liệu client là thật. Các nút tác động tới Roblox đã được khóa trong bản xem thử.") : controller.State switch
        {
            RunState.Holding => ("Sẵn sàng mở thêm cửa sổ", guestSession.Active ? "Đang khóa đăng nhập chung cho cửa sổ trống. Giữ tool chạy; chưa có phiên lưu riêng để reconnect." : "Thêm cửa sổ thử mở Roblox chưa đăng nhập. Có thể ẩn Multi Lab vào khay hệ thống."),
            RunState.Waiting => ("Đang chờ bạn kết thúc phiên game", "Tool chỉ bật phiên mới khi không còn Roblox. Bạn có thể hủy chờ trong Thiết lập."),
            RunState.Error => ("Chưa bật được phiên nhiều cửa sổ", controller.Error),
            _ => ("Đang theo dõi các client", "Vào Thiết lập để bật nhiều cửa sổ trước client đầu tiên. Giữ nguyên tool cũ nếu nó đang giữ phiên chơi.")
        };
        status.ForeColor = controller.State == RunState.Error ? LabTheme.Error : preview ? LabTheme.Amber : LabTheme.Accent;
        sidebarMode.Text = preview ? "●  Bản xem thử" : controller.State == RunState.Holding ? "●  Đang giữ phiên" : "●  Theo dõi cục bộ";
        footer.Text = DateTime.UtcNow < toastUntil ? toast : preview ? "Chỉ xem thử · Phiên game hiện tại được giữ nguyên" : "Nhấp đúp biểu tượng ở khay hệ thống để mở lại tool";
    }
    void Toast(string text) { toast = text; toastUntil = DateTime.UtcNow.AddSeconds(10); footer.Text = text; }
    void Log(string message)
    {
        string line = DateTimeOffset.Now.ToString("O") + " " + message; lines.Add(line); if (lines.Count > 400) lines.RemoveAt(0);
        journal.Text = string.Join(Environment.NewLine, lines); journal.SelectionStart = journal.TextLength; journal.ScrollToCaret();
        try { File.AppendAllText(logPath, line + Environment.NewLine, Encoding.UTF8); }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { footer.Text = "Không ghi được nhật ký trên máy."; }
    }
}
