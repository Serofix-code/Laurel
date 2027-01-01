using Microsoft.Win32;

namespace Laurel;

record Achievement(string Id, string Name, string Description, bool Protected);

record Game(uint AppId, string Name, bool Installed, int Total, int Protected);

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

    public static (string GameName, List<Achievement> List) Schema(uint appId)
    {
        var list = new List<Achievement>();
        string name = null;
        try
        {
            if (Child(Vdf.ReadBinary(SchemaPath(appId)), appId.ToString()) is { } app)
            {
                name = app.GetValueOrDefault("gamename") as string;
                foreach (var stat in Child(app, "stats")?.Values.OfType<Dictionary<string, object>>() ?? [])
                {
                    if (Child(stat, "bits") is not { } bits) continue;
                    foreach (var bit in bits.Values.OfType<Dictionary<string, object>>())
                    {
                        string id = bit.GetValueOrDefault("name") as string;
                        if (id == null) continue;
                        var display = Child(bit, "display");
                        int permission = Convert.ToInt32(bit.GetValueOrDefault("permission") ?? 0);
                        list.Add(new Achievement(id,
                            Text(display, "name") ?? id,
                            Text(display, "desc") ?? "",
                            (permission & 3) != 0));
                    }
                }
            }
        }
        catch (Exception e) when (e is IOException or InvalidDataException or FormatException) { }
        return (name, list);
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
        foreach (uint id in ids)
        {
            var (schemaName, list) = Schema(id);
            if (list.Count == 0) continue;
            bool here = installed.TryGetValue(id, out var info);
            games.Add(new Game(id, Name(id) ?? (here ? info.Name : schemaName) ?? "App " + id,
                here, list.Count, list.Count(a => a.Protected)));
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
