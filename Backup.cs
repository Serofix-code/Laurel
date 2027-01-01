using System.Text.Json;

namespace Laurel;

record Backup(uint AppId, List<string> Unlocked, Dictionary<string, string> Stats)
{
    public static string Folder(uint appId) => Path.Combine(Theme.Folder, "backups", appId.ToString());

    // what Steam has right now, not what is ticked in the window
    public static string Save(SteamSession session, uint appId, List<Achievement> achievements, List<Stat> stats)
    {
        var values = new Dictionary<string, string>();
        foreach (var s in stats)
            if (session.ReadStat(s) is { } value) values[s.Id] = value;

        var backup = new Backup(appId,
            achievements.Where(a => session.IsUnlocked(a.Id) == true).Select(a => a.Id).ToList(), values);

        Directory.CreateDirectory(Folder(appId));
        string file = Path.Combine(Folder(appId), DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff") + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(backup, new JsonSerializerOptions { WriteIndented = true }));
        return file;
    }

    public static Backup Load(string file) => JsonSerializer.Deserialize<Backup>(File.ReadAllText(file));
}
