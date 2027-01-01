using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using RoutedEventArgs = System.Windows.RoutedEventArgs;
using Visibility = System.Windows.Visibility;
using FrameworkElement = System.Windows.FrameworkElement;
using Button = System.Windows.Controls.Button;
using RadioButton = System.Windows.Controls.RadioButton;
using Panel = System.Windows.Controls.Panel;
using MenuItem = System.Windows.Controls.MenuItem;
using ContextMenu = System.Windows.Controls.ContextMenu;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;

namespace Laurel;

// the optional modern look, on the same Steam code as the classic one
public partial class ModernWindow : System.Windows.Window
{
    readonly Dictionary<uint, ImageSource> art = new();
    readonly Dictionary<string, ImageSource> icons = new();
    List<Game> games = new();
    List<GameCard> cards = new();
    string warning = "";
    int filter, sort, rowFilter, rowSort;
    readonly DispatcherTimer clock = new() { Interval = TimeSpan.FromSeconds(5) };
    bool loading, naming;

    Worker.Link link;
    Game game;
    List<AchievementRow> achievements = new();
    List<StatRow> stats = new();
    bool busy;
    int iconTries;
    readonly DispatcherTimer iconTimer = new() { Interval = TimeSpan.FromMilliseconds(400) };
    readonly DispatcherTimer timedTimer = new() { Interval = TimeSpan.FromSeconds(1) };
    readonly Queue<(AchievementRow Row, TimeSpan Wait)> queue = new();
    DateTime nextUnlock;
    int timedTotal, timedFailed;

    public ModernWindow() : this(null) { }

    internal ModernWindow(Game first)
    {
        InitializeComponent();
        var settings = Settings.Current;
        Width = Math.Max(MinWidth, settings.Width);
        Height = Math.Max(MinHeight, settings.Height);
        if (settings.Maximized) WindowState = System.Windows.WindowState.Maximized;
        filter = Math.Clamp(settings.Filter, 0, 5);
        sort = Math.Clamp(settings.Sort, 0, 3);

        Choices(Filters, "filter", new[] { "All games", "Favorites", "Installed", "Not finished", "Finished", "Has protected" },
            filter, i => { filter = settings.Filter = i; Fill(); });
        Choices(Sorts, "sort", new[] { "Name", "Closest to finished", "Most achievements", "Recently opened" },
            sort, i => { sort = settings.Sort = i; Fill(); });
        Choices(RowFilters, "rows", new[] { "All", "Locked", "Unlocked", "Hidden", "Protected" }, 0, i => { rowFilter = i; FillRows(); });
        Choices(RowSorts, "order", new[] { "Game order", "Rarest", "Name" }, 0, i => { rowSort = i; FillRows(); });

        GameSearch.TextChanged += (_, _) => Fill();
        RowSearch.TextChanged += (_, _) => FillRows();
        Shelf.SelectionChanged += (_, _) => ShowPick();
        Shelf.MouseDoubleClick += async (_, _) => await OpenPick();
        Shelf.PreviewMouseWheel += (_, e) => { Move(e.Delta > 0 ? -1 : 1); e.Handled = true; };
        OpenButton.Click += async (_, _) => await OpenPick();
        FavoriteButton.Click += (_, _) => FavoritePick();
        clock.Tick += (_, _) => Clock.Text = DateTime.Now.ToString("t");
        Clock.Text = DateTime.Now.ToString("t");
        clock.Start();
        RefreshButton.Click += async (_, _) => await Refresh();
        ClassicButton.Click += (_, _) => { settings.Modern = false; Close(); };
        BackButton.Click += (_, _) => CloseGame();
        SaveButton.Click += async (_, _) => await Save();
        TimedButton.Click += async (_, _) => await StartTimed();
        StopButton.Click += (_, _) => StopTimed("Stopped.");
        CheckButton.Click += (_, _) => CheckShown(true);
        UncheckButton.Click += (_, _) => CheckShown(false);
        StatsButton.Click += (_, _) => ShowStats(StatsPanel.Visibility != Visibility.Visible);
        ReloadButton.Click += async (_, _) => await Reload();
        BackupButton.Click += async (_, _) =>
        {
            var reply = await link.Ask(new Request("backup"));
            GameStatus.Text = reply.Error ?? reply.Message;
        };
        RestoreButton.Click += (_, _) => Restore();
        RetryButton.Click += async (_, _) => { link?.Dispose(); link = new Worker.Link(game.AppId); await Reload(); };
        iconTimer.Tick += async (_, _) => await LoadIcons();
        timedTimer.Tick += async (_, _) => await TimedStep();
        PreviewKeyDown += OnKey;

        Loaded += async (_, _) =>
        {
            DarkTitleBar();
            if (first != null) await Open(first);
            await Refresh();
        };
        Closing += (_, e) =>
        {
            if (game != null && !CanLeave()) { e.Cancel = true; return; }
            settings.Maximized = WindowState == System.Windows.WindowState.Maximized;
            if (WindowState == System.Windows.WindowState.Normal) (settings.Width, settings.Height) = ((int)Width, (int)Height);
            settings.Save();
        };
        Closed += (_, _) => { clock.Stop(); iconTimer.Stop(); timedTimer.Stop(); link?.Dispose(); link = null; game = null; };
    }

