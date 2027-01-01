namespace Laurel;

sealed class GameView : UserControl
{
    public event Action Back;

    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true, ShowItemToolTips = true };
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, Visible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None
    };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    readonly Label title = new() { AutoSize = true, Padding = new Padding(8, 7, 8, 0) };
    readonly TextBox search = new() { Width = 220, PlaceholderText = "Search (Ctrl+F)" };
    readonly ComboBox filter = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 120, FlatStyle = FlatStyle.Flat };
    readonly ComboBox sort = new() { DropDownStyle = ComboBoxStyle.DropDownList, Width = 140, FlatStyle = FlatStyle.Flat };
    readonly Button statsButton, retry, stop;
    readonly System.Windows.Forms.Timer timedTimer = new() { Interval = 1000 };
    readonly Queue<(AchievementState Achievement, TimeSpan Wait)> queue = new();
    DateTime nextUnlock;
    int timedTotal, timedFailed;
    public bool Running => queue.Count > 0;
    readonly List<Control> actions = new();
    readonly ImageList icons = new() { ImageSize = new Size(40, 40), ColorDepth = ColorDepth.Depth32Bit };
    readonly System.Windows.Forms.Timer iconTimer = new() { Interval = 400 };
    readonly Dictionary<string, bool> wanted = new(); // what is ticked, also for rows filtered away
    readonly uint appId;
    Worker.Link link;
    List<AchievementState> achievements = new();
    bool filling, busy;
    int iconTries;

    public GameView(Game game)
    {
        appId = game.AppId;
        Dock = DockStyle.Fill;
        title.Text = game.Name;

        icons.Images.Add("blank", new Bitmap(40, 40));
        view.SmallImageList = icons;
        view.Columns.Add("Achievement", 260);
        view.Columns.Add("Description", 380);
        view.Columns.Add("Players", 70);
        view.Columns.Add("Unlocked", 140);
        view.Columns.Add("", 80);
        Theme.Headers(view);
        view.Resize += (_, _) => view.Columns[4].Width = Math.Max(80, view.ClientSize.Width
            - view.Columns.Cast<ColumnHeader>().Take(4).Sum(c => c.Width) - SystemInformation.VerticalScrollBarWidth);

        grid.Columns.Add("name", "Stat");
        grid.Columns.Add("value", "Value");
        grid.Columns.Add("note", "");
        grid.Columns["name"].ReadOnly = grid.Columns["note"].ReadOnly = true;

        filter.Items.AddRange(new object[] { "All", "Locked", "Unlocked", "Hidden", "Protected" });
        sort.Items.AddRange(new object[] { "Game order", "Rarest first", "Most common", "Name" });
        filter.SelectedIndex = sort.SelectedIndex = 0;

        var top = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        top.Controls.Add(Button("Back (Esc)", () => Back?.Invoke(), false));
        top.Controls.Add(title);
        top.Controls.AddRange(new Control[] { search, filter, sort });

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        statsButton = Button("Stats", () => ShowStats(!grid.Visible));
        bar.Controls.Add(statsButton);
        bar.Controls.Add(Button("Check all", () => CheckShown(true)));
        bar.Controls.Add(Button("Uncheck all", () => CheckShown(false)));
        bar.Controls.Add(Button("Reload", () => _ = Reload()));
        bar.Controls.Add(Button("Backup", () => _ = MakeBackup()));
        bar.Controls.Add(Button("Restore", Restore));
        bar.Controls.Add(Button("Save to Steam (Ctrl+S)", () => _ = Save()));
        bar.Controls.Add(Button("Timed unlock", () => _ = StartTimed()));
        stop = Button("Stop timed unlock", () => StopTimed("Stopped."), false);
        stop.Visible = false;
        bar.Controls.Add(stop);
        retry = Button("Try again", () => _ = Reconnect(), false);
        retry.Visible = false;
        bar.Controls.Add(retry);

        Controls.Add(view);
        Controls.Add(grid);
        Controls.Add(bar);
        Controls.Add(top);
        Controls.Add(status);

        view.ItemCheck += (_, e) =>
        {
            if (filling) return;
            var a = (AchievementState)view.Items[e.Index].Tag;
            if (a.Protected) e.NewValue = e.CurrentValue;
            else wanted[a.Id] = e.NewValue == CheckState.Checked;
        };
        search.TextChanged += (_, _) => Fill();
        filter.SelectedIndexChanged += (_, _) => Fill();
        sort.SelectedIndexChanged += (_, _) => Fill();
        iconTimer.Tick += async (_, _) => await LoadIcons();
        timedTimer.Tick += async (_, _) => await TimedStep();
    }

    Button Button(string text, Action click, bool needsSteam = true)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(4, 2, 4, 2) };
        b.Click += (_, _) => click();
        if (needsSteam) actions.Add(b);
        return b;
    }

    public bool Shortcut(Keys keys)
    {
        switch (keys)
        {
            case Keys.Escape: Back?.Invoke(); return true;
            case Keys.Control | Keys.S or Keys.F5 when Running: return true;
            case Keys.Control | Keys.F: search.Focus(); search.SelectAll(); return true;
            case Keys.Control | Keys.S: _ = Save(); return true;
            case Keys.F5: _ = Reload(); return true;
            default: return false;
        }
    }

    public Task Start()
    {
        link = new Worker.Link(appId);
        return Reload();
    }

    Task Reconnect()
    {
        link?.Dispose();
        return Start();
    }

    void Busy(bool value, string text = null)
    {
        busy = value;
        foreach (var c in actions) c.Enabled = !value && achievements.Count > 0;
        if (text != null) status.Text = text;
    }

    async Task Reload(string done = null)
    {
        Busy(true, "Loading from Steam");
        var reply = await link.Ask(new Request("state"));
        if (IsDisposed) return;
        retry.Visible = reply.Error != null;
        if (reply.Error != null)
        {
            achievements = new();
            view.Items.Clear();
            Busy(false, reply.Error);
            return;
        }

        achievements = reply.Achievements;
        wanted.Clear();
        foreach (var a in achievements) wanted[a.Id] = a.Unlocked;

        grid.Rows.Clear();
        foreach (var s in reply.Stats)
        {
            int row = grid.Rows.Add(s.Name, s.Value, s.Protected ? "protected" : s.IncrementOnly ? "can only go up" : "");
            grid.Rows[row].Tag = s;
            grid.Rows[row].Cells["value"].ReadOnly = s.Protected;
        }
        statsButton.Text = grid.Visible ? "Achievements" : $"Stats ({grid.Rows.Count})";

        Fill();
        Busy(false, done ?? Summary());
        iconTries = 0;
        iconTimer.Start();
    }

    string Summary()
    {
        int locked = achievements.Count(a => a.Protected);
        string counts = Program.Demo ? $"{achievements.Count} achievements"
            : $"{achievements.Count(a => a.Unlocked)} of {achievements.Count} unlocked";
        return counts + (locked > 0 ? $". {locked} are set by the game's server and can't be changed here." : "");
    }

    void Fill()
    {
        IEnumerable<AchievementState> shown = achievements.Where(a =>
            a.Name.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)
            || a.Description.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase));
        shown = filter.SelectedIndex switch
        {
            1 => shown.Where(a => !a.Unlocked),
            2 => shown.Where(a => a.Unlocked),
            3 => shown.Where(a => a.Hidden),
            4 => shown.Where(a => a.Protected),
            _ => shown
        };
        shown = sort.SelectedIndex switch
        {
            1 => shown.OrderBy(a => a.Percent < 0 ? 101 : a.Percent),
            2 => shown.OrderByDescending(a => a.Percent),
            3 => shown.OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase),
            _ => shown
        };

        filling = true;
        view.BeginUpdate();
        view.Items.Clear();
        foreach (var a in shown)
        {
            var item = new ListViewItem(new[]
            {
                a.Name, a.Description,
                a.Percent >= 0 ? a.Percent.ToString("0.0") + "%" : "",
                a.Time > 0 && !Program.Demo ? DateTimeOffset.FromUnixTimeSeconds(a.Time).LocalDateTime.ToString("g") : "",
                a.Protected ? "protected" : a.Hidden ? "hidden" : ""
            })
            {
                Tag = a,
                Checked = !Program.Demo && wanted[a.Id],
                ToolTipText = a.Description,
                ImageKey = icons.Images.ContainsKey(Key(a)) ? Key(a) : "blank"
            };
            if (a.Protected) item.ForeColor = Color.Gray;
            view.Items.Add(item);
        }
        view.EndUpdate();
        filling = false;
    }

    static string Key(AchievementState a) => a.Id + (a.Unlocked ? "+" : "-");

    // Steam fetches the pictures in the background, so this runs a few times
    async Task LoadIcons()
    {
        var missing = achievements.Where(a => !icons.Images.ContainsKey(Key(a))).ToList();
        if (missing.Count == 0 || ++iconTries > 40) { iconTimer.Stop(); return; }
        if (busy) return;

        iconTimer.Stop();
        var reply = await link.Ask(new Request("icons", Ids: missing.Take(60).Select(a => a.Id).ToList()));
        if (IsDisposed || reply.Icons == null) return;
        foreach (var a in missing)
            if (reply.Icons.TryGetValue(a.Id, out var data) && !icons.Images.ContainsKey(Key(a)))
            {
                var memory = new MemoryStream(Convert.FromBase64String(data)); // GDI+ needs it to stay open
                icons.Images.Add(Key(a), Image.FromStream(memory));
            }
        foreach (ListViewItem item in view.Items)
        {
            string key = Key((AchievementState)item.Tag);
            if (icons.Images.ContainsKey(key) && item.ImageKey != key) item.ImageKey = key;
        }
        iconTimer.Start();
    }

    void ShowStats(bool show)
    {
        grid.Visible = show;
        view.Visible = !show;
        statsButton.Text = show ? "Achievements" : $"Stats ({grid.Rows.Count})";
    }

    // only the rows that are showing, so a filter narrows what gets ticked
    void CheckShown(bool value)
    {
        foreach (ListViewItem item in view.Items) item.Checked = value;
    }

    async Task MakeBackup()
    {
        var reply = await link.Ask(new Request("backup"));
        status.Text = reply.Error ?? reply.Message;
    }

    // only fills in the window, nothing changes until Save to Steam
    void Restore()
    {
        Directory.CreateDirectory(Backup.Folder(appId));
        using var dialog = new OpenFileDialog { InitialDirectory = Backup.Folder(appId), Filter = "Laurel backup|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var backup = Backup.Load(dialog.FileName);
            if (backup.AppId != appId || backup.Unlocked == null) throw new Exception("That backup is for another game.");
            foreach (var a in achievements.Where(a => !a.Protected)) wanted[a.Id] = backup.Unlocked.Contains(a.Id);
            foreach (DataGridViewRow row in grid.Rows)
            {
                var s = (StatState)row.Tag;
                if (!s.Protected && backup.Stats?.GetValueOrDefault(s.Id) is { } value) row.Cells["value"].Value = value;
            }
            filter.SelectedIndex = 0;
            search.Clear();
            Fill();
            status.Text = "Backup loaded. Press Save to Steam to apply it.";
        }
        catch (Exception e)
        {
            status.Text = e.Message;
        }
    }

    async Task Save()
    {
        if (busy || achievements.Count == 0) return;
        grid.EndEdit();

        var changes = achievements.Where(a => !a.Protected && wanted[a.Id] != a.Unlocked).ToDictionary(a => a.Id, a => wanted[a.Id]);
        var numbers = grid.Rows.Cast<DataGridViewRow>()
            .Select(r => (S: (StatState)r.Tag, Value: r.Cells["value"].Value?.ToString().Trim() ?? ""))
            .Where(c => !c.S.Protected && c.Value != "" && c.Value != c.S.Value)
            .ToDictionary(c => c.S.Id, c => c.Value);
        if (changes.Count == 0 && numbers.Count == 0) { status.Text = "Nothing to change."; return; }

        int unlock = changes.Count(c => c.Value);
        if (MessageBox.Show(this,
                $"Unlock {unlock}, lock {changes.Count - unlock} and change {numbers.Count} stats on your Steam account?",
                "Laurel", MessageBoxButtons.OKCancel) != DialogResult.OK) return;

        Busy(true, "Saving");
        var reply = await link.Ask(new Request("save", Achievements: changes, Stats: numbers));
        if (IsDisposed) return;
        if (reply.Error != null) Busy(false, reply.Error);
        else await Reload(reply.Message);
    }

    // true when it is fine to leave, asking first if a timed unlock is going
    public bool CanLeave() => !Running || MessageBox.Show(this,
        $"A timed unlock still has {queue.Count} to go. Stop it?", "Laurel", MessageBoxButtons.YesNo) == DialogResult.Yes;

    async Task StartTimed()
    {
        if (busy || achievements.Count == 0) return;
        var picked = achievements.Where(a => !a.Protected && !a.Unlocked && wanted[a.Id]).ToList();
        if (picked.Count == 0)
        {
            status.Text = "Tick the locked achievements you want first, then press Timed unlock.";
            return;
        }

        using var dialog = new TimedDialog(picked.Count);
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        if (dialog.CommonFirst) picked = picked.OrderByDescending(a => a.Percent).ToList();

        var backup = await link.Ask(new Request("backup"));
        if (backup.Error != null) { status.Text = backup.Error; return; }

        var waits = dialog.Waits(picked.Count);
        queue.Clear();
        for (int i = 0; i < picked.Count; i++) queue.Enqueue((picked[i], waits[i]));
        timedTotal = picked.Count;
        timedFailed = 0;
        nextUnlock = DateTime.Now + waits[0];
        Busy(true);
        view.Enabled = grid.Enabled = false;
        stop.Visible = true;
        timedTimer.Start();
        await TimedStep();
    }

    // waits count from the last unlock, so a sleeping PC doesn't dump them all at once
    async Task TimedStep()
    {
        if (!Running) return;
        var (next, _) = queue.Peek();
        var left = nextUnlock - DateTime.Now;
        if (left > TimeSpan.Zero)
        {
            status.Text = $"Timed unlock: {timedTotal - queue.Count} of {timedTotal} done. " +
                          $"Next is \"{next.Name}\" in {(int)left.TotalHours:00}:{left:mm\\:ss}.";
            return;
        }

        timedTimer.Stop();
        var reply = await link.Ask(new Request("save", Achievements: new() { [next.Id] = true }, NoBackup: true));
        if (IsDisposed || !Running) return;
        if (reply.Error != null) { StopTimed(reply.Error); return; }
        if (reply.Message.Contains("refused")) timedFailed++;

        queue.Dequeue();
        if (Running)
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
        stop.Visible = false;
        view.Enabled = grid.Enabled = true;
        _ = Reload(message);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            iconTimer.Dispose();
            timedTimer.Dispose();
            link?.Dispose();
            icons.Dispose();
        }
        base.Dispose(disposing);
    }
}
