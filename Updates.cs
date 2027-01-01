using System.Text.Json;

namespace Laurel;

static class Updates
{
    public const string Page = "https://github.com/Serofix-code/Laurel/releases/latest";
    static Task<string> check;

    // the newer version number, or null. Asked once per start.
    public static Task<string> Check() => check ??= Ask();

    static async Task<string> Ask()
    {
        try
        {
            using var http = new HttpClient { Timeout = TimeSpan.FromSeconds(10) };
            http.DefaultRequestHeaders.UserAgent.ParseAdd("Laurel");
            using var doc = JsonDocument.Parse(
                await http.GetStringAsync("https://api.github.com/repos/Serofix-code/Laurel/releases/latest"));
            string tag = doc.RootElement.GetProperty("tag_name").GetString().TrimStart('v');
            var mine = typeof(Updates).Assembly.GetName().Version;
            return Version.TryParse(tag, out var latest) && latest > new Version(mine.Major, mine.Minor, mine.Build) ? tag : null;
        }
        catch (Exception e) when (e is HttpRequestException or TaskCanceledException or JsonException
                                    or KeyNotFoundException or InvalidOperationException)
        {
            return null;
        }
    }

    public static void Show() =>
        System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Page) { UseShellExecute = true });
}
