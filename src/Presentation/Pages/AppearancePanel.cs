namespace RobloxMultiLab;

internal sealed class AppearancePanel : UserControl
{
    readonly AppearanceStore store = AppearanceStore.Current();
    AppearanceSettings settings;
    readonly bool preview;
    readonly Action<AppearanceSettings> apply;
    readonly Action shortcut;
    readonly LabComboBox theme = new(), accent = new(), slot = new(), fit = new(), preset = new();
    readonly LabCheckBox motion = new() { Text = "Bật hiệu ứng động", AutoSize = false, AccessibleName = "Bật hiệu ứng động" };
    readonly LabComboBox motionLevel = new() { AccessibleName = "Mức hiệu ứng" };
    static readonly string[] PresetIds = ["custom", "light", "dark", "anime", "ocean", "graphite"];
    readonly TrackBar opacity = new() { Minimum = 0, Maximum = 100, TickFrequency = 20, Value = 60, AutoSize = false, BackColor = LabTheme.Surface };
    readonly BrandPicture picture = new();
    readonly Label description = LabTheme.Label("", LabTheme.Small, LabTheme.Muted), status = LabTheme.Label("", LabTheme.Small, LabTheme.Muted);
    readonly Label fileName = LabTheme.Label("Ảnh mặc định", LabTheme.Small, LabTheme.Muted);
    readonly Label opacityLabel = LabTheme.Label("Độ rõ ảnh nền · 60%", LabTheme.Small, LabTheme.Muted);
    Bitmap? previewImage;
    bool changing;
    static readonly string[] SlotNames = ["Icon app / desktop / taskbar", "Icon khay hệ thống", "Logo trên sidebar", "Ảnh nền sidebar", "Ảnh nền nội dung"];
    public AppearancePanel(bool preview, Action<AppearanceSettings> apply, Action shortcut)
    {
        this.preview = preview; this.apply = apply; this.shortcut = shortcut; settings = store.LoadOrDefault();
        Height = 680; Width = 890; BackColor = Color.Transparent; Font = LabTheme.Body;
        var title = LabTheme.Label("Giao diện & hình ảnh", LabTheme.Bold); title.SetBounds(18, 15, 800, 27);
        var note = LabTheme.Label("Chủ đề đổi nền, chữ, nút, bảng và dropdown toàn app. Ảnh từng vị trí có thể tùy chỉnh riêng.", LabTheme.Small, LabTheme.Muted); note.SetBounds(18, 48, 830, 28);
        var themeLabel = LabTheme.Label("Tông giao diện", LabTheme.Small, LabTheme.Muted); themeLabel.SetBounds(18, 87, 180, 23);
        theme.SetBounds(18, 113, 180, 35); theme.Items.AddRange(["Tối", "Sáng"]); theme.AccessibleName = "Tông giao diện";
        var accentLabel = LabTheme.Label("Màu nhấn", LabTheme.Small, LabTheme.Muted); accentLabel.SetBounds(214, 87, 180, 23);
        accent.SetBounds(214, 113, 190, 35); accent.Items.AddRange(["Trung tính", "Tím", "Xanh dương", "Xanh lá"]); accent.AccessibleName = "Màu nhấn giao diện";
        theme.SelectedIndex = LabTheme.IsLight ? 1 : 0; accent.SelectedIndex = Array.IndexOf(new[] { "neutral", "violet", "blue", "green" }, LabTheme.AccentName);
        var setTheme = LabTheme.Button("Áp dụng theme", true, 180); setTheme.SetBounds(422, 111, 180, 38);
        setTheme.Click += (_, _) => Run(() => { settings = store.LoadOrDefault(); settings.Theme = theme.SelectedIndex == 1 ? "light" : "dark"; settings.Accent = new[] { "neutral", "violet", "blue", "green" }[accent.SelectedIndex]; settings.Preset = "custom"; Save(); status.Text = "Đã áp dụng và lưu giao diện toàn app."; });
        var targetLabel = LabTheme.Label("Chọn vị trí thay ảnh", LabTheme.Small, LabTheme.Muted); targetLabel.SetBounds(18, 176, 500, 23);
        slot.SetBounds(18, 204, 375, 35); slot.AccessibleName = "Vị trí ảnh tùy chỉnh"; slot.Items.AddRange(SlotNames.Cast<object>().ToArray());
        description.SetBounds(18, 249, 810, 42); description.AutoEllipsis = false;
        picture.SetBounds(18, 305, 145, 145); picture.AccessibleName = "Xem trước ảnh giao diện";
        fileName.SetBounds(180, 302, 630, 25);
        var choose = LabTheme.Button("Chọn ảnh…", true, 150); choose.SetBounds(180, 339, 150, 38);
        var restore = LabTheme.Button("Ảnh mặc định", false, 160); restore.SetBounds(342, 339, 160, 38);
        var modeLabel = LabTheme.Label("Cách đặt ảnh", LabTheme.Small, LabTheme.Muted); modeLabel.SetBounds(180, 397, 200, 23);
        fit.SetBounds(180, 426, 220, 35); fit.Items.AddRange(["Lấp đầy · cắt giữa", "Vừa khung · giữ đủ ảnh", "Kéo giãn"]); fit.AccessibleName = "Cách hiển thị ảnh";
        opacityLabel.SetBounds(422, 397, 300, 23); opacity.SetBounds(414, 422, 290, 40); opacity.AccessibleName = "Độ rõ ảnh nền";
        var save = LabTheme.Button("Lưu cách hiển thị", true, 190); save.SetBounds(18, 481, 190, 38);
        var desktop = LabTheme.Button("Cập nhật icon desktop", false, 230); desktop.SetBounds(220, 481, 230, 38);
        status.SetBounds(18, 533, 825, 54); status.AutoEllipsis = false;
        Controls.AddRange([title, note, themeLabel, theme, accentLabel, accent, setTheme, targetLabel, slot, description, picture, fileName, choose, restore, modeLabel, fit, opacityLabel, opacity, save, desktop, status]);
        foreach (Control control in Controls) if (control.Top >= 87) control.Top += 74;
        var presetLabel = LabTheme.Label("Chủ đề toàn ứng dụng", LabTheme.Small, LabTheme.Muted); presetLabel.SetBounds(18, 87, 500, 23);
        preset.SetBounds(18, 113, 386, 35); preset.AccessibleName = "Chủ đề toàn ứng dụng";
        preset.Items.AddRange(["Tùy chỉnh", "Sáng tối giản", "Tối tối giản", "Anime tím · kèm ảnh nền", "Xanh đêm", "Than chì · gọn, ít chi tiết"]); preset.SelectedIndex = Array.IndexOf(PresetIds, settings.Preset);
        var setPreset = LabTheme.Button("Dùng chủ đề", true, 180); setPreset.SetBounds(422, 111, 180, 38);
        setPreset.Click += (_, _) => Run(() =>
        {
            if (preset.SelectedIndex < 1) { status.Text = "Chọn một chủ đề có sẵn hoặc chỉnh tông / màu / ảnh ở bên dưới."; return; }
            string selected = PresetIds[preset.SelectedIndex]; settings = store.LoadOrDefault(); store.ApplyPreset(settings, selected); Save(); SelectSlot(); status.Text = "Đã đổi theme toàn app · " + preset.SelectedItem + ". Logo và kho acc được giữ nguyên.";
        });
        Controls.AddRange([presetLabel, preset, setPreset]);
        motion.SetBounds(622, 170, 230, 28); motion.Anchor = AnchorStyles.Top | AnchorStyles.Right;
        motion.Checked = settings.MotionEnabled;
        motionLevel.SetBounds(622, 203, 230, 32); motionLevel.Anchor = motion.Anchor;
        motionLevel.Items.AddRange(["Nhẹ · tiết kiệm", "Cân bằng", "Nhiều hiệu ứng"]);
        motionLevel.SelectedIndex = Array.IndexOf(new[] { "light", "balanced", "rich" }, settings.MotionLevel);
        var motionNote = LabTheme.Label("Gợn sáng, chuyển trang, lấp lánh.\nTự nghỉ khi tool ở nền hoặc khay.", LabTheme.Small, LabTheme.Muted);
        motionNote.SetBounds(622, 243, 230, 44); motionNote.Anchor = motion.Anchor; motionNote.AutoEllipsis = false;
        Controls.AddRange([motion, motionLevel, motionNote]);
        motion.Enabled = !preview;
        motionLevel.Enabled = !preview && motion.Checked;
        motion.CheckedChanged += (_, _) =>
        {
            if (changing || preview) return;
            motionLevel.Enabled = motion.Checked;
            SaveMotion();
        };
        motionLevel.SelectedIndexChanged += (_, _) => SaveMotion();
        var graphite = LabTheme.Button("Dùng giao diện Than chì", false, 235); graphite.SetBounds(620, 111, 235, 38); graphite.Enabled = !preview;
        graphite.Click += (_, _) => Run(() => { settings = store.LoadOrDefault(); store.ApplyPreset(settings, "graphite"); Save(); SelectSlot(); preset.SelectedIndex = Array.IndexOf(PresetIds, "graphite"); status.Text = "Đã dùng giao diện Than chì: nền tối, nút đồng bộ; icon và dữ liệu tài khoản được giữ nguyên."; }); Controls.Add(graphite);
        slot.SelectedIndexChanged += (_, _) => SelectSlot();
        fit.SelectedIndexChanged += (_, _) => { if (!changing) { picture.Fit = Fit; picture.Invalidate(); } };
        opacity.ValueChanged += (_, _) => opacityLabel.Text = "Độ rõ ảnh nền · " + opacity.Value + "%";
        choose.Click += (_, _) =>
        {
            if (preview) return;
            using var dialog = new OpenFileDialog { Title = "Chọn ảnh giao diện", Filter = "Ảnh hỗ trợ|*.png;*.jpg;*.jpeg;*.bmp;*.gif;*.ico", CheckFileExists = true, Multiselect = false };
            if (dialog.ShowDialog(FindForm()) != DialogResult.OK) return;
            Run(() =>
            {
                settings = store.LoadOrDefault(); string file = store.Import(dialog.FileName);
                settings.Images[Slot] = new(file, Fit, Background ? opacity.Value : 100); settings.Preset = "custom";
                Save(); SelectSlot(); status.Text = "Đã đổi " + SlotNames[slot.SelectedIndex].ToLowerInvariant() + " · " + Path.GetFileName(dialog.FileName) + ". Không cần bấm Áp dụng theme.";
            });
        };
        save.Click += (_, _) => Run(() =>
        {
            settings = store.LoadOrDefault(); var old = settings.Image(Slot);
            if (old.File.Length == 0 && Background) { status.Text = "Chưa có ảnh nền. Bấm Chọn ảnh… để thêm; ảnh sẽ đổi ngay sau khi chọn."; return; }
            settings.Images[Slot] = new(old.File, Fit, Background ? opacity.Value : 100); settings.Preset = "custom"; Save(); SelectSlot(); status.Text = "Đã lưu cách hiển thị cho " + SlotNames[slot.SelectedIndex].ToLowerInvariant() + ".";
        });
        restore.Click += (_, _) => Run(() => { settings = store.LoadOrDefault(); settings.Images.Remove(Slot); settings.Preset = "custom"; Save(); SelectSlot(); status.Text = "Đã trả vị trí này về ảnh mặc định."; });
        desktop.Click += (_, _) => Run(() => { this.shortcut(); status.Text = "Đã cập nhật shortcut Roblox Multi Lab ngoài desktop."; });
        setTheme.Enabled = setPreset.Enabled = choose.Enabled = restore.Enabled = save.Enabled = desktop.Enabled = !preview;
        LabTheme.Changed += SyncTheme;
        slot.SelectedIndex = 0;
    }
    string Slot => AppearanceSettings.Slots[Math.Max(0, slot.SelectedIndex)];
    bool Background => Slot is "sidebar" or "background";
    string Fit => new[] { "cover", "contain", "stretch" }[Math.Max(0, fit.SelectedIndex)];
    void Save() { if (preview) return; store.Save(settings); apply(settings); SyncTheme(); }
    void SaveMotion()
    {
        if (changing || preview || motionLevel.SelectedIndex < 0) return;
        Run(() =>
        {
            settings = store.LoadOrDefault(); settings.MotionEnabled = motion.Checked;
            settings.MotionLevel = new[] { "light", "balanced", "rich" }[motionLevel.SelectedIndex];
            store.Save(settings); UiMotion.Configure(settings.MotionEnabled, settings.MotionLevel);
            status.Text = motion.Checked ? "Đã lưu: " + motionLevel.SelectedItem + ". Hiệu ứng tự nghỉ khi tool ở nền hoặc khay." : "Đã tắt hiệu ứng động; các thao tác vẫn hoạt động ngay.";
        });
    }
    void SyncTheme()
    {
        if (IsDisposed) return;
        bool wasChanging = changing; changing = true; motion.Checked = settings.MotionEnabled;
        motionLevel.SelectedIndex = Array.IndexOf(new[] { "light", "balanced", "rich" }, settings.MotionLevel);
        motionLevel.Enabled = !preview && motion.Checked; changing = wasChanging;
        theme.SelectedIndex = LabTheme.IsLight ? 1 : 0; accent.SelectedIndex = Array.IndexOf(new[] { "neutral", "violet", "blue", "green" }, LabTheme.AccentName);
        preset.SelectedIndex = settings.Theme == (LabTheme.IsLight ? "light" : "dark") && settings.Accent == LabTheme.AccentName ? Array.IndexOf(PresetIds, settings.Preset) : 0;
    }
    void Run(Action action)
    {
        if (preview) return;
        try { action(); }
        catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or System.Text.Json.JsonException or ArgumentException or System.Runtime.InteropServices.ExternalException or InvalidOperationException)
        { status.Text = "Chưa áp dụng: " + ex.Message; }
    }
    void SelectSlot()
    {
        changing = true; var image = settings.Image(Slot);
        fit.SelectedIndex = Array.IndexOf(new[] { "cover", "contain", "stretch" }, image.Fit); opacity.Value = Background && image.File.Length == 0 ? 60 : image.Opacity;
        opacity.Enabled = Background; opacityLabel.Enabled = Background;
        description.Text = Slot switch
        {
            "app" => "Áp cho cửa sổ, taskbar đang chạy và shortcut desktop. File .exe luôn giữ logo mặc định được nhúng khi build.",
            "tray" => "Icon nhỏ ở khay hệ thống. Nên chọn ảnh vuông, tương phản rõ; mặc định dùng chung icon app.",
            "logo" => "Ảnh nhỏ trên đầu sidebar. Nền trong suốt và ảnh vuông đều dùng được.",
            _ => "Chọn ảnh là thay nền ngay. Độ rõ 0–100%; bảng và thẻ có lớp phủ để giữ chữ dễ đọc. GIF chỉ lấy khung đầu."
        };
        try
        {
            var selected = store.Read(image, 512);
            if (selected == null && !Background) selected = Slot is "logo" or "tray" ? store.Read(settings.Image("app"), 512) : null;
            SetPreview(selected ?? (Background ? null : AppearanceImages.DefaultLogo()));
            fileName.Text = image.File.Length == 0 ? Background ? "Chưa có ảnh nền · bấm Chọn ảnh…" : "Logo mặc định / dùng chung icon app" : "Ảnh riêng đang dùng · đổi ảnh bằng Chọn ảnh…";
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or ArgumentException or UnauthorizedAccessException) { SetPreview(AppearanceImages.DefaultLogo()); fileName.Text = "Ảnh không còn đọc được · đang dùng mặc định"; }
        picture.Fit = image.Fit; picture.Invalidate(); changing = false;
    }
    void SetPreview(Bitmap? image) { var old = previewImage; previewImage = image; picture.Artwork = image; picture.Invalidate(); old?.Dispose(); }
    protected override void OnSizeChanged(EventArgs e)
    {
        base.OnSizeChanged(e); if (Width < 32 || Height < 32) return;
        using var path = LabTheme.Rounded(new(0, 0, Width, Height), 16); var previous = Region; Region = new Region(path); previous?.Dispose();
    }
    protected override void Dispose(bool disposing) { if (disposing) { LabTheme.Changed -= SyncTheme; picture.Artwork = null; previewImage?.Dispose(); } base.Dispose(disposing); }
}
