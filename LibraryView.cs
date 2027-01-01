namespace Laurel;

sealed class LibraryView : UserControl
{
    public event Action<Game> Opened;
    public event Action SwitchView;

    readonly TextBox search = new() { Width = 260, PlaceholderText = "Search (Ctrl+F)" };
    readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, FlatStyle = FlatStyle.Flat };
    readonly ComboBox sort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, FlatStyle = FlatStyle.Flat };
    readonly Button refresh = new() { Text = "Refresh", AutoSize = true };
    readonly Button modern = new() { Text = "Modern view", AutoSize = true };
    readonly Button hoursButton = new() { Text = "Farm hours", AutoSize = true };
    readonly Button queueButton = new() { Text = "Queue", AutoSize = true };
    readonly Button historyButton = new() { Text = "History", AutoSize = true };
    readonly Button update = new() { Text = "Check for updates", AutoSize = true };
    readonly CheckBox dark = new() { Text = "Dark mode", AutoSize = true, Checked = Settings.Current.Dark, Padding = new Padding(8, 4, 0, 0) };
    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Tile, MultiSelect = false, BorderStyle = BorderStyle.None };
    readonly ImageList images = new() { ImageSize = Art.Size, ColorDepth = ColorDepth.Depth32Bit };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    readonly ContextMenuStrip menu = new();
    List<Game> games = new();
    string warning = "";
    bool naming;

    public LibraryView()
    {
        Dock = DockStyle.Fill;

        // tile view shows one line per column next to the picture
        view.Columns.AddRange(new[] { new ColumnHeader(), new ColumnHeader(), new ColumnHeader() });
        view.TileSize = new Size(Art.Size.Width + 200, Art.Size.Height + 10);
        images.Images.Add("blank", Art.Blank());
        view.LargeImageList = images;

        filter.Items.AddRange(new object[] { "All games", "Favorites", "Installed", "Not finished", "Finished", "Has protected", "PlayStation games" });
        sort.Items.AddRange(new object[] { "Name", "Closest to finished", "Most achievements", "Recently opened", "Finish next" });
        filter.SelectedIndex = Math.Clamp(Settings.Current.Filter, 0, filter.Items.Count - 1);
        sort.SelectedIndex = Math.Clamp(Settings.Current.Sort, 0, sort.Items.Count - 1);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        bar.Controls.AddRange(new Control[] { search, filter, sort, refresh, dark, modern, hoursButton, queueButton, historyButton, update });
        Controls.Add(view);
        Controls.Add(bar);
        Controls.Add(status);

        menu.Items.Add("Open", null, (_, _) => OpenSelected());
        menu.Items.Add("Favorite on/off (Ctrl+D)", null, (_, _) => ToggleFavorite());
        view.ContextMenuStrip = menu;

        search.TextChanged += (_, _) => Fill();
        filter.SelectedIndexChanged += (_, _) => { Settings.Current.Filter = filter.SelectedIndex; Fill(); };
        sort.SelectedIndexChanged += (_, _) => { Settings.Current.Sort = sort.SelectedIndex; Fill(); };
        refresh.Click += async (_, _) => await Reload();
        dark.CheckedChanged += (_, _) => { Settings.Current.Dark = dark.Checked; Theme.Apply(FindForm()); };
        view.ItemActivate += (_, _) => OpenSelected();
        modern.Click += (_, _) => SwitchView?.Invoke();
        hoursButton.Click += (_, _) => HoursForm.Open();
        queueButton.Click += (_, _) => TimedForm.Open();
        historyButton.Click += (_, _) => HistoryForm.Open();
        update.Click += async (_, _) => await Updates.Run(text => { if (!IsDisposed) update.Text = text; });
        Load += async (_, _) =>
        {
            if (await Updates.Check() is { } newer && !IsDisposed) update.Text = $"Get {newer}";
        };
    }

    public bool Shortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Control | Keys.F: search.Focus(); search.SelectAll(); return true;
            case Keys.Control | Keys.D: ToggleFavorite(); return true;
            case Keys.F5: _ = Reload(); return true;
            default: return false;
        }
    }

    Game Selected => view.SelectedItems.Count > 0 ? (Game)view.SelectedItems[0].Tag : null;

    void OpenSelected()
    {
        if (Selected is { } game) Opened?.Invoke(game);
    }

    void ToggleFavorite()
    {
        if (Selected is not { } game) return;
        Settings.Current.ToggleFavorite(game.AppId);
        Fill();
    }

    public async Task Reload()
    {
        if (!refresh.Enabled) return;
        refresh.Enabled = false;
        status.Text = "Loading";
        (games, warning) = await Task.Run(Library.Find);
        Fill();
        await LoadArt();
        if (!IsDisposed) refresh.Enabled = true;
        if (!naming) await LoadNames();
    }

    public void Fill()
    {
        var settings = Settings.Current;
        var shown = Library.Pick(games, search.Text, filter.SelectedIndex, sort.SelectedIndex);

        uint selected = Selected?.AppId ?? 0;
        view.BeginUpdate();
        view.Items.Clear();
        foreach (var g in shown)
        {
            var (progress, notes) = Library.Describe(g);
            var item = view.Items.Add(new ListViewItem(new[] { g.Name, progress, notes }) { Tag = g, ImageKey = Key(g) });
            if (g.AppId == selected) item.Selected = true;
        }
        view.EndUpdate();
        status.Text = $"{view.Items.Count} games.{warning}";
    }

    string Key(Game g) => images.Images.ContainsKey(g.AppId.ToString()) ? g.AppId.ToString() : "blank";

    // loaded after the list is up so the window doesn't hang
    async Task LoadArt()
    {
        foreach (var g in games)
        {
            if (images.Images.ContainsKey(g.AppId.ToString())) continue;
            var picture = await Task.Run(() => Art.Load(g.AppId));
            if (IsDisposed) return;
            if (picture == null) continue;
            images.Images.Add(g.AppId.ToString(), picture);
            foreach (ListViewItem item in view.Items)
                if (((Game)item.Tag).AppId == g.AppId) item.ImageKey = g.AppId.ToString();
        }
    }

    async Task LoadNames()
    {
        naming = true;
        bool any = await Library.FetchNames(games, () => IsDisposed, (id, name) =>
        {
            int i = games.FindIndex(g => g.AppId == id);
            if (i < 0) return;
            if (name == null) games.RemoveAt(i);
            else games[i] = games[i] with { Name = name, NeedsName = false };
            foreach (ListViewItem item in view.Items)
                if (((Game)item.Tag).AppId != id) continue;
                else if (name == null) item.Remove();
                else { item.Text = name; item.Tag = games[i]; }
        });
        naming = false;
        if (any) games = Library.ByName(games);
    }
}
