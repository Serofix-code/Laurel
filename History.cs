using System.Text.Json;

namespace Laurel;

record Change(DateTime Time, uint AppId, string Game, string Id, string Name, bool Unlocked, bool IsStat, string Before, string After);

// everything Laurel has changed, so it can be put back
static class History
{
    static string FilePath => Path.Combine(Settings.Folder, "history.json");

    public static List<Change> Read()
    {
        try { return JsonSerializer.Deserialize<List<Change>>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    // helpers for different games can write at the same time
    public static void Add(List<Change> changes)
    {
        using var gate = new Mutex(false, "LaurelHistory");
        try { gate.WaitOne(5000); }
        catch (AbandonedMutexException) { }
        try
        {
            var all = Read();
            all.AddRange(changes);
            if (all.Count > 5000) all.RemoveRange(0, all.Count - 5000);
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(all));
        }
        finally { gate.ReleaseMutex(); }
    }
}