    [System.Runtime.InteropServices.DllImport("dwmapi.dll")]
    static extern int DwmSetWindowAttribute(IntPtr window, int attribute, ref int value, int size);

    void DarkTitleBar()
    {
        int on = 1;
        DwmSetWindowAttribute(new System.Windows.Interop.WindowInteropHelper(this).Handle, 20, ref on, sizeof(int));
    }

    void Choices(Panel panel, string group, string[] names, int selected, Action<int> picked)
    {
        for (int i = 0; i < names.Length; i++)
        {
            int index = i;
            var choice = new RadioButton
            {
                Content = names[i], GroupName = group, IsChecked = i == selected,
                Style = (System.Windows.Style)FindResource("Choice")
            };
            choice.Checked += (_, _) => picked(index);
            panel.Children.Add(choice);
        }
    }

    // ---- library ----

    async Task Refresh()
    {
        if (loading) return;
        loading = true;
        RefreshButton.IsEnabled = false;
        LibraryStatus.Text = "Loading";
        (games, warning) = await Task.Run(Library.Find);
        Fill();
        await LoadArt();
        RefreshButton.IsEnabled = true;
        loading = false;
        if (naming) return;

        naming = true;
        bool any = await Library.FetchNames(games, () => !IsLoaded, (id, name) =>
        {
            int i = games.FindIndex(g => g.AppId == id);
            if (i < 0) return;
            if (name == null) games.RemoveAt(i);
            else games[i] = games[i] with { Name = name, NeedsName = false };
        });
        naming = false;
        if (any && IsLoaded) games = Library.ByName(games);
    }

    GameCard Picked => Shelf.SelectedItem as GameCard;

    void Fill()
    {
        uint before = Picked?.Game.AppId ?? 0;
        cards = Library.Pick(games, GameSearch.Text, filter, sort)
            .Select(g => new GameCard { Game = g, Art = art.GetValueOrDefault(g.AppId) }).ToList();
        Shelf.ItemsSource = cards;
        Shelf.SelectedItem = cards.FirstOrDefault(c => c.Game.AppId == before) ?? cards.FirstOrDefault();
        if (Picked != null) Shelf.ScrollIntoView(Picked);
        ShowPick();
        LibraryStatus.Text = $"{cards.Count} games.{warning}";
    }

    // the big art and the details of the tile that is chosen
    void ShowPick()
    {
        if (game != null) return;
        var card = Picked;
        Details.Visibility = card == null ? Visibility.Hidden : Visibility.Visible;
        if (card == null) { Hero.Source = null; return; }

        var g = card.Game;
        bool known = g.Total > 0 && g.Done >= 0 && !Program.Demo;
        PickName.Text = g.Name;
        PickNotes.Text = card.Notes;
        PickPercent.Text = known ? $"{g.Done * 100 / g.Total}%" : g.Total > 0 ? g.Total.ToString() : "?";
        PickCount.Text = known ? $"{g.Done} of {g.Total} achievements" : card.Progress;
        PickBar.Value = card.Share;
        FavoriteButton.Content = Settings.Current.Favorites.Contains(g.AppId) ? "Remove favorite" : "Favorite";
        Hero.Source = Picture(g.AppId, 1600, "library_hero.jpg", "library_header.jpg", "header.jpg");
    }

    void Move(int step)
    {
        if (cards.Count == 0) return;
        Shelf.SelectedIndex = Math.Clamp(Shelf.SelectedIndex + step, 0, cards.Count - 1);
        Shelf.ScrollIntoView(Shelf.SelectedItem);
    }

    async Task OpenPick()
    {
        if (Picked is { } card) await Open(card.Game);
    }

