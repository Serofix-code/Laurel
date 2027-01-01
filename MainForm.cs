namespace Laurel;

sealed class MainForm : Form
{
    readonly LibraryView library = new();
    GameView game;

    public MainForm()
    {
        var settings = Settings.Current;
        Text = "Laurel";
        Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath);
        MinimumSize = new Size(900, 560);
        ClientSize = new Size(settings.Width, settings.Height);
        StartPosition = FormStartPosition.CenterScreen;
        if (settings.Maximized) WindowState = FormWindowState.Maximized;

        Controls.Add(library);
        library.Opened += Open;
        library.SwitchView += () => { settings.Modern = true; Close(); };

        Load += async (_, _) =>
        {
            Theme.Apply(this);
            await library.Reload();
        };
        FormClosing += (_, e) =>
        {
            if (game?.CanLeave() == false) { e.Cancel = true; return; }
            settings.Maximized = WindowState == FormWindowState.Maximized;
            if (WindowState == FormWindowState.Normal) (settings.Width, settings.Height) = (ClientSize.Width, ClientSize.Height);
            settings.Save();
        };
        FormClosed += (_, _) => game?.Dispose();
    }

    public async void Open(Game picked)
    {
        if (game != null) return;
        Settings.Current.Opened(picked.AppId);
        game = new GameView(picked);
        game.Back += CloseGame;
        Controls.Add(game);
        Theme.Apply((Control)game);
        library.Visible = false;
        Text = "Laurel: " + picked.Name;
        await game.Start();
    }

    void CloseGame()
    {
        if (game == null || !game.CanLeave()) return;
        var old = game;
        game = null;
        library.Visible = true;
        Controls.Remove(old);
        old.Dispose();
        Text = "Laurel";
        library.Fill();
    }

    protected override bool ProcessCmdKey(ref Message msg, Keys keys) =>
        (game?.Shortcut(keys) ?? library.Shortcut(keys)) || base.ProcessCmdKey(ref msg, keys);
}
