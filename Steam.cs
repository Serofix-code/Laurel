using Microsoft.Win32;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Laurel;

record Achievement(string Id, string Name, string Description, bool Hidden, bool Protected, string Block, int Bit);

record Stat(string Id, string Name, bool IsFloat, bool Protected, bool IncrementOnly);

// Total is 0 when Steam hasn't fetched the achievements yet, Done is -1 without saved progress
record Game(uint AppId, string Name, bool Installed, int Total, int Protected, int Done, bool NeedsName, double Effort = -1);

static class Steam
{
    public static string Root =>
        (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam")?.GetValue("SteamPath") as string)
            ?.Replace('/', '\\')
        ?? @"C:\Program Files (x86)\Steam";

    static IEnumerable<string> Libraries()
    {
        string file = Path.Combine(Root, "steamapps", "libraryfolders.vdf");
        return File.Exists(file) ? Vdf.Values(File.ReadAllText(file), "path") : new[] { Root };
    }

    static Dictionary<uint, (string Name, string Dir)> Installed()
    {
        var found = new Dictionary<uint, (string, string)>();
        foreach (var lib in Libraries())
        {
            string apps = Path.Combine(lib, "steamapps");
            if (!Directory.Exists(apps)) continue;
            foreach (var file in Directory.GetFiles(apps, "appmanifest_*.acf"))
            {
                string text = File.ReadAllText(file);
                if (uint.TryParse(Vdf.Values(text, "appid").FirstOrDefault(), out uint id))
                    found[id] = (Vdf.Values(text, "name").FirstOrDefault(),
                        Path.Combine(apps, "common", Vdf.Values(text, "installdir").FirstOrDefault() ?? ""));
            }
        }
        return found;
    }

    public static string Name(uint appId) =>
        Registry.CurrentUser.OpenSubKey($@"Software\Valve\Steam\Apps\{appId}")?.GetValue("Name") as string;

    static string SchemaPath(uint appId) =>
        Path.Combine(Root, "appcache", "stats", $"UserGameStatsSchema_{appId}.bin");

    public static (string GameName, List<Achievement> List, List<Stat> Stats) Schema(uint appId)
    {
        var list = new List<Achievement>();
        var stats = new List<Stat>();
        string name = null;
        try
        {
            if (Child(Vdf.ReadBinary(SchemaPath(appId)), appId.ToString()) is { } app)
            {
                name = app.GetValueOrDefault("gamename") as string;
                foreach (var (block, value) in Child(app, "stats") ?? new Dictionary<string, object>())
                {
                    if (value is not Dictionary<string, object> stat) continue;
                    if (Child(stat, "bits") is not { } bits)
                    {
                        if (ReadStat(stat) is { } s) stats.Add(s);
                        continue;
                    }
                    foreach (var (index, entry) in bits)
                    {
                        if (entry is not Dictionary<string, object> bit) continue;
                        string id = bit.GetValueOrDefault("name") as string;
                        if (id == null) continue;
                        var display = Child(bit, "display");
                        int permission = Convert.ToInt32(bit.GetValueOrDefault("permission") ?? 0);
                        list.Add(new Achievement(id,
                            Text(display, "name") ?? id,
                            Text(display, "desc") ?? "",
                            display?.GetValueOrDefault("hidden")?.ToString() == "1",
                            (permission & 3) != 0, block, int.TryParse(index, out int n) ? n : 0));
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException) { }
        return (name, list, stats);
    }

    static Stat ReadStat(Dictionary<string, object> stat)
    {
        string id = stat.GetValueOrDefault("name") as string;
        string type = (stat.GetValueOrDefault("type_int") ?? stat.GetValueOrDefault("type"))?.ToString();
        bool isFloat = type is "2" or "FLOAT";
        if (id == null || !(isFloat || type is "1" or "INT")) return null;
        return new Stat(id, Text(Child(stat, "display"), "name") ?? id, isFloat,
            (Convert.ToInt32(stat.GetValueOrDefault("permission") ?? 0) & 2) != 0,
            stat.GetValueOrDefault("incrementonly")?.ToString() == "1");
    }

    // the logged in account, or the one Steam wrote to last
    static uint AccountId()
    {
        if (Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\ActiveProcess")?.GetValue("ActiveUser") is int active && active != 0)
            return (uint)active;

        string users = Path.Combine(Root, "userdata");
        if (!Directory.Exists(users)) return 0;
        string newest = Directory.GetDirectories(users)
            .OrderByDescending(d => File.GetLastWriteTimeUtc(Path.Combine(d, "config", "localconfig.vdf")))
            .FirstOrDefault();
        return uint.TryParse(Path.GetFileName(newest), out uint id) ? id : 0;
    }

    // hours Steam has recorded for each game on this PC's account
    public static Dictionary<uint, double> Hours()
    {
        var hours = new Dictionary<uint, double>();
        try
        {
            string text = File.ReadAllText(Path.Combine(Root, "userdata", AccountId().ToString(), "config", "localconfig.vdf"));
            foreach (Match app in Regex.Matches(text, "^(\\t{5})\"(\\d+)\"\\r?\\n\\1\\{([\\s\\S]*?)\\r?\\n\\1\\}", RegexOptions.Multiline))
            {
                var minutes = Regex.Match(app.Groups[3].Value, "\"Playtime\"\\s+\"(\\d+)\"");
                if (minutes.Success && uint.TryParse(app.Groups[2].Value, out uint id))
                    hours[id] = double.Parse(minutes.Groups[1].Value) / 60;
            }
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
        return hours;
    }

    static int Done(uint account, uint appId, List<Achievement> list)
    {
        try
        {
            string file = Path.Combine(Root, "appcache", "stats", $"UserGameStats_{account}_{appId}.bin");
            if (!File.Exists(file)) return -1;
            var cache = Child(Vdf.ReadBinary(file), "cache");
            return list.Count(a => Child(cache, a.Block)?.GetValueOrDefault("data") is int data && (data & (1 << a.Bit)) != 0);
        }
        catch (Exception e) when (e is IOException or InvalidDataException) { return -1; }
    }

    static Dictionary<string, object> Child(Dictionary<string, object> map, string key) =>
        map?.GetValueOrDefault(key) as Dictionary<string, object>;

    static string Text(Dictionary<string, object> display, string key)
    {
        object value = display?.GetValueOrDefault(key);
        if (value is Dictionary<string, object> langs)
            value = langs.GetValueOrDefault("english") ?? langs.Values.FirstOrDefault();
        return value as string;
    }

    static HashSet<uint> Candidates(Dictionary<uint, (string Name, string Dir)> installed, uint account)
    {
        var ids = new HashSet<uint>(installed.Keys);

        string stats = Path.Combine(Root, "appcache", "stats");
        if (Directory.Exists(stats))
            foreach (var file in Directory.GetFiles(stats, "UserGameStatsSchema_*.bin"))
                if (uint.TryParse(Path.GetFileNameWithoutExtension(file).Split('_')[1], out uint id)) ids.Add(id);

        foreach (var name in Registry.CurrentUser.OpenSubKey(@"Software\Valve\Steam\Apps")?.GetSubKeyNames() ?? [])
            if (uint.TryParse(name, out uint id)) ids.Add(id);

        string art = Path.Combine(Root, "appcache", "librarycache");
        if (Directory.Exists(art))
            foreach (var dir in Directory.GetDirectories(art))
                if (uint.TryParse(Path.GetFileName(dir), out uint id)) ids.Add(id);

        return ids;
    }

    // achievements unlocked and in total, from the library's own cache
    static (int Done, int Total)? LibraryCache(uint account, uint appId)
    {
        try
        {
            string file = Path.Combine(Root, "userdata", account.ToString(), "config", "librarycache", appId + ".json");
            if (!File.Exists(file)) return null;
            using var doc = JsonDocument.Parse(File.ReadAllText(file));
            foreach (var pair in doc.RootElement.EnumerateArray())
                if (pair[0].GetString() == "achievements" && pair[1].GetProperty("data") is var data
                    && data.TryGetProperty("nTotal", out var total))
                    return (data.GetProperty("nAchieved").GetInt32(), total.GetInt32());
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException
                                    or KeyNotFoundException or IndexOutOfRangeException) { }
        return null;
    }

    // lower means quicker to finish: what is left, weighed by how many players got those
    static double Effort(uint account, uint appId, int total, int done)
    {
        if (done < 0 || done >= total) return -1;
        var percents = new List<double>();
        try
        {
            string file = Path.Combine(Root, "userdata", account.ToString(), "config", "librarycache", appId + ".json");
            if (File.Exists(file))
            {
                using var doc = JsonDocument.Parse(File.ReadAllText(file));
                foreach (var pair in doc.RootElement.EnumerateArray())
                    if (pair[0].GetString() == "achievements" && pair[1].GetProperty("data").TryGetProperty("vecUnachieved", out var left)
                        && left.ValueKind == JsonValueKind.Array)
                        foreach (var a in left.EnumerateArray())
                            if (a.TryGetProperty("flAchieved", out var p) && p.TryGetDouble(out double value)) percents.Add(value);
            }
        }
        catch (Exception e) when (e is IOException or JsonException or InvalidOperationException
                                    or KeyNotFoundException or IndexOutOfRangeException) { }
        double typical = percents.Count > 0 ? percents.Average() : 20;
        return (total - done) / Math.Max(typical, 1);
    }

    // owns is null when Steam isn't running, then everything found on disk is listed
    public static List<Game> Games(Func<uint, bool> owns, bool all = false)
    {
        var installed = Installed();
        uint account = AccountId();
        var games = new List<Game>();

        foreach (uint id in Candidates(installed, account))
        {
            if (id == 0 || (owns != null && !owns(id))) continue;
            var (schemaName, list, _) = Schema(id);
            var known = Names.Known(id);
            bool here = installed.TryGetValue(id, out var info);
            string local = Name(id) ?? (here ? info.Name : null);

            int total = list.Count, done = -1;
            if (total > 0) done = Done(account, id, list);
            else
            {
                if (!all && File.Exists(SchemaPath(id))) continue; // no achievements
                var cached = LibraryCache(account, id);
                if (!all && cached is { Total: 0 }) continue;
                if (cached is { } c) (done, total) = c;
                else if (!Art.HasCover(id) && !(all && here)) continue; // tools and add-ons have no cover
                // the store knows nothing about most servers, betas and tools
                if (known != null && (known.Name == null || known.Type != "game")) continue;
            }

            games.Add(new Game(id, local ?? known?.Name ?? schemaName ?? "App " + id, here, total,
                list.Count(a => a.Protected), done, local == null && known == null, Effort(account, id, total, done)));
        }
        // games still waiting for a name go last
        return games.OrderBy(g => g.Name == "App " + g.AppId).ThenBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }
}