    void FavoritePick()
    {
        if (Picked is not { } card) return;
        Settings.Current.ToggleFavorite(card.Game.AppId);
        Fill();
    }

    // first of these pictures that Steam has saved for the game
    static ImageSource Picture(uint appId, int width, params string[] wanted)
    {
        string dir = Path.Combine(Steam.Root, "appcache", "librarycache", appId.ToString());
        if (!Directory.Exists(dir)) return null;
        var files = Directory.GetFiles(dir, "*.jpg", SearchOption.AllDirectories);
        string file = wanted.Select(w => files.FirstOrDefault(f => Path.GetFileName(f).Equals(w, StringComparison.OrdinalIgnoreCase)))
            .FirstOrDefault(f => f != null);
        if (file == null) return null;
        try
        {
            var image = new BitmapImage();
            image.BeginInit();
            image.CacheOption = BitmapCacheOption.OnLoad;
            image.DecodePixelWidth = width;
            image.UriSource = new Uri(file);
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception e) when (e is IOException or NotSupportedException or ArgumentException) { return null; }
    }

    static ImageSource Cover(uint appId) => Picture(appId, 220, "library_600x900.jpg", "header.jpg", "library_header.jpg");

    async Task LoadArt()
    {
        var wanted = games.Select(g => g.AppId).Where(id => !art.ContainsKey(id)).ToList();
        foreach (var batch in wanted.Chunk(24))
        {
            var loaded = await Task.Run(() => batch.Select(id => (id, Cover(id))).ToList());
            foreach (var (id, picture) in loaded)
            {
                art[id] = picture;
                if (cards.FirstOrDefault(c => c.Game.AppId == id) is { } card) card.Art = picture;
            }
        }
    }

    // ---- one game ----

    async Task Open(Game picked)
    {
        if (game != null) return;
        game = picked;
        Settings.Current.Opened(picked.AppId);
        Title = "Laurel: " + picked.Name;
        GameTitle.Text = picked.Name;
        GameArt.Source = Picture(picked.AppId, 300, "header.jpg", "library_header.jpg");
        Hero.Source = Picture(picked.AppId, 1600, "library_hero.jpg", "library_header.jpg", "header.jpg");
        Dim.Visibility = Visibility.Visible;
        GameCount.Text = "";
        GameBar.Value = 0;
        achievements = new();
        stats = new();
        icons.Clear();
        RowSearch.Clear();
        Rows.ItemsSource = null;
        StatList.ItemsSource = null;
        ShowStats(false);
        LibraryPage.Visibility = Visibility.Collapsed;
        GamePage.Visibility = Visibility.Visible;
        link = new Worker.Link(picked.AppId);
        await Reload();
    }

    bool CanLeave() => queue.Count == 0 || System.Windows.Forms.MessageBox.Show(
        $"A timed unlock still has {queue.Count} to go. Stop it?", "Laurel",
        System.Windows.Forms.MessageBoxButtons.YesNo) == System.Windows.Forms.DialogResult.Yes;

    void CloseGame()
    {
        if (game == null || !CanLeave()) return;
        iconTimer.Stop();
        timedTimer.Stop();
        queue.Clear();
        LockForTimed(false);
        game = null;
        link.Dispose();
        link = null;
        Title = "Laurel";
        GamePage.Visibility = Visibility.Collapsed;
        LibraryPage.Visibility = Visibility.Visible;
        Dim.Visibility = Visibility.Collapsed;
        Fill();
    }

    void Busy(bool value, string text = null)
    {
        busy = value;
        Actions.IsEnabled = !value && achievements.Count > 0;
        if (text != null) GameStatus.Text = text;
    }

    async Task Reload(string done = null)
    {
        var current = link;
        Busy(true, "Loading from Steam");
        RetryButton.Visibility = Visibility.Collapsed;
        var reply = await current.Ask(new Request("state"));
        if (current != link) return; // went back while waiting

        if (reply.Error != null)
        {
            achievements = new();
            Rows.ItemsSource = null;
            RetryButton.Visibility = Visibility.Visible;
            Busy(false, reply.Error);
            return;
        }

        achievements = reply.Achievements.Select(a => new AchievementRow
        {
            State = a,
            Checked = a.Unlocked && !Program.Demo,
            Icon = icons.GetValueOrDefault(IconKey(a))
        }).ToList();
        stats = reply.Stats.Select(s => new StatRow { State = s, Value = s.Value }).ToList();
        StatList.ItemsSource = stats;
        StatsButton.Content = StatsPanel.Visibility == Visibility.Visible ? "Achievements" : $"Stats ({stats.Count})";

        int unlocked = achievements.Count(a => a.State.Unlocked), locked = achievements.Count(a => !a.Open);
        GameCount.Text = Program.Demo ? $"{achievements.Count} achievements" : $"{unlocked} of {achievements.Count} unlocked";
        GameBar.Value = Program.Demo || achievements.Count == 0 ? 0 : (double)unlocked / achievements.Count;
        FillRows();
        Busy(false, done ?? (locked > 0 ? $"{locked} are set by the game's server and can't be changed here." : ""));
        iconTries = 0;
        iconTimer.Start();
    }

