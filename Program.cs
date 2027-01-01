namespace Laurel;

static class Program
{
    // hides progress and dates, for taking screenshots
    public static readonly bool Demo = Environment.GetEnvironmentVariable("LAUREL_DEMO") == "1";

    [STAThread]
    static int Main(string[] args)
    {
        if (args.Length == 2 && args[0] == "--worker" && uint.TryParse(args[1], out uint id))
        {
            Worker.Run(id);
            return 0;
        }

        ApplicationConfiguration.Initialize();

        if (args.Length == 2 && args[0] == "--standin")
        {
            StandIn.Show(args[1]);
            return 0;
        }

        // read only checks, they write a text file and change nothing
        if (args.Length == 2 && args[0] == "--list")
        {
            try
            {
                using var steam = new SteamClient();
                File.WriteAllLines(args[1], Steam.Games(steam.OwnsApp)
                    .Select(g => $"{g.AppId}\t{g.Total}\t{g.Protected}\t{g.Installed}\t{g.Name}\t{g.Done}"));
                return 0;
            }
            catch (Exception e)
            {
                File.WriteAllText(args[1], e.Message);
                return 1;
            }
        }
        if (args.Length == 3 && args[0] == "--check" && uint.TryParse(args[1], out uint checkId))
        {
            var result = Task.Run(async () =>
            {
                using var link = new Worker.Link(checkId);
                var state = await link.Ask(new Request("state"));
                if (state.Error != null) return state.Error;
                var icons = await link.Ask(new Request("icons", Ids: state.Achievements.Select(a => a.Id).ToList()));
                var list = state.Achievements;
                return $"{list.Count(a => a.Unlocked)} of {list.Count} unlocked, {list.Count(a => a.Time > 0)} with dates, " +
                       $"{list.Count(a => a.Percent >= 0)} with percent, {icons.Icons?.Count} icons, " +
                       $"{state.Stats.Count(s => s.Value != "")} of {state.Stats.Count} stats read";
            }).Result;
            File.WriteAllText(args[2], result);
            return 0;
        }

        Game first = null;
        if (args.Length == 2 && args[0] == "--open" && uint.TryParse(args[1], out uint open))
            first = new Game(open, Steam.Name(open) ?? "App " + open, false, 0, 0, -1, false);

        if (args.Length == 2 && args[0] == "--updated" && int.TryParse(args[1], out int old)) Updates.AfterUpdate(old);

        // a second copy would farm on its own, and stopping a game in one leaves it running in the other
        using var only = new Mutex(true, Environment.GetEnvironmentVariable("LAUREL_DATA") == null ? "LaurelWindow" : null, out bool alone);
        if (!alone)
        {
            MessageBox.Show("Laurel is already running. Look for its icon by the clock, and quit it there if you want to start this one.", "Laurel");
            return 0;
        }

        Updates.Tidy();
        StandIn.Tidy();
        Settings.Current.Modern = false; // always starts in the classic view

        Runner.Load();
        Tray.Start();

        // each view closes itself to switch, so keep going while the choice changes
        bool modern;
        do
        {
            modern = Settings.Current.Modern;
            if (modern)
            {
                var window = new ModernWindow(first);
                System.Windows.Forms.Integration.ElementHost.EnableModelessKeyboardInterop(window);
                window.ShowDialog();
            }
            else
            {
                var form = new MainForm();
                var game = first;
                if (game != null) form.Shown += (_, _) => form.Open(game);
                Application.Run(form);
            }
            first = null;
        } while (Settings.Current.Modern != modern);
        Runner.Stop();
        Farm.StopAll();
        StandIn.StopAll();
        Tray.Dispose();
        Updates.Install();
        return 0;
    }
}
