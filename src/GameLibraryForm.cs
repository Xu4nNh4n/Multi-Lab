namespace RobloxMultiLab;

internal sealed class GameLibraryForm : Form
{
    readonly GameLibrary store;
    List<SavedGame> games;
    readonly ListBox list = new() { Dock = DockStyle.Fill, AccessibleName = "Danh sách game đã lưu" };
    readonly TextBox gameName = new() { Dock = DockStyle.Fill, MaxLength = 80, AccessibleName = "Tên game" };
    readonly TextBox place = new() { Dock = DockStyle.Fill, AccessibleName = "Place ID hoặc link game" };
    readonly Label message = new() { Dock = DockStyle.Fill };
    public long SelectedPlaceId { get; private set; }

    public GameLibraryForm(GameLibrary store, string currentPlace)
    {
        this.store = store; games = store.Load();
        Text = "Game đã lưu"; Font = new Font("Segoe UI", 10);
        ClientSize = new Size(760, 560); MinimumSize = new Size(710, 560); StartPosition = FormStartPosition.CenterParent;
        BackColor = Color.FromArgb(242, 245, 249);
        var layout = new TableLayoutPanel { Dock = DockStyle.Fill, Padding = new Padding(20), RowCount = 8, ColumnCount = 1 };
        foreach (float size in new float[] { 46, 0, 24, 34, 24, 34, 46, 58 })
            layout.RowStyles.Add(new RowStyle(size == 0 ? SizeType.Percent : SizeType.Absolute, size == 0 ? 100 : size));
        Controls.Add(layout);
        layout.Controls.Add(new Label { Text = "GAME ĐÃ LƯU\nĐặt tên tùy ý. Chọn game này trong phần tài khoản để mở nhanh.", Dock = DockStyle.Fill });
        layout.Controls.Add(list);
        layout.Controls.Add(new Label { Text = "Tên dễ nhớ", Dock = DockStyle.Fill }); layout.Controls.Add(gameName);
        layout.Controls.Add(new Label { Text = "Place ID hoặc link https://www.roblox.com/games/...", Dock = DockStyle.Fill }); layout.Controls.Add(place);
        var buttons = new FlowLayoutPanel { Dock = DockStyle.Fill };
        void Add(string title, Action action)
        {
            var button = new Button { Text = title, AutoSize = true, Height = 35, Padding = new Padding(5) };
            button.Click += (_, _) => Try(action); buttons.Controls.Add(button);
        }
        Add("Thêm mới", () => { list.ClearSelected(); gameName.Clear(); place.Clear(); gameName.Focus(); });
        Add("Lưu game", () =>
        {
            var next = GameLibrary.Upsert(games, gameName.Text, place.Text);
            store.Save(next); games = next; SelectedPlaceId = GameLauncher.ParsePlace(place.Text);
            Reload(SelectedPlaceId); message.Text = "Đã lưu. Lưu cùng Place ID sẽ cập nhật tên game.";
        });
        Add("Bỏ khỏi danh sách", () =>
        {
            if (list.SelectedItem is not SavedGame game) throw new AccountException("Chọn game trong danh sách trước.");
            if (MessageBox.Show(this, "Bỏ game này khỏi danh sách đã lưu?", "Game đã lưu", MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2) != DialogResult.Yes) return;
            var next = games.Where(g => g.PlaceId != game.PlaceId).ToList(); store.Save(next); games = next;
            SelectedPlaceId = 0; Reload(); gameName.Clear(); place.Clear(); message.Text = "Đã bỏ game khỏi danh sách.";
        });
        Add("Xong", Close); layout.Controls.Add(buttons); layout.Controls.Add(message);
        list.SelectedIndexChanged += (_, _) =>
        {
            if (list.SelectedItem is SavedGame game)
            { gameName.Text = game.Name; place.Text = game.PlaceId.ToString(); SelectedPlaceId = game.PlaceId; }
        };
        Reload(); place.Text = currentPlace;
        if (long.TryParse(currentPlace, out long current)) Reload(current);
        message.Text = "Place ID chọn đúng game. Các account có thể được xếp vào server khác nhau.";
    }
    void Reload(long select = 0)
    {
        list.Items.Clear(); foreach (var game in games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase)) list.Items.Add(game);
        for (int i = 0; i < list.Items.Count; i++) if (((SavedGame)list.Items[i]!).PlaceId == select) list.SelectedIndex = i;
    }
    void Try(Action action)
    {
        try { action(); }
        catch (AccountException ex) { message.Text = ex.Message; }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or System.Text.Json.JsonException)
        { message.Text = "Không đọc hoặc lưu được danh sách game. File cũ được giữ nguyên. Kiểm tra quyền hoặc file games.json."; }
    }
}
