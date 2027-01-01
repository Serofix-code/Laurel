namespace Laurel;

sealed class GameForm : Form
{
    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true };
    readonly DataGridView grid = new()
    {
        Dock = DockStyle.Fill, Visible = false, AllowUserToAddRows = false, AllowUserToDeleteRows = false,
        RowHeadersVisible = false, AutoSizeColumnsMode = DataGridViewAutoSizeColumnsMode.Fill, BorderStyle = BorderStyle.None
    };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    readonly ImageList icons = new() { ImageSize = new Size(40, 40), ColorDepth = ColorDepth.Depth32Bit };
    readonly System.Windows.Forms.Timer iconTimer = new() { Interval = 300 };
    readonly uint appId;
    readonly List<Achievement> achievements;
    readonly List<Stat> stats;
    SteamSession session;
    bool filling;
    int iconTries;

    public GameForm(uint appId)
    {
        this.appId = appId;
        var schema = Steam.Schema(appId);
        achievements = schema.List;
        stats = schema.Stats;
        Text = "Laurel: " + (Steam.Name(appId) ?? schema.GameName ?? appId.ToString());
        ClientSize = new Size(1000, 680);

        icons.Images.Add("blank", new Bitmap(40, 40));
        view.SmallImageList = icons;
        view.Columns.Add("Achievement", 280);
        view.Columns.Add("Description", 440);
        view.Columns.Add("Unlocked", 150);
        view.Columns.Add("", 90);
        Theme.Headers(view);

        grid.Columns.Add("name", "Stat");
        grid.Columns.Add("value", "Value");
        grid.Columns.Add("note", "");
        grid.Columns["name"].ReadOnly = grid.Columns["note"].ReadOnly = true;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        bar.Controls.Add(Button("Achievements", () => ShowStats(false)));
        bar.Controls.Add(Button($"Stats ({stats.Count})", () => ShowStats(true)));
        bar.Controls.Add(Button("Check all", () => CheckAll(true)));
        bar.Controls.Add(Button("Uncheck all", () => CheckAll(false)));
        bar.Controls.Add(Button("Reload", Fill));
        bar.Controls.Add(Button("Backup", MakeBackup));
        bar.Controls.Add(Button("Restore", Restore));
        bar.Controls.Add(Button("Save to Steam", Save));

        Controls.Add(view);
        Controls.Add(grid);
        Controls.Add(bar);
        Controls.Add(status);

        view.ItemCheck += (_, e) =>
        {
            if (!filling && ((Achievement)view.Items[e.Index].Tag).Protected) e.NewValue = e.CurrentValue;
        };
        iconTimer.Tick += (_, _) => LoadIcons();
        Load += (_, _) => Theme.Apply(this);
        Shown += (_, _) => Connect();
        FormClosed += (_, _) => { iconTimer.Stop(); session?.Dispose(); };
    }

    static Button Button(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true, Padding = new Padding(4, 2, 4, 2) };
        b.Click += (_, _) => click();
        return b;
    }

    void ShowStats(bool show)
    {
        grid.Visible = show;
        view.Visible = !show;
    }

    void Connect()
    {
        try
        {
            if (achievements.Count == 0) throw new Exception("No achievement data for this game.");
            session = new SteamSession(appId, achievements[0].Id);
            Fill();
        }
        catch (Exception e)
        {
            status.Text = e.Message;
        }
    }

    void Fill()
    {
        if (session == null) return;
        filling = true;
        view.BeginUpdate();
        view.Items.Clear();
        foreach (var a in achievements)
        {
            uint time = session.UnlockTime(a.Id);
            var item = new ListViewItem(new[]
            {
                a.Name, a.Description,
                time > 0 ? DateTimeOffset.FromUnixTimeSeconds(time).LocalDateTime.ToString("g") : "",
                a.Protected ? "protected" : ""
            })
            {
                Tag = a,
                Checked = session.IsUnlocked(a.Id) == true,
                ToolTipText = a.Description,
                ImageKey = "blank"
            };
            if (a.Protected) item.ForeColor = Color.Gray;
            view.Items.Add(item);
        }
        view.ShowItemToolTips = true;
        view.EndUpdate();
        filling = false;

        grid.Rows.Clear();
        foreach (var s in stats)
        {
            int row = grid.Rows.Add(s.Name, session.ReadStat(s) ?? "",
                s.Protected ? "protected" : s.IncrementOnly ? "can only go up" : "");
            grid.Rows[row].Tag = s;
            grid.Rows[row].Cells["value"].ReadOnly = s.Protected;
        }

        iconTries = 0;
        LoadIcons();
        iconTimer.Start();

        int locked = achievements.Count(a => a.Protected);
        status.Text = $"{view.CheckedItems.Count} of {achievements.Count} unlocked" +
            (locked > 0 ? $". {locked} are set by the game's server and can't be changed here." : "");
    }

    // Steam fetches the pictures in the background, so this runs a few times
    void LoadIcons()
    {
        session.Pump();
        bool missing = false;
        foreach (ListViewItem item in view.Items)
        {
            var a = (Achievement)item.Tag;
            string key = a.Id + (session.IsUnlocked(a.Id) == true ? "+" : "-");
            if (!icons.Images.ContainsKey(key))
            {
                var picture = session.Icon(a.Id);
                if (picture == null) { missing = true; continue; }
                icons.Images.Add(key, picture);
            }
            if (item.ImageKey != key) item.ImageKey = key;
        }
        if (!missing || ++iconTries > 60) iconTimer.Stop();
    }

    void CheckAll(bool value)
    {
        foreach (ListViewItem item in view.Items) item.Checked = value;
    }

    void MakeBackup()
    {
        if (session == null) return;
        Backup.Save(session, appId, achievements, stats);
        status.Text = "Backup saved.";
    }

    // only fills in the window, nothing changes until Save to Steam
    void Restore()
    {
        if (session == null) return;
        Directory.CreateDirectory(Backup.Folder(appId));
        using var dialog = new OpenFileDialog { InitialDirectory = Backup.Folder(appId), Filter = "Laurel backup|*.json" };
        if (dialog.ShowDialog(this) != DialogResult.OK) return;
        try
        {
            var backup = Backup.Load(dialog.FileName);
            if (backup.AppId != appId || backup.Unlocked == null) throw new Exception("That backup is for another game.");
            foreach (ListViewItem item in view.Items) item.Checked = backup.Unlocked.Contains(((Achievement)item.Tag).Id);
            foreach (DataGridViewRow row in grid.Rows)
            {
                var s = (Stat)row.Tag;
                if (!s.Protected && backup.Stats?.GetValueOrDefault(s.Id) is { } value) row.Cells["value"].Value = value;
            }
            status.Text = "Backup loaded. Press Save to Steam to apply it.";
        }
        catch (Exception e)
        {
            status.Text = e.Message;
        }
    }

    void Save()
    {
        if (session == null) return;
        grid.EndEdit();

        var changes = view.Items.Cast<ListViewItem>()
            .Select(i => (A: (Achievement)i.Tag, Want: i.Checked))
            .Where(c => !c.A.Protected && session.IsUnlocked(c.A.Id) != c.Want)
            .ToList();
        var numbers = grid.Rows.Cast<DataGridViewRow>()
            .Select(r => (S: (Stat)r.Tag, Value: r.Cells["value"].Value?.ToString().Trim() ?? ""))
            .Where(c => !c.S.Protected && c.Value != "" && c.Value != session.ReadStat(c.S))
            .ToList();
        if (changes.Count == 0 && numbers.Count == 0) { status.Text = "Nothing to change."; return; }

        int unlock = changes.Count(c => c.Want);
        if (MessageBox.Show(this,
                $"Unlock {unlock}, lock {changes.Count - unlock} and change {numbers.Count} stats on your Steam account?",
                "Laurel", MessageBoxButtons.OKCancel) != DialogResult.OK) return;

        Backup.Save(session, appId, achievements, stats);
        int failed = numbers.Count(c => !session.WriteStat(c.S, c.Value));
        failed += changes.Count(c => !session.TryChange(c.A.Id, c.Want));
        bool stored = session.Store();
        Fill();
        int total = changes.Count + numbers.Count;
        status.Text = !stored ? "Steam refused to save."
            : failed > 0 ? $"Saved, but Steam refused {failed} of {total}."
            : $"Saved {total} changes.";
    }
}
