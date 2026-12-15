namespace RobloxMultiLab;

internal sealed class ResourceToolsPanel : UserControl
{
    sealed record Choice(int? Value, string Label) { public override string ToString() => Label; }
    sealed record TargetChoice(int Kind, int Pid = 0, long Start = 0)
    {
        public override string ToString() => Kind switch { 0 => "Client đang chọn trong bảng", 1 => "Tất cả client phụ · bỏ qua MAIN", 3 => "Tất cả client · gồm MAIN", _ => "Client PID " + Pid };
    }
    readonly LabComboBox profile = new() { AccessibleName = "Cấu hình tối ưu nhanh" };
    readonly LabComboBox cpuChoice = new() { AccessibleName = "Mức giới hạn CPU" };
    readonly LabComboBox fpsChoice = new() { AccessibleName = "FPS cho lần mở mới" };
    readonly LabComboBox ramChoice = new() { AccessibleName = "Trần RAM vật lý" };
    readonly LabNumericUpDown customCpu = new() { Minimum = 1, Maximum = 100, Value = 20, Width = 68, AccessibleName = "CPU phần trăm tùy chọn" };
    readonly LabNumericUpDown customFps = new() { Minimum = 5, Maximum = 360, Value = 30, Width = 68, AccessibleName = "FPS tùy chọn" };
    readonly LabNumericUpDown cores = new() { Minimum = 0, Maximum = Math.Min(64, Environment.ProcessorCount), Width = 64, AccessibleName = "Số luồng CPU" };
    readonly LabCheckBox eco = new() { Text = "Tiết kiệm CPU", AutoSize = true };
    readonly LabCheckBox low = new() { Text = "Hạ đồ họa về mức 1", AutoSize = true };
    readonly Label draftTitle = LabTheme.Label("", LabTheme.Bold, LabTheme.Amber);
    readonly Label draftDetails = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly Label result = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly List<PresetCard> presetCards = [];
    readonly LabComboBox targets = new() { AccessibleName = "Client nhận cấu hình" };
    readonly AllClientPerformance global;
    readonly Func<PerformanceRow[]> allClients;
    readonly bool preview;
    bool changing;
    internal (ResourceLimitOptions Limits, int Fps, bool LowestQuality) Draft => (new(CpuValue, eco.Checked, (int)cores.Value, (ramChoice.SelectedItem as Choice)?.Value ?? 0), FpsValue, low.Checked);
    int CpuValue => (cpuChoice.SelectedItem as Choice)?.Value ?? (int)customCpu.Value;
    int FpsValue => (fpsChoice.SelectedItem as Choice)?.Value ?? (int)customFps.Value;

