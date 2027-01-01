using System.Text.Json;

namespace Laurel;

class Settings
{
    public bool Dark { get; set; } = true;
    public bool Modern { get; set; }
    public int Width { get; set; } = 1200;
    public int Height { get; set; } = 760;
    public bool Maximized { get; set; }
    public bool Discord { get; set; }
    public bool StandIn { get; set; }
    public int Filter { get; set; }
    public int Sort { get; set; }
    public List<uint> Favorites { get; set; } = new();
    public List<uint> Recent { get; set; } = new();

    // LAUREL_DATA moves it, which keeps test runs away from the real settings
    public static readonly string Folder = Environment.GetEnvironmentVariable("LAUREL_DATA") ??
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Laurel");

    static string FilePath => Path.Combine(Folder, "settings.json");

    public static readonly Settings Current = Load();

    static Settings Load()
    {
        try { return JsonSerializer.Deserialize<Settings>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { return new(); }
    }

    public void Save()
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
    }

    public void ToggleFavorite(uint appId)
    {
        if (!Favorites.Remove(appId)) Favorites.Add(appId);
        Save();
    }

    public void Opened(uint appId)
    {
        Recent.Remove(appId);
        Recent.Insert(0, appId);
        if (Recent.Count > 30) Recent.RemoveRange(30, Recent.Count - 30);
        Save();
    }
}
