namespace Laurel;

// what both views do with the list of games
static class Library
{
    // games on Steam published by PlayStation
    static readonly HashSet<uint> PlayStation = new()
    {
        394510, 553850, 1151640, 1259420, 1593500, 1599660, 1649240, 1659420, 1817070, 1817190,
        1888930, 1895880, 2172010, 2215430, 2322010, 2420110, 2428810, 2531310, 2561580, 2651280
    };

    // only games this account owns, when Steam is there to ask
    public static (List<Game>, string) Find()
    {
        try
        {
            using var steam = new SteamClient();
            return (Steam.Games(steam.OwnsApp), "");
        }
        catch (Exception e)
        {
            return (Steam.Games(null), " " + e.Message + " Press Refresh to try again.");
        }
    }

    public static List<Game> ByName(IEnumerable<Game> games) =>
        games.OrderBy(g => g.Name == "App " + g.AppId).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();

    public static bool Finished(Game g) => g.Total > 0 && g.Done == g.Total;

    // filter and sort are the positions in the two drop down lists
    public static IEnumerable<Game> Pick(List<Game> games, string search, int filter, int sort)
    {
        var settings = Settings.Current;
        IEnumerable<Game> shown = games.Where(g => g.Name.Contains(search, StringComparison.CurrentCultureIgnoreCase)
                                                   || g.AppId.ToString() == search);
        shown = filter switch
        {
            1 => shown.Where(g => settings.Favorites.Contains(g.AppId)),
            2 => shown.Where(g => g.Installed),
            3 => shown.Where(g => !Finished(g)),
            4 => shown.Where(Finished),
            5 => shown.Where(g => g.Protected > 0),
            6 => shown.Where(g => PlayStation.Contains(g.AppId)),
            _ => shown
        };
        // games arrive sorted by name, and OrderBy keeps that order for ties
        return sort switch
        {
            1 => shown.OrderBy(Finished).ThenByDescending(g => g.Total > 0 ? (double)Math.Max(g.Done, 0) / g.Total : 0),
            2 => shown.OrderByDescending(g => g.Total),
            3 => shown.OrderBy(g => settings.Recent.IndexOf(g.AppId) is var i && i < 0 ? int.MaxValue : i),
            4 => shown.OrderBy(g => g.Effort < 0).ThenBy(g => g.Effort),
            _ => shown
        };
    }

    public static (string Progress, string Notes) Describe(Game g)
    {
        string progress = g.Total == 0 ? "open to load achievements"
            : g.Done < 0 || Program.Demo ? $"{g.Total} achievements"
            : $"{g.Done} of {g.Total} ({g.Done * 100 / g.Total}%)";
        var notes = new List<string>();
        if (Settings.Current.Favorites.Contains(g.AppId)) notes.Add("favorite");
        if (g.Installed) notes.Add("installed");
        if (g.Protected > 0) notes.Add($"{g.Protected} protected");
        return (progress, string.Join(", ", notes));
    }

    // The store limits how fast it can be asked, so this goes slowly.
    // A null name means it isn't a game and should leave the list.
    public static async Task<bool> FetchNames(List<Game> games, Func<bool> stop, Action<uint, string> found)
    {
        var missing = games.Where(g => g.NeedsName).Select(g => (g.AppId, g.Total)).ToList();
        int got = 0, refused = 0;
        for (int next = 0; next < missing.Count && !stop(); next++)
        {
            var (id, total) = missing[next];
            if (!await Names.Fetch(id))
            {
                // most likely the limit, so wait and ask for the same one again
                if (++refused > 5) break;
                Names.Save();
                await Task.Delay(TimeSpan.FromMinutes(2));
                next--;
                continue;
            }
            refused = 0;
            var entry = Names.Known(id);
            if (stop()) break;
            if (total == 0 && (entry?.Name == null || entry.Type != "game")) found(id, null);
            else if (entry?.Name != null) found(id, entry.Name);
            if (++got % 10 == 0) Names.Save();
            await Task.Delay(1500);
        }
        if (got > 0) Names.Save();
        return got > 0;
    }
}