    public ResourceToolsPanel(ClientResourceLimits limiter, DataGridView clients, Func<PerformanceRow[]> selected,
        Func<PerformanceRow[]> allClients, Action<string> log, Action openMemory, bool preview, AllClientPerformance? global = null)
    {
        this.allClients = allClients; this.preview = preview;
        this.global = global ?? new AllClientPerformance(limiter.ApplyGlobal,
            (fps, lowest) => GraphicsSettings.ForCurrentUser().Apply(fps, lowest), log,
            isMain: limiter.IsProtected, restoreMain: limiter.Restore, hasWarning: limiter.HasWarning);
        Dock = DockStyle.Fill; BackColor = LabTheme.Background;
        var scroll = new Panel { Dock = DockStyle.Fill, AutoScroll = true, Margin = Padding.Empty };
        var root = new TableLayoutPanel { Dock = DockStyle.Top, AutoSize = true, AutoSizeMode = AutoSizeMode.GrowAndShrink, ColumnCount = 1, RowCount = 7, Margin = Padding.Empty };
        root.ColumnStyles.Add(new(SizeType.Percent, 100));
        foreach (int height in new[] { 180, 92, 102, 172, 48, 0 }) root.RowStyles.Add(new(SizeType.Absolute, height));
        root.RowStyles.Add(new(SizeType.AutoSize)); scroll.Controls.Add(root); Controls.Add(scroll);
        var cards = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 3, RowCount = 1, Margin = new(0, 0, 0, 12) };
        for (int i = 0; i < PerformancePresets.All.Length; i++)
        {
            cards.ColumnStyles.Add(new(SizeType.Percent, 100f / 3)); int index = i;
            var card = new PresetCard(PerformancePresets.All[i], i); card.Picked += () => ActivatePreset(index);
            if (i == 2) card.Margin = Padding.Empty; presetCards.Add(card); cards.Controls.Add(card, i, 0);
        }
        root.Controls.Add(cards, 0, 0);
        var summary = new LabPanel { Dock = DockStyle.Fill, Margin = new(0, 0, 0, 12), Padding = Padding.Empty };
        var profileLabel = LabTheme.Label("CẤU HÌNH ĐANG XEM", new Font("Segoe UI", 8), LabTheme.Muted); profileLabel.SetBounds(14, 9, 225, 18);
        profile.Items.AddRange(PerformancePresets.All.Select(p => (object)p.Name).Append("Tùy chỉnh").ToArray()); profile.SetBounds(14, 33, 230, 34);
        draftTitle.SetBounds(264, 10, 700, 25); draftDetails.SetBounds(264, 38, 700, 35); draftDetails.AutoEllipsis = false;
        summary.Controls.AddRange([profileLabel, profile, draftTitle, draftDetails]);
        summary.SizeChanged += (_, _) => { draftTitle.Width = draftDetails.Width = Math.Max(150, summary.Width - 282); };
        root.Controls.Add(summary, 0, 1);
        var scope = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty };
        var scopeLabel = LabTheme.Label("Áp dụng cho cửa sổ nào?", LabTheme.Bold); scopeLabel.SetBounds(0, 0, 600, 24);
        targets.Items.AddRange([new TargetChoice(3), new TargetChoice(0), new TargetChoice(1)]); targets.SelectedIndex = 0;
        targets.DropDown += (_, _) =>
        {
            var picked = targets.SelectedItem as TargetChoice ?? new(3);
            var choices = new List<TargetChoice> { new(3), new(0), new(1) }; choices.AddRange(allClients().Select(row => new TargetChoice(2, row.Pid, row.StartTicks)));
            targets.BeginUpdate(); targets.Items.Clear(); targets.Items.AddRange(choices.Cast<object>().ToArray());
            int index = choices.FindIndex(choice => choice == picked); targets.SelectedIndex = index < 0 ? 0 : index; targets.EndUpdate();
        };
        PerformanceRow[] RequireTargets()
        {
            var choice = targets.SelectedItem as TargetChoice ?? new(3);
            var rows = choice.Kind switch { 0 => selected(), 1 => allClients().Where(row => !limiter.IsProtected(row)).ToArray(), 3 => allClients(), _ => allClients().Where(row => row.Pid == choice.Pid && row.StartTicks == choice.Start).ToArray() };
            if (rows.Length == 0) throw new InvalidOperationException("Chưa có client phù hợp. Chọn dòng trong bảng hoặc chọn một PID ở dropdown.");
            return rows;
        }
        void OnEach(Func<PerformanceRow, string> action)
        {
            var output = new List<string>(); int failed = 0, warnings = 0;
            foreach (var row in RequireTargets())
            {
                try { string line = action(row); output.Add(line); log(line); if (limiter.HasWarning(row)) warnings++; }
                catch (Exception ex) { failed++; output.Add($"PID {row.Pid}: {ex.Message}"); log("LIMIT_FAILED pid=" + row.Pid + " type=" + ex.GetType().Name); }
            }
            result.ForeColor = failed == 0 && warnings == 0 ? LabTheme.Success : LabTheme.Amber; result.Text = string.Join(Environment.NewLine, output);
        }
        var apply = LabTheme.Button("Áp dụng tất cả", true, 184); apply.AccessibleName = "Áp dụng tất cả"; apply.Enabled = !preview;
        targets.SelectedIndexChanged += (_, _) => apply.AccessibleName = apply.Text = (targets.SelectedItem as TargetChoice)?.Kind == 3 ? "Áp dụng tất cả" : "Áp dụng CPU / Eco";
        apply.Click += (_, _) => Run(() =>
        {
            if ((targets.SelectedItem as TargetChoice)?.Kind == 3) ApplyAll();
            else if ((targets.SelectedItem as TargetChoice)?.Kind == 1) ApplySecondaries();
            else { this.global.Stop(); try { OnEach(row => limiter.Apply(row, Draft.Limits)); } finally { RenderHeading(); } }
        });
        var save = LabTheme.Button("Lưu FPS mở mới", false, 170); save.AccessibleName = "Lưu cấu hình"; save.Enabled = !preview;
        save.Click += (_, _) => Run(() => { result.Text = GraphicsSettings.ForCurrentUser().Apply(FpsValue, low.Checked); this.global.Stop(); RenderHeading(); result.ForeColor = LabTheme.Success; log("GRAPHICS_SAVED fps=" + FpsValue + " low=" + low.Checked); });
        var more = LabTheme.Button("Thao tác ▾", false, 103);
        var menu = new LabContextMenu(); more.Click += (_, _) => menu.Show(more, new Point(0, more.Height));
        void MenuAction(string label, Action action) { var item = menu.Items.Add(label, null, (_, _) => Run(action)); item.Enabled = !preview; }
        MenuAction("Dừng tự áp cho client mới", () => { this.global.Stop(); RenderHeading(); result.Text = "Đã dừng tự áp. Giới hạn đang có được giữ; chọn Hoàn tác để khôi phục."; });
        MenuAction("Hoàn tác CPU / Eco / RAM", () => { this.global.Stop(); OnEach(limiter.Restore); RenderHeading(); });
        MenuAction("Hoàn tác FPS đã lưu", () => { result.Text = GraphicsSettings.ForCurrentUser().Restore(); this.global.Stop(); RenderHeading(); result.ForeColor = LabTheme.Muted; log("GRAPHICS_RESTORE"); });
        menu.Items.Add(new ToolStripSeparator());
        MenuAction("Dọn RAM một lần · client đã chọn", () => OnEach(row => limiter.IsProtected(row) ? $"PID {row.Pid}: MAIN, giữ nguyên RAM." : ClientResourceLimits.TrimOnce(row)));
        MenuAction("Đặt MAIN · bảo vệ thao tác riêng", () => OnEach(row => limiter.Protect(row, true)));
        MenuAction("Bỏ đánh dấu MAIN", () => OnEach(row => limiter.Protect(row, false)));
        MenuAction("RAM và kích thước cửa sổ…", openMemory);
        Disposed += (_, _) => menu.Dispose();
        var scopeNote = LabTheme.Label("Bấm preset: CPU/Eco/RAM đổi ngay cho tất cả, gồm MAIN. FPS nhận khi mở lại Roblox.", LabTheme.Small, LabTheme.Muted);
        targets.SelectedIndexChanged += (_, _) => scopeNote.Text = (targets.SelectedItem as TargetChoice)?.Kind == 1
            ? "Bấm Áp dụng: trả MAIN về CPU/Eco/RAM ban đầu, áp cấu hình cho client phụ. FPS giữ nguyên."
            : "Bấm preset: CPU/Eco/RAM đổi ngay cho tất cả, gồm MAIN. FPS nhận khi mở lại Roblox.";
        scope.Controls.AddRange([scopeLabel, targets, apply, save, more, scopeNote]);
        scope.SizeChanged += (_, _) =>
        {
            targets.SetBounds(0, 31, Math.Max(240, scope.Width - 524), 34);
            apply.SetBounds(scope.Width - 510, 29, 184, 38); save.SetBounds(scope.Width - 312, 29, 170, 38); more.SetBounds(scope.Width - 115, 29, 103, 38);
            scopeNote.SetBounds(0, 76, Math.Max(300, scope.Width - 8), 22);
        };
        root.Controls.Add(scope, 0, 2);
        clients.Dock = DockStyle.Fill; clients.Margin = new(0, 4, 0, 10); root.Controls.Add(clients, 0, 3);
        var advancedToggle = LabTheme.Button("Tùy chỉnh nâng cao  ▾", false, 225); advancedToggle.Height = 36; advancedToggle.Margin = new(0, 4, 0, 4); advancedToggle.AccessibleName = "Mở tùy chỉnh hiệu năng nâng cao";
        root.Controls.Add(advancedToggle, 0, 4);
        var advanced = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 1, Margin = new(0, 0, 0, 10), Visible = false };
        advanced.ColumnStyles.Add(new(SizeType.Percent, 50)); advanced.ColumnStyles.Add(new(SizeType.Percent, 50));
        var cpuCard = new LabPanel { Dock = DockStyle.Fill, Margin = new(0, 0, 8, 0), Padding = Padding.Empty };
        var cpuTitle = LabTheme.Label("CPU & mức ưu tiên", LabTheme.Bold); cpuTitle.SetBounds(16, 12, 350, 24);
        var cpuLabel = LabTheme.Label("CPU tối đa", LabTheme.Small, LabTheme.Muted); cpuLabel.SetBounds(16, 52, 95, 25);
        cpuChoice.Items.AddRange(new object[] { new Choice(0, "Không giới hạn"), new Choice(10, "10% · tiết kiệm"), new Choice(20, "20% · cân bằng"), new Choice(35, "35%"), new Choice(50, "50%"), new Choice(75, "75%"), new Choice(100, "100%"), new Choice(null, "Tự chọn…") });
        cpuChoice.SetBounds(120, 45, 178, 34); customCpu.SetBounds(308, 48, 68, 30);
        eco.SetBounds(16, 94, 180, 28); var coresLabel = LabTheme.Label("Luồng CPU", LabTheme.Small, LabTheme.Muted); coresLabel.SetBounds(210, 98, 88, 24); cores.SetBounds(308, 93, 64, 30);
        var ramLabel = LabTheme.Label("RAM vật lý", LabTheme.Small, LabTheme.Muted); ramLabel.SetBounds(16, 145, 100, 25);
        ramChoice.Items.AddRange(new[] { 0, 160, 200, 300, 400, 512, 768, 1024 }.Select(value => (object)new Choice(value, value == 0 ? "Không giới hạn" : value + " MB")).ToArray());
        ramChoice.SetBounds(120, 138, 178, 34); ramChoice.SelectedIndex = 0;
        var cpuNote = LabTheme.Label("Trần RAM gồm cả phần dùng chung, không cắt bộ nhớ đã cấp phát. Mức thấp có thể gây nạp lại dữ liệu/giật. 0 luồng = phạm vi CPU ban đầu.", LabTheme.Small, LabTheme.Muted); cpuNote.SetBounds(16, 184, 370, 70); cpuNote.AutoEllipsis = false;
        cpuCard.Controls.AddRange([cpuTitle, cpuLabel, cpuChoice, customCpu, eco, coresLabel, cores, ramLabel, ramChoice, cpuNote]);
        var fpsCard = new LabPanel { Dock = DockStyle.Fill, Margin = new(4, 0, 0, 0), Padding = Padding.Empty };
        var fpsTitle = LabTheme.Label("FPS & chất lượng hình ảnh", LabTheme.Bold); fpsTitle.SetBounds(16, 12, 350, 24);
        var fpsLabel = LabTheme.Label("FPS yêu cầu", LabTheme.Small, LabTheme.Muted); fpsLabel.SetBounds(16, 52, 95, 25);
        fpsChoice.Items.AddRange(new[] { 15, 30, 60, 90, 120, 144, 165, 240, 360 }.Select(fps => (object)new Choice(fps, fps + " FPS")).Append(new Choice(null, "Tự chọn…")).ToArray());
        fpsChoice.SetBounds(120, 45, 178, 34); customFps.SetBounds(308, 48, 68, 30); low.SetBounds(16, 94, 330, 28);
        var fpsNote = LabTheme.Label("FPS ở đây lưu cho lần mở mới. Muốn đổi FPS game đang chạy: Esc → Cài đặt → Maximum Frame Rate trong Roblox, không cần thoát game. Mức 60 là trần yêu cầu, không phải FPS thực tế đã đo. CPU/Eco/RAM áp ngay bằng preset.", LabTheme.Small, LabTheme.Muted); fpsNote.SetBounds(16, 140, 370, 112); fpsNote.AutoEllipsis = false;
        fpsCard.Controls.AddRange([fpsTitle, fpsLabel, fpsChoice, customFps, low, fpsNote]); advanced.Controls.Add(cpuCard, 0, 0); advanced.Controls.Add(fpsCard, 1, 0); root.Controls.Add(advanced, 0, 5);
        cpuCard.SizeChanged += (_, _) => cpuNote.Width = Math.Max(200, cpuCard.Width - 32);
        fpsCard.SizeChanged += (_, _) => fpsNote.Width = Math.Max(200, fpsCard.Width - 32);
        advancedToggle.Click += (_, _) => { advanced.Visible = !advanced.Visible; root.RowStyles[5].Height = advanced.Visible ? 276 : 0; advancedToggle.Text = advanced.Visible ? "Thu gọn tùy chỉnh  ▴" : "Tùy chỉnh nâng cao  ▾"; };
        result.AutoSize = true; result.AutoEllipsis = false; result.MinimumSize = new(0, 64); result.Padding = new(12); result.Margin = new(0, 8, 0, 0); root.Controls.Add(result, 0, 6);
        root.SizeChanged += (_, _) => result.MaximumSize = new(Math.Max(300, root.Width - 8), 0);
        profile.SelectedIndexChanged += (_, _) => { if (!changing) { if (profile.SelectedIndex is >= 0 and < 3) SelectPreset(profile.SelectedIndex); else RenderDraft(); } };
        profile.SelectionChangeCommitted += (_, _) => { if (profile.SelectedIndex is >= 0 and < 3) ActivatePreset(profile.SelectedIndex); };
        void Changed() { if (!changing) { changing = true; profile.SelectedIndex = 3; changing = false; RenderDraft(); } }
        cpuChoice.SelectedIndexChanged += (_, _) => { customCpu.Visible = (cpuChoice.SelectedItem as Choice)?.Value == null; Changed(); };
        fpsChoice.SelectedIndexChanged += (_, _) => { customFps.Visible = (fpsChoice.SelectedItem as Choice)?.Value == null; Changed(); };
        ramChoice.SelectedIndexChanged += (_, _) => Changed();
        customCpu.ValueChanged += (_, _) => Changed(); customFps.ValueChanged += (_, _) => Changed(); cores.ValueChanged += (_, _) => Changed(); eco.CheckedChanged += (_, _) => Changed(); low.CheckedChanged += (_, _) => Changed();
        SelectPreset(1);
        if (preview) { eco.AutoCheck = low.AutoCheck = false; cpuChoice.Enabled = fpsChoice.Enabled = ramChoice.Enabled = customCpu.Enabled = customFps.Enabled = cores.Enabled = false; }
    }
    internal void SelectPreset(int index)
    {
        if (index < 0 || index >= PerformancePresets.All.Length) throw new ArgumentOutOfRangeException(nameof(index));
        var preset = PerformancePresets.All[index]; changing = true;
        profile.SelectedIndex = index; SetChoice(cpuChoice, customCpu, preset.CpuPercent); SetChoice(fpsChoice, customFps, preset.Fps);
        eco.Checked = preset.Efficiency; cores.Value = 0; low.Checked = preset.LowestQuality;
        ramChoice.SelectedIndex = ramChoice.Items.Cast<Choice>().ToList().FindIndex(choice => choice.Value == preset.WorkingSetMiB); changing = false; RenderDraft();
    }
    internal void ActivatePreset(int index)
    {
        SelectPreset(index);
        targets.SelectedIndex = targets.Items.Cast<TargetChoice>().ToList().FindIndex(choice => choice.Kind == 3);
        if (!preview) Run(ApplyAll);
    }
    void ApplyAll()
    {
        var draft = Draft;
        string name = profile.SelectedIndex is >= 0 and < 3 ? PerformancePresets.All[profile.SelectedIndex].Name : "Tùy chỉnh";
        var batch = global.Activate(new(name, draft.Limits, draft.Fps, draft.LowestQuality), allClients());
        RenderHeading(); ShowBatch(batch);
    }
    void ApplySecondaries()
    {
        var draft = Draft;
        string name = profile.SelectedIndex is >= 0 and < 3 ? PerformancePresets.All[profile.SelectedIndex].Name : "Tùy chỉnh";
        var batch = global.ActivateSecondary(new(name, draft.Limits, draft.Fps, draft.LowestQuality), allClients());
        RenderHeading(); ShowBatch(batch);
    }
    internal void RefreshTargets(IEnumerable<PerformanceRow> clients)
    {
        if (preview) return;
        var batch = global.Refresh(clients);
        if (batch != null) ShowBatch(batch);
    }
    void ShowBatch(PerformanceBatch batch)
    {
        result.ForeColor = batch.Failed == 0 && batch.Warnings == 0 ? LabTheme.Success : LabTheme.Amber;
        result.Text = batch.Message;
    }
    static void SetChoice(ComboBox combo, LabNumericUpDown custom, int value)
    {
        int index = combo.Items.Cast<Choice>().ToList().FindIndex(choice => choice.Value == value);
        combo.SelectedIndex = index < 0 ? combo.Items.Count - 1 : index;
        if (index < 0) custom.Value = Math.Clamp(value, (int)custom.Minimum, (int)custom.Maximum);
    }
    void RenderDraft()
    {
        int selected = profile.SelectedIndex;
        RenderHeading();
        draftDetails.Text = $"CPU {(CpuValue == 0 ? "không giới hạn" : "tối đa " + CpuValue + "%")} · Eco {(eco.Checked ? "bật" : "tắt")} · RAM {(Draft.Limits.WorkingSetMiB == 0 ? "tự do" : Draft.Limits.WorkingSetMiB + " MB")}\n{FpsValue} FPS mở mới · {(low.Checked ? "Đồ họa mức 1" : "Giữ đồ họa hiện tại")}";
        result.ForeColor = LabTheme.Muted;
        result.Text = (selected is >= 0 and < 3 ? PerformancePresets.All[selected].Tradeoff + " " : "") +
            (preview ? "Bản xem thử: chọn cấu hình không tác động client." : "Bấm thẻ hoặc chọn preset trong dropdown để áp dụng tất cả, gồm MAIN. Tùy chỉnh nâng cao cần bấm Áp dụng.") +
            (global.Active is { } active ? $" Đang tự áp CPU/Eco/RAM {active.Name} cho {(global.SecondaryOnly ? "client phụ mới; MAIN về ban đầu" : "client mới")} trong phiên tool này." : " Chưa bật tự áp cho client mới.");
    }
    void RenderHeading()
    {
        int selected = profile.SelectedIndex;
        string name = selected is >= 0 and < 3 ? PerformancePresets.All[selected].Name : "Tùy chỉnh";
        var draft = Draft;
        bool active = global.Active == new GlobalPerformanceProfile(name, draft.Limits, draft.Fps, draft.LowestQuality);
        for (int i = 0; i < presetCards.Count; i++) presetCards[i].SetSelected(i == selected, active && !global.SecondaryOnly && i == selected);
        draftTitle.Text = active ? (global.SecondaryOnly ? "Client phụ · " : "Cấu hình chung · ") + name : "Bản nháp · " + name + " · chưa áp dụng";
    }
    void Run(Action action)
    {
        try { action(); }
        catch (Exception ex) { result.ForeColor = LabTheme.Error; result.Text = "Chưa hoàn tất: " + ex.Message; }
    }
}
