using Microsoft.Win32;

namespace Laurel;

record Achievement(string Id, string Name, string Description, bool Protected, string Block, int Bit);

record Stat(string Id, string Name, bool IsFloat, bool Protected, bool IncrementOnly);

// Done is -1 when Steam has no saved progress for the game
record Game(uint AppId, string Name, bool Installed, int Total, int Protected, int Done);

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

    // installed games plus everything Steam has cached achievement data for
    public static List<Game> Games()
    {
        var installed = Installed();
        var ids = new HashSet<uint>(installed.Keys);
        string stats = Path.Combine(Root, "appcache", "stats");
        if (Directory.Exists(stats))
            foreach (var file in Directory.GetFiles(stats, "UserGameStatsSchema_*.bin"))
                if (uint.TryParse(Path.GetFileNameWithoutExtension(file).Split('_')[1], out uint id))
                    ids.Add(id);

        var games = new List<Game>();
        uint account = AccountId();
        foreach (uint id in ids)
        {
            var (schemaName, list, _) = Schema(id);
            if (list.Count == 0) continue;
            bool here = installed.TryGetValue(id, out var info);
            games.Add(new Game(id, Name(id) ?? (here ? info.Name : schemaName) ?? "App " + id,
                here, list.Count, list.Count(a => a.Protected), Done(account, id, list)));
        }
        return games.OrderBy(g => g.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    // Valve's steam_api64.dll isn't shipped with this app, so borrow the newest one
    // from next to the exe or from an installed game
    public static string FindApiDll()
    {
        string local = Path.Combine(AppContext.BaseDirectory, "steam_api64.dll");
        if (File.Exists(local)) return local;

        var options = new EnumerationOptions { RecurseSubdirectories = true, IgnoreInaccessible = true, MaxRecursionDepth = 5 };
        return Installed().Values
            .Where(g => Directory.Exists(g.Dir))
            .SelectMany(g => Directory.EnumerateFiles(g.Dir, "steam_api64.dll", options))
            .OrderByDescending(f => new Version(System.Diagnostics.FileVersionInfo.GetVersionInfo(f) is var v
                ? $"{v.FileMajorPart}.{v.FileMinorPart}.{v.FileBuildPart}.{v.FilePrivatePart}" : "0.0"))
            .FirstOrDefault();
    }
}
