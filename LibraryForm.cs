using System.Diagnostics;

namespace Laurel;

sealed class LibraryForm : Form
{
    readonly TextBox search = new() { Width = 300, PlaceholderText = "Search" };
    readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 160, FlatStyle = FlatStyle.Flat };
    readonly ComboBox sort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 180, FlatStyle = FlatStyle.Flat };
    readonly Button refresh = new() { Text = "Refresh", AutoSize = true };
    readonly CheckBox dark = new() { Text = "Dark mode", AutoSize = true, Checked = Theme.Dark, Padding = new Padding(8, 4, 0, 0) };
    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Tile, MultiSelect = false, BorderStyle = BorderStyle.None };
    readonly ImageList images = new() { ImageSize = Art.Size, ColorDepth = ColorDepth.Depth32Bit };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    List<Game> games = new();

    public LibraryForm()
    {
        Text = "Laurel";
        ClientSize = new Size(1200, 720);

        // tile view shows one line per column next to the picture
        view.Columns.AddRange(new[] { new ColumnHeader(), new ColumnHeader(), new ColumnHeader() });
        view.TileSize = new Size(Art.Size.Width + 200, Art.Size.Height + 10);
        images.Images.Add("blank", Art.Blank());
        view.LargeImageList = images;

        filter.Items.AddRange(new object[] { "All games", "Installed", "Not finished", "Finished", "Has protected" });
        sort.Items.AddRange(new object[] { "Name", "Closest to finished", "Most achievements" });
        filter.SelectedIndex = sort.SelectedIndex = 0;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        bar.Controls.AddRange(new Control[] { search, filter, sort, refresh, dark });
        Controls.Add(view);
        Controls.Add(bar);
        Controls.Add(status);

        search.TextChanged += (_, _) => Fill();
        filter.SelectedIndexChanged += (_, _) => Fill();
        sort.SelectedIndexChanged += (_, _) => Fill();
        refresh.Click += async (_, _) => await Reload();
        dark.CheckedChanged += (_, _) => { Theme.Dark = dark.Checked; Theme.Apply(this); };
        view.ItemActivate += (_, _) => Open((Game)view.SelectedItems[0].Tag);
        Load += async (_, _) =>
        {
            Theme.Apply(this);
            await Reload();
        };
    }

    async Task Reload()
    {
        refresh.Enabled = false;
        status.Text = "Loading";
        games = await Task.Run(Steam.Games);
        Fill();
        await LoadArt();
        refresh.Enabled = true;
    }

    static bool Finished(Game g) => g.Done == g.Total;

    void Fill()
    {
        IEnumerable<Game> shown = games.Where(g => g.Name.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)
                                                   || g.AppId.ToString() == search.Text);
        shown = filter.SelectedIndex switch
        {
            1 => shown.Where(g => g.Installed),
            2 => shown.Where(g => !Finished(g)),
            3 => shown.Where(Finished),
            4 => shown.Where(g => g.Protected > 0),
            _ => shown
        };
        // games arrive sorted by name, and OrderBy keeps that order for ties
        shown = sort.SelectedIndex switch
        {
            1 => shown.OrderBy(Finished).ThenByDescending(g => (double)Math.Max(g.Done, 0) / g.Total),
            2 => shown.OrderByDescending(g => g.Total),
            _ => shown
        };

        view.BeginUpdate();
        view.Items.Clear();
        foreach (var g in shown)
        {
            string progress = g.Done < 0 ? $"{g.Total} achievements" : $"{g.Done} of {g.Total} ({g.Done * 100 / g.Total}%)";
            var notes = new List<string>();
            if (g.Installed) notes.Add("installed");
            if (g.Protected > 0) notes.Add($"{g.Protected} protected");
            view.Items.Add(new ListViewItem(new[] { g.Name, progress, string.Join(", ", notes) }) { Tag = g, ImageKey = Key(g) });
        }
        view.EndUpdate();
        status.Text = $"{view.Items.Count} games";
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

    static void Open(Game game) =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--game {game.AppId}") { UseShellExecute = false });
}