    IEnumerable<AchievementRow> Shown()
    {
        IEnumerable<AchievementRow> shown = achievements.Where(a =>
            a.Name.Contains(RowSearch.Text, StringComparison.CurrentCultureIgnoreCase)
            || a.Description.Contains(RowSearch.Text, StringComparison.CurrentCultureIgnoreCase));
        shown = rowFilter switch
        {
            1 => shown.Where(a => !a.State.Unlocked),
            2 => shown.Where(a => a.State.Unlocked),
            3 => shown.Where(a => a.State.Hidden),
            4 => shown.Where(a => a.State.Protected),
            _ => shown
        };
        return rowSort switch
        {
            1 => shown.OrderBy(a => a.State.Percent < 0 ? 101 : a.State.Percent),
            2 => shown.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => shown
        };
    }

    void FillRows() => Rows.ItemsSource = Shown().ToList();

    void CheckShown(bool value)
    {
        foreach (var a in Shown()) a.Checked = value;
    }

    static string IconKey(AchievementState a) => a.Id + (a.Unlocked ? "+" : "-");

    async Task LoadIcons()
    {
        var missing = achievements.Where(a => a.Icon == null).ToList();
        if (missing.Count == 0 || ++iconTries > 40) { iconTimer.Stop(); return; }
        if (busy) return;

        iconTimer.Stop();
        var current = link;
        var reply = await current.Ask(new Request("icons", Ids: missing.Take(60).Select(a => a.State.Id).ToList()));
        if (current != link || reply.Icons == null) return;
        foreach (var a in missing)
            if (reply.Icons.TryGetValue(a.State.Id, out var data))
            {
                var image = new BitmapImage();
                image.BeginInit();
                image.CacheOption = BitmapCacheOption.OnLoad;
                image.StreamSource = new MemoryStream(Convert.FromBase64String(data));
                image.EndInit();
                a.Icon = icons[IconKey(a.State)] = image;
            }
        iconTimer.Start();
    }

    void ShowStats(bool show)
    {
        StatsPanel.Visibility = show ? Visibility.Visible : Visibility.Collapsed;
        Rows.Visibility = Tools.Visibility = show ? Visibility.Collapsed : Visibility.Visible;
        StatsButton.Content = show ? "Achievements" : $"Stats ({stats.Count})";
    }

    // only fills in the window, nothing changes until Save to Steam
    void Restore()
    {
        Directory.CreateDirectory(Backup.Folder(game.AppId));
        using var dialog = new System.Windows.Forms.OpenFileDialog
        {
            InitialDirectory = Backup.Folder(game.AppId), Filter = "Laurel backup|*.json"
        };
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        try
        {
            var backup = Backup.Load(dialog.FileName);
            if (backup.AppId != game.AppId || backup.Unlocked == null) throw new Exception("That backup is for another game.");
            foreach (var a in achievements) a.Checked = backup.Unlocked.Contains(a.State.Id);
            foreach (var s in stats.Where(s => !s.Protected))
                if (backup.Stats?.GetValueOrDefault(s.State.Id) is { } value) s.Value = value;
            StatList.ItemsSource = stats.ToList();
            GameStatus.Text = "Backup loaded. Press Save to Steam to apply it.";
        }
        catch (Exception e)
        {
            GameStatus.Text = e.Message;
        }
    }

