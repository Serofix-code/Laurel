using System.Diagnostics;

namespace Laurel;

sealed class LibraryForm : Form
{
    readonly TextBox search = new() { Dock = DockStyle.Top, PlaceholderText = "Search" };
    readonly ListView view = new() { Dock = DockStyle.Fill, View = View.Details, FullRowSelect = true, MultiSelect = false };
    List<Game> games = new();

    public LibraryForm()
    {
        Text = "Laurel";
        ClientSize = new Size(760, 560);
        view.Columns.Add("Game", 420);
        view.Columns.Add("Installed", 80);
        view.Columns.Add("Achievements", 110);
        view.Columns.Add("Protected", 100);
        Controls.Add(view);
        Controls.Add(search);

        search.TextChanged += (_, _) => Fill();
        view.ItemActivate += (_, _) => Open((Game)view.SelectedItems[0].Tag);
        Load += async (_, _) =>
        {
            Text = "Laurel (loading)";
            games = await Task.Run(Steam.Games);
            Text = "Laurel";
            Fill();
        };
    }

    void Fill()
    {
        view.BeginUpdate();
        view.Items.Clear();
        foreach (var g in games.Where(g => g.Name.Contains(search.Text, StringComparison.CurrentCultureIgnoreCase)
                                          || g.AppId.ToString() == search.Text))
            view.Items.Add(new ListViewItem(new[] { g.Name, g.Installed ? "yes" : "", g.Total.ToString(),
                g.Protected > 0 ? g.Protected.ToString() : "" }) { Tag = g });
        view.EndUpdate();
    }

    static void Open(Game game) =>
        Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--game {game.AppId}") { UseShellExecute = false });
}
