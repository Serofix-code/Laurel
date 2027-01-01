namespace Laurel;

sealed class HoursForm : Form
{
    static HoursForm open;

    readonly TextBox search = new() { Width = 220, PlaceholderText = "Search games" };
    readonly NumericUpDown hours = new() { Width = 70, Maximum = 10000, DecimalPlaces = 1 };
    readonly ListBox games = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly ListBox running = new() { Dock = DockStyle.Fill, HorizontalScrollbar = true, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 44, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button start = new() { Text = "Start", AutoSize = true, Enabled = false };
    List<Game> all = new();
    Dictionary<uint, double> played = new();
    readonly System.Windows.Forms.Timer reread = new() { Interval = 5000 };
    int farming;
    uint wanted;

    public static void Open(uint appId = 0)
    {
        if (open == null || open.IsDisposed) open = new HoursForm();
        open.wanted = appId;
        open.Show();
        open.Activate();
        open.Fill();
    }

    record Line(uint AppId, string Text, string Name = null)
    {
        public override string ToString() => Text;
    }

    HoursForm()
    {
        Text = "Hour farming";
        ClientSize = new Size(900, 440);
        StartPosition = FormStartPosition.CenterScreen;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        var stop = new Button { Text = "Stop selected", AutoSize = true };
        var stopAll = new Button { Text = "Stop all", AutoSize = true };
        var label = new Label { Text = "Hours (0 = until stopped)", AutoSize = true, Margin = new Padding(6, 8, 0, 0) };
        bar.Controls.AddRange(new Control[] { search, label, hours, start, stop, stopAll });

        var split = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 2, RowCount = 2 };
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        split.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50));
        split.RowStyles.Add(new RowStyle(SizeType.AutoSize));
        split.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
        split.Controls.Add(new Label { Text = "Your games", AutoSize = true }, 0, 0);
        split.Controls.Add(new Label { Text = "Farming now", AutoSize = true }, 1, 0);
        split.Controls.Add(games, 0, 1);
        split.Controls.Add(running, 1, 1);

        Controls.Add(split);
        Controls.Add(bar);
        Controls.Add(status);

        search.TextChanged += (_, _) => Fill();
        start.Click += async (_, _) => await Start();
        games.DoubleClick += async (_, _) => await Start();
        stop.Click += (_, _) =>
        {
            if (running.SelectedItem is Line l && Farm.Sessions.FirstOrDefault(s => s.AppId == l.AppId) is { } s) Farm.Stop(s);
        };
        stopAll.Click += (_, _) => Farm.StopAll();
        Farm.Changed += Show_;
        FormClosed += (_, _) => { Farm.Changed -= Show_; reread.Dispose(); };
        // Steam writes the new total a little after a game stops
        reread.Tick += (_, _) => { reread.Stop(); Fill(); };
        farming = Farm.Sessions.Count;
        Load += async (_, _) =>
        {
            Theme.Apply(this);
            await LoadGames();
        };
        status.Text = "Reading your games...";
        Show_();
    }

    async Task LoadGames()
    {
        try
        {
            all = await Task.Run(() =>
            {
                using var steam = new SteamClient();
                return Steam.Games(steam.OwnsApp, all: true);
            });
        }
        catch (Exception e)
        {
            if (!IsDisposed) status.Text = e.Message;
            return;
        }
        if (IsDisposed) return;
        start.Enabled = true;
        status.Text = "The games aren't started, Steam just counts them as running. Stop a game here before you play it.";
        Fill();
    }

    void Fill()
    {
        played = Steam.Hours();
        uint selected = (games.SelectedItem as Line)?.AppId ?? 0;
        int top = games.TopIndex;
        var shown = all.Where(g => g.Name.Contains(search.Text.Trim(), StringComparison.CurrentCultureIgnoreCase));
        games.BeginUpdate();
        games.Items.Clear();
        foreach (var g in shown) games.Items.Add(new Line(g.AppId,
            played.TryGetValue(g.AppId, out double h) ? $"{g.Name}   ({h:N1} h)" : g.Name, g.Name));
        games.EndUpdate();
        games.SelectedItem = games.Items.Cast<Line>().FirstOrDefault(l => l.AppId == (wanted != 0 ? wanted : selected));
        if (wanted == 0 && top < games.Items.Count) games.TopIndex = top;
        if (games.Items.Count == 0) return; // not loaded yet
        if (wanted != 0 && games.SelectedIndex >= 0) games.TopIndex = games.SelectedIndex;
        wanted = 0;
    }

    async Task Start()
    {
        if (!start.Enabled || games.SelectedItem is not Line l) return;
        start.Enabled = false;
        string problem = await Farm.Start(l.AppId, l.Name, (double)hours.Value);
        if (IsDisposed) return;
        start.Enabled = true;
        status.Text = problem ?? $"Farming {l.Name}. You can close this window.";
    }

    // refreshes the running list without losing the selection
    void Show_()
    {
        uint selected = (running.SelectedItem as Line)?.AppId ?? 0;
        running.BeginUpdate();
        running.Items.Clear();
        foreach (var s in Farm.Sessions)
        {
            var time = DateTime.Now - s.Started;
            string limit = s.Hours > 0 ? $" of {s.Hours:0.#} h" : "";
            string before = s.Before is { } b ? $"   (Steam had {b:N1} h)" : "";
            running.Items.Add(new Line(s.AppId, $"{(int)time.TotalHours:00}:{time:mm\\:ss}{limit}   {s.Name}{before}"));
        }
        running.SelectedItem = running.Items.Cast<Line>().FirstOrDefault(l => l.AppId == selected);
        running.EndUpdate();
        if (Farm.Sessions.Count < farming) reread.Start();
        farming = Farm.Sessions.Count;
    }
}
