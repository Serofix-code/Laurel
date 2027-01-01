using System.Text.Json;

namespace Laurel;

// Discord's public list of the games it knows, cut down to the IDs and names
static class DiscordGames
{
    class Saved
    {
        public Dictionary<uint, string> Steam { get; set; } = new();
        public Dictionary<string, string> Names { get; set; } = new();
    }

    static string FilePath => Path.Combine(Settings.Folder, "discord-games.json");
    static readonly object gate = new();
    static Saved known;

    // null when Discord doesn't know the game, or the list can't be fetched
    public static string Find(uint appId) => Known().Steam.GetValueOrDefault(appId);
    public static string Find(string name) => Known().Names.GetValueOrDefault(name);
    public static string[] Names() => Known().Names.Keys.ToArray();

    static Saved Known()
    {
        lock (gate)
        {
            if (known != null) return known;
            known = Load();
            known.Names = new(known.Names, StringComparer.OrdinalIgnoreCase);
            if (known.Names.TryGetValue("Grand Theft Auto VI", out var six)) known.Names.TryAdd("GTA 6", six);
            return known;
        }
    }

    static Saved Load()
    {
        var saved = Read();
        if (saved.Names.Count > 0 && File.GetLastWriteTimeUtc(FilePath) > DateTime.UtcNow.AddDays(-7)) return saved;
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Laurel");
            using var doc = JsonDocument.Parse(http.GetByteArrayAsync("https://discord.com/api/v10/applications/detectable").Result);
            var found = new Saved { Names = new(StringComparer.OrdinalIgnoreCase) };
            foreach (var app in doc.RootElement.EnumerateArray())
            {
                string discord = app.GetProperty("id").GetString();
                found.Names.TryAdd(app.GetProperty("name").GetString(), discord);
                if (app.TryGetProperty("aliases", out var aliases) && aliases.ValueKind == JsonValueKind.Array)
                    foreach (var alias in aliases.EnumerateArray()) found.Names.TryAdd(alias.GetString(), discord);
                if (!app.TryGetProperty("third_party_skus", out var skus) || skus.ValueKind != JsonValueKind.Array) continue;
                foreach (var sku in skus.EnumerateArray())
                    if (sku.TryGetProperty("distributor", out var shop) && shop.GetString() == "steam"
                        && sku.TryGetProperty("id", out var id) && uint.TryParse(id.GetString(), out uint steam))
                        found.Steam.TryAdd(steam, discord);
            }
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(found));
            return found;
        }
        catch (Exception e) when (e is AggregateException or IOException or JsonException
                                    or InvalidOperationException or KeyNotFoundException or UnauthorizedAccessException)
        {
            return saved; // an old list is better than none
        }
    }

    static Saved Read()
    {
        try { return JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }
}
