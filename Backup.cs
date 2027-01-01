using System.Text.Json;

namespace Laurel;

record Backup(uint AppId, List<string> Unlocked, Dictionary<string, string> Stats)
{
    public static string Folder(uint appId) => Path.Combine(Settings.Folder, "backups", appId.ToString());

    public void Write()
    {
        Directory.CreateDirectory(Folder(AppId));
        string file = Path.Combine(Folder(AppId), DateTime.Now.ToString("yyyy-MM-dd HH.mm.ss.fff") + ".json");
        File.WriteAllText(file, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public static Backup Load(string file) => JsonSerializer.Deserialize<Backup>(File.ReadAllText(file));
}