    async Task Save()
    {
        if (busy || achievements.Count == 0) return;
        var changes = achievements.Where(a => a.Open && a.Checked != a.State.Unlocked).ToDictionary(a => a.State.Id, a => a.Checked);
        var numbers = stats.Where(s => !s.Protected && (s.Value ?? "").Trim() is var v && v != "" && v != s.State.Value)
            .ToDictionary(s => s.State.Id, s => s.Value.Trim());
        if (changes.Count == 0 && numbers.Count == 0) { GameStatus.Text = "Nothing to change."; return; }

        int unlock = changes.Count(c => c.Value);
        if (System.Windows.Forms.MessageBox.Show(
                $"Unlock {unlock}, lock {changes.Count - unlock} and change {numbers.Count} stats on your Steam account?",
                "Laurel", System.Windows.Forms.MessageBoxButtons.OKCancel) != System.Windows.Forms.DialogResult.OK) return;

        var current = link;
        Busy(true, "Saving");
        var reply = await current.Ask(new Request("save", Achievements: changes, Stats: numbers));
        if (current != link) return;
        if (reply.Error != null) Busy(false, reply.Error);
        else await Reload(reply.Message);
    }

    // ---- timed unlock ----

    // while it runs only Stop and Back work
    void LockForTimed(bool on)
    {
        StopButton.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Rows.IsEnabled = StatsPanel.IsEnabled = !on;
    }

    async Task StartTimed()
    {
        if (busy || achievements.Count == 0) return;
        var picked = achievements.Where(a => a.Open && !a.State.Unlocked && a.Checked).ToList();
        if (picked.Count == 0)
        {
            GameStatus.Text = "Tick the locked achievements you want first, then press Timed unlock.";
            return;
        }

        using var dialog = new TimedDialog(picked.Count);
        if (dialog.ShowDialog() != System.Windows.Forms.DialogResult.OK) return;
        if (dialog.CommonFirst) picked = picked.OrderByDescending(a => a.State.Percent).ToList();

        var current = link;
        var backup = await current.Ask(new Request("backup"));
        if (current != link) return;
        if (backup.Error != null) { GameStatus.Text = backup.Error; return; }

        var waits = dialog.Waits(picked.Count);
        queue.Clear();
        for (int i = 0; i < picked.Count; i++) queue.Enqueue((picked[i], waits[i]));
        timedTotal = picked.Count;
        timedFailed = 0;
        nextUnlock = DateTime.Now + waits[0];
        Busy(true);
        LockForTimed(true);
        timedTimer.Start();
        await TimedStep();
    }

    async Task TimedStep()
    {
        if (queue.Count == 0) return;
        var next = queue.Peek().Row.State;
        var left = nextUnlock - DateTime.Now;
        if (left > TimeSpan.Zero)
        {
            GameStatus.Text = $"Timed unlock: {timedTotal - queue.Count} of {timedTotal} done. " +
                              $"Next is \"{next.Name}\" in {(int)left.TotalHours:00}:{left:mm\\:ss}.";
            return;
        }

        timedTimer.Stop();
        var current = link;
        var reply = await current.Ask(new Request("save", Achievements: new() { [next.Id] = true }, NoBackup: true));
        if (current != link || queue.Count == 0) return;
        if (reply.Error != null) { StopTimed(reply.Error); return; }
        if (reply.Message.Contains("refused")) timedFailed++;

        queue.Dequeue();
        if (queue.Count > 0)
        {
            nextUnlock = DateTime.Now + queue.Peek().Wait;
            timedTimer.Start();
        }
        else StopTimed(timedFailed > 0 ? $"Timed unlock done. Steam refused {timedFailed}." : "Timed unlock done.");
    }

    void StopTimed(string message)
    {
        timedTimer.Stop();
        queue.Clear();
        LockForTimed(false);
        _ = Reload(message);
    }

    void OnKey(object sender, KeyEventArgs e)
    {
        bool control = (Keyboard.Modifiers & ModifierKeys.Control) != 0;
        if (e.Key == Key.F && control) { (game == null ? GameSearch : RowSearch).Focus(); e.Handled = true; }
        else if (game == null && !GameSearch.IsKeyboardFocused && e.Key is Key.Left or Key.Right) { Move(e.Key == Key.Left ? -1 : 1); e.Handled = true; }
        else if (game == null && e.Key == Key.Enter) { _ = OpenPick(); e.Handled = true; }
        else if (game == null && e.Key == Key.D && control) { FavoritePick(); e.Handled = true; }
        else if (e.Key == Key.Escape && game != null) { CloseGame(); e.Handled = true; }
        else if (e.Key == Key.S && control && game != null) { _ = Save(); e.Handled = true; }
        else if (e.Key == Key.F5)
        {
            if (game == null) _ = Refresh();
            else if (queue.Count == 0) _ = Reload();
            e.Handled = true;
        }
    }
}
