namespace Laurel;

sealed class HistoryForm : Form
{
    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, BorderStyle = BorderStyle.None };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 28, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button undo = new() { Text = "Undo selected", AutoSize = true };

    public static void Open()
    {
        using var form = new HistoryForm();
        form.ShowDialog();
    }

    HistoryForm()
    {
        Text = "History";
        ClientSize = new Size(820, 480);
        StartPosition = FormStartPosition.CenterScreen;
        view.Columns.Add("When", 150);
        view.Columns.Add("Game", 220);
        view.Columns.Add("What", 420);
        Theme.Headers(view);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        bar.Controls.Add(undo);
        Controls.Add(view);
        Controls.Add(bar);
        Controls.Add(status);

        undo.Click += async (_, _) => await Undo();
        Load += (_, _) => Theme.Apply(this);
        Fill();
    }

    void Fill()
    {
        view.Items.Clear();
        foreach (var c in Enumerable.Reverse(History.Read()))
        {
            string what = c.IsStat ? $"{c.Name}: {c.Before} to {c.After}" : (c.Unlocked ? "Unlocked " : "Locked ") + c.Name;
            view.Items.Add(new ListViewItem(new[] { c.Time.ToString("g"), c.Game, what }) { Tag = c });
        }
        status.Text = view.Items.Count == 0 ? "Nothing changed yet."
            : "Select lines and press Undo. Unlocking something again gives it a new date.";
    }

    async Task Undo()
    {
        // newest first, so the oldest selected line decides what it goes back to
        var picked = view.SelectedItems.Cast<ListViewItem>().Select(i => (Change)i.Tag).ToList();
        if (picked.Count == 0) return;
        if (MessageBox.Show(this, $"Undo {picked.Count} changes on your Steam account?", "Laurel",
                MessageBoxButtons.OKCancel) != DialogResult.OK) return;

        undo.Enabled = false;
        string problem = null;
        foreach (var game in picked.GroupBy(c => c.AppId))
        {
            var achievements = new Dictionary<string, bool>();
            var stats = new Dictionary<string, string>();
            foreach (var c in game)
                if (c.IsStat) stats[c.Id] = c.Before;
                else achievements[c.Id] = !c.Unlocked;

            status.Text = "Undoing " + game.First().Game;
            using var link = new Worker.Link(game.Key);
            var reply = await link.Ask(new Request("save", Achievements: achievements, Stats: stats));
            problem = reply.Error ?? problem;
        }
        if (IsDisposed) return;
        Fill();
        undo.Enabled = true;
        status.Text = problem ?? "Done.";
    }
}
