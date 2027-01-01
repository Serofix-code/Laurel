using System.Text.Json;

namespace Laurel;

// for games Steam has no name for on this PC, asks the Steam store and remembers the answer
static class Names
{
    public record Entry(string Name, string Type);

    static string FilePath => Path.Combine(Settings.Folder, "names.json");
    static readonly Dictionary<uint, Entry> cache = Load();
    static readonly HttpClient http = new() { Timeout = TimeSpan.FromSeconds(10) };

    static Dictionary<uint, Entry> Load()
    {
        try { return JsonSerializer.Deserialize<Dictionary<uint, Entry>>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public static Entry Known(uint appId) => cache.GetValueOrDefault(appId);

    public static void Save()
    {
        Directory.CreateDirectory(Settings.Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(cache));
    }

    // false means the store is not answering, so stop asking for now
    public static async Task<bool> Fetch(uint appId)
    {
        try
        {
            string url = $"https://store.steampowered.com/api/appdetails?appids={appId}&filters=basic&l=english";
            using var doc = JsonDocument.Parse(await http.GetStringAsync(url));
            var app = doc.RootElement.GetProperty(appId.ToString());
            cache[appId] = app.GetProperty("success").GetBoolean()
                ? new Entry(app.GetProperty("data").GetProperty("name").GetString(),
                    app.GetProperty("data").GetProperty("type").GetString())
                : new Entry(null, null); // removed from the store
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException
                                    or KeyNotFoundException or InvalidOperationException)
        {
            return false;
        }
    }
}
