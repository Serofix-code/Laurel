namespace Laurel;

static class Program
{
    [STAThread]
    static int Main(string[] args)
    {
        ApplicationConfiguration.Initialize();

        // read only checks, they write a text file and change nothing
        if (args.Length == 2 && args[0] == "--list")
        {
            File.WriteAllLines(args[1], Steam.Games()
                .Select(g => $"{g.AppId}\t{g.Total}\t{g.Protected}\t{g.Installed}\t{g.Name}\t{g.Done}"));
            return 0;
        }
        if (args.Length == 3 && args[0] == "--check" && uint.TryParse(args[1], out uint checkId))
        {
            try
            {
                var (_, list, stats) = Steam.Schema(checkId);
                using var session = new SteamSession(checkId, list[0].Id);
                var icons = new HashSet<string>();
                for (int i = 0; i < 50 && icons.Count < list.Count; i++)
                {
                    foreach (var a in list)
                        if (!icons.Contains(a.Id) && session.Icon(a.Id) != null) icons.Add(a.Id);
                    session.Pump();
                    Thread.Sleep(100);
                }
                File.WriteAllText(args[2],
                    $"{list.Count(a => session.IsUnlocked(a.Id) == true)} of {list.Count} unlocked, " +
                    $"{list.Count(a => session.UnlockTime(a.Id) > 0)} with dates, {icons.Count} icons, " +
                    $"{stats.Count(s => session.ReadStat(s) != null)} of {stats.Count} stats read");
                return 0;
            }
            catch (Exception e)
            {
                File.WriteAllText(args[2], e.Message);
                return 1;
            }
        }

        if (args.Length == 2 && args[0] == "--game" && uint.TryParse(args[1], out uint id))
            Application.Run(new GameForm(id));
        else
            Application.Run(new LibraryForm());
        return 0;
    }
}
