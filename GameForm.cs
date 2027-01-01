namespace Laurel;

sealed class GameForm : Form
{
    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Details, CheckBoxes = true, FullRowSelect = true };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 26, TextAlign = ContentAlignment.MiddleLeft };
    readonly uint appId;
    readonly List<Achievement> achievements;
    SteamSession session;
    bool filling;

    public GameForm(uint appId)
    {
        this.appId = appId;
        var schema = Steam.Schema(appId);
        achievements = schema.List;
        Text = "Laurel: " + (Steam.Name(appId) ?? schema.GameName ?? appId.ToString());
        ClientSize = new Size(820, 560);

        view.Columns.Add("Achievement", 240);
        view.Columns.Add("Description", 440);
        view.Columns.Add("", 100);

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true };
        bar.Controls.Add(Button("Check all", () => CheckAll(true)));
        bar.Controls.Add(Button("Uncheck all", () => CheckAll(false)));
        bar.Controls.Add(Button("Reload", Fill));
        bar.Controls.Add(Button("Save to Steam", Save));

        Controls.Add(view);
        Controls.Add(bar);
        Controls.Add(status);

        view.ItemCheck += (_, e) =>
        {
            if (!filling && ((Achievement)view.Items[e.Index].Tag).Protected) e.NewValue = e.CurrentValue;
        };
        Shown += (_, _) => Connect();
        FormClosed += (_, _) => session?.Dispose();
    }

    static Button Button(string text, Action click)
    {
        var b = new Button { Text = text, AutoSize = true };
        b.Click += (_, _) => click();
        return b;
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
        view.Items.Clear();
        foreach (var a in achievements)
        {
            var item = new ListViewItem(new[] { a.Name, a.Description, a.Protected ? "protected" : "" })
            {
                Tag = a,
                Checked = session.IsUnlocked(a.Id) == true
            };
            if (a.Protected) item.ForeColor = SystemColors.GrayText;
            view.Items.Add(item);
        }
        filling = false;
        int locked = achievements.Count(a => a.Protected);
        status.Text = $"{view.CheckedItems.Count} of {achievements.Count} unlocked" +
            (locked > 0 ? $". {locked} are set by the game's server and can't be changed here." : "");
    }

    void CheckAll(bool value)
    {
        foreach (ListViewItem item in view.Items) item.Checked = value;
    }

    void Save()
    {
        if (session == null) return;
        var changes = view.Items.Cast<ListViewItem>()
            .Select(i => (A: (Achievement)i.Tag, Want: i.Checked))
            .Where(c => !c.A.Protected && session.IsUnlocked(c.A.Id) != c.Want)
            .ToList();
        if (changes.Count == 0) { status.Text = "Nothing to change."; return; }

        int unlock = changes.Count(c => c.Want);
        if (MessageBox.Show(this, $"Unlock {unlock} and lock {changes.Count - unlock} on your Steam account?",
                "Laurel", MessageBoxButtons.OKCancel) != DialogResult.OK) return;

        int failed = changes.Count(c => !session.TryChange(c.A.Id, c.Want));
        bool stored = session.Store();
        Fill();
        status.Text = !stored ? "Steam refused to save."
            : failed > 0 ? $"Saved, but Steam refused {failed}."
            : $"Saved {changes.Count} changes.";
    }
}
