namespace Laurel;

sealed class LibraryView : UserControl
{
    public event Action<Game> Opened;

    readonly TextBox search = new() { Width = 260, PlaceholderText = "Search (Ctrl+F)" };
    readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 150, FlatStyle = FlatStyle.Flat };
    readonly ComboBox sort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 170, FlatStyle = FlatStyle.Flat };
    readonly Button refresh = new() { Text = "Refresh", AutoSize = true };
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

        filter.Items.AddRange(new object[] { "All games", "Favorites", "Installed", "Not finished", "Finished", "Has protected" });
        sort.Items.AddRange(new object[] { "Name", "Closest to finished", "Most achievements", "Recently opened" });
        filter.SelectedIndex = Math.Clamp(Settings.Current.Filter, 0, filter.Items.Count - 1);
        sort.SelectedIndex = Math.Clamp(Settings.Current.Sort, 0, sort.Items.Count - 1);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        bar.Controls.AddRange(new Control[] { search, filter, sort, refresh, dark });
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

    // only games this account owns, when Steam is there to ask
    static (List<Game>, string) Find()
    {
        try
        {
            using var steam = new SteamClient();
            return (Steam.Games(steam.OwnsApp), "");
        }
        catch (Exception e)
        {
            return (Steam.Games(null), " " + e.Message + " Press Refresh to try again.");
        }
    }

    public async Task Reload()
    {
        if (!refresh.Enabled) return;
        refresh.Enabled = false;
        status.Text = "Loading";
        (games, warning) = await Task.Run(Find);
        Fill();
        await LoadArt();
        if (!IsDisposed) refresh.Enabled = true;
        if (!naming) await LoadNames();
    }

    static bool Finished(Game g) => g.Total > 0 && g.Done == g.Total;

    public void Fill()
    {
        var settings = Settings.Current;
        IEnumerable<Game> shown = games.Where(g => g.Name.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)
                                                   || g.AppId.ToString() == search.Text);
        shown = filter.SelectedIndex switch
        {
            1 => shown.Where(g => settings.Favorites.Contains(g.AppId)),
            2 => shown.Where(g => g.Installed),
            3 => shown.Where(g => !Finished(g)),
            4 => shown.Where(Finished),
            5 => shown.Where(g => g.Protected > 0),
            _ => shown
        };
        // games arrive sorted by name, and OrderBy keeps that order for ties
        shown = sort.SelectedIndex switch
        {
            1 => shown.OrderBy(Finished).ThenByDescending(g => g.Total > 0 ? (double)Math.Max(g.Done, 0) / g.Total : 0),
            2 => shown.OrderByDescending(g => g.Total),
            3 => shown.OrderBy(g => settings.Recent.IndexOf(g.AppId) is var i && i < 0 ? int.MaxValue : i),
            _ => shown
        };

        uint selected = Selected?.AppId ?? 0;
        view.BeginUpdate();
        view.Items.Clear();
        foreach (var g in shown)
        {
            string progress = g.Total == 0 ? "open to load achievements"
                : g.Done < 0 || Program.Demo ? $"{g.Total} achievements"
                : $"{g.Done} of {g.Total} ({g.Done * 100 / g.Total}%)";
            var notes = new List<string>();
            if (settings.Favorites.Contains(g.AppId)) notes.Add("favorite");
            if (g.Installed) notes.Add("installed");
            if (g.Protected > 0) notes.Add($"{g.Protected} protected");
            var item = view.Items.Add(new ListViewItem(new[] { g.Name, progress, string.Join(", ", notes) }) { Tag = g, ImageKey = Key(g) });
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

    // the store limits how fast it can be asked, so this goes slowly
    async Task LoadNames()
    {
        naming = true;
        var missing = games.Where(g => g.NeedsName).Select(g => g.AppId).ToList();
        int got = 0, refused = 0;
        for (int next = 0; next < missing.Count && !IsDisposed; next++)
        {
            uint id = missing[next];
            if (!await Names.Fetch(id))
            {
                // most likely the limit, so wait and ask for the same one again
                if (++refused > 5) break;
                Names.Save();
                await Task.Delay(TimeSpan.FromMinutes(2));
                next--;
                continue;
            }
            refused = 0;
            if (Names.Known(id)?.Name is { } name)
            {
                int i = games.FindIndex(g => g.AppId == id);
                if (i >= 0) games[i] = games[i] with { Name = name, NeedsName = false };
                foreach (ListViewItem item in view.Items)
                    if (((Game)item.Tag).AppId == id) { item.Text = name; item.Tag = games[i]; }
            }
            // add-ons and tools drop off the list once the store says what they are
            if (Names.Known(id)?.Type is { } type && type != "game"
                && games.RemoveAll(g => g.AppId == id && g.Total == 0) > 0)
                foreach (ListViewItem item in view.Items)
                    if (((Game)item.Tag).AppId == id) item.Remove();
            if (++got % 10 == 0) Names.Save();
            await Task.Delay(1500);
        }
        naming = false;
        if (got == 0) return;
        Names.Save();
        games = games.OrderBy(g => g.Name == "App " + g.AppId).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
