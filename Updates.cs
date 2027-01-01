using System.Diagnostics;
using System.Security.Cryptography;
using System.Text.Json;

namespace Laurel;

record Release(string Version, string Url, long Size, string Sha256);

static class Updates
{
    const string Page = "https://github.com/Serofix-code/Laurel/releases/latest";
    static Task<Release> check;
    static bool working;

    // a downloaded exe, put in place once Laurel has closed
    public static string Pending { get; set; }

    public static string Mine
    {
        get
        {
            var v = typeof(Updates).Assembly.GetName().Version;
            return $"{v.Major}.{v.Minor}.{v.Build}";
        }
    }

    // null when this is the newest. Throws when GitHub can't be asked.
    static async Task<Release> Ask()
    {
        using var http = Client(TimeSpan.FromSeconds(10));
        using var doc = JsonDocument.Parse(
            await http.GetStringAsync("https://api.github.com/repos/Serofix-code/Laurel/releases/latest"));
        string tag = doc.RootElement.GetProperty("tag_name").GetString().TrimStart('v');
        if (!Version.TryParse(tag, out var latest) || latest <= Version.Parse(Mine)) return null;

        foreach (var file in doc.RootElement.GetProperty("assets").EnumerateArray())
            if (file.GetProperty("name").GetString() == "Laurel.exe")
                return new Release(tag, file.GetProperty("browser_download_url").GetString(), file.GetProperty("size").GetInt64(),
                    file.TryGetProperty("digest", out var d) ? d.GetString()?.Replace("sha256:", "") : null);
        return new Release(tag, null, 0, null);
    }

    static HttpClient Client(TimeSpan timeout)
    {
        var http = new HttpClient { Timeout = timeout };
        http.DefaultRequestHeaders.UserAgent.ParseAdd("Laurel");
        return http;
    }

    static bool Failed(Exception e) => e is HttpRequestException or TaskCanceledException or JsonException
        or KeyNotFoundException or InvalidOperationException or IOException or UnauthorizedAccessException;

    // the quiet check at start: the newer version number, or null
    public static async Task<string> Check()
    {
        try { return (await (check ??= Ask()))?.Version; }
        catch (Exception e) when (Failed(e)) { return null; }
    }

    // what the button does, label shows how far the download is
    public static async Task Run(Action<string> label)
    {
        if (working) return;
        working = true;
        string found = null;
        try
        {
            label("Checking...");
            var release = await (check = Ask());
            if (release == null)
            {
                Tell($"You have the newest version, {Mine}.");
                return;
            }
            found = release.Version;

            // only the released single file can replace itself
            bool single = !File.Exists(Path.ChangeExtension(Environment.ProcessPath, ".dll"));
            if (release.Url == null || release.Sha256 == null || !single)
            {
                if (Yes($"Laurel {release.Version} is out, you have {Mine}. Open the download page?")) Open();
                return;
            }
            if (!Yes($"Laurel {release.Version} is out, you have {Mine}.\n\nDownload it ({release.Size / 1048576} MB) and restart? " +
                     "Hour farming stops, a timed unlock can be resumed after.")) return;

            await Download(release, label);
            Farm.StopAll();
            Discord.SetFake(null);
            Runner.SetPaused(true);
            Tray.Quit?.Invoke();
        }
        catch (Exception e) when (Failed(e))
        {
            if (Yes($"That didn't work. {e.Message}\n\nOpen the download page instead?")) Open();
        }
        finally
        {
            working = false;
            label(found != null ? $"Get {found}" : "Check for updates");
        }
    }

    static async Task Download(Release release, Action<string> label)
    {
        string file = Environment.ProcessPath + ".new";
        using (var http = Client(TimeSpan.FromMinutes(15)))
        using (var response = await http.GetAsync(release.Url, HttpCompletionOption.ResponseHeadersRead))
        {
            response.EnsureSuccessStatusCode();
            using var from = await response.Content.ReadAsStreamAsync();
            using var to = File.Create(file);
            byte[] buffer = new byte[1 << 17];
            long done = 0;
            int shown = -1;
            for (int read; (read = await from.ReadAsync(buffer)) > 0;)
            {
                await to.WriteAsync(buffer.AsMemory(0, read));
                done += read;
                int percent = (int)(done * 100 / Math.Max(release.Size, 1));
                if (percent != shown) label($"Downloading {shown = percent}%");
            }
        }

        // it has to be the exact file GitHub lists
        string hash;
        using (var check = File.OpenRead(file)) hash = Convert.ToHexString(await SHA256.HashDataAsync(check));
        if (!hash.Equals(release.Sha256, StringComparison.OrdinalIgnoreCase))
        {
            File.Delete(file);
            throw new IOException("The download was damaged.");
        }
        Pending = file;
    }

    // called last, Windows lets a running exe be renamed but not overwritten
    public static void Install()
    {
        if (Pending == null) return;
        string exe = Environment.ProcessPath;
        var start = new ProcessStartInfo(exe, $"--updated {Environment.ProcessId}") { UseShellExecute = false };
        try
        {
            File.Move(exe, exe + ".old", true);
            try { File.Move(Pending, exe); }
            catch { File.Move(exe + ".old", exe); throw; }
            Process.Start(start);
        }
        catch (Exception e) when (Failed(e) || e is System.ComponentModel.Win32Exception)
        {
            Tell("The update couldn't be installed. " + e.Message);
        }
    }

    // the new copy waits for the old one to be gone and tidies up
    public static void AfterUpdate(int oldProcess)
    {
        try { Process.GetProcessById(oldProcess).WaitForExit(15000); }
        catch (Exception e) when (e is ArgumentException or InvalidOperationException) { }
    }

    public static void Tidy()
    {
        try { File.Delete(Environment.ProcessPath + ".old"); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    static void Tell(string text) => MessageBox.Show(text, "Laurel");
    static bool Yes(string text) => MessageBox.Show(text, "Laurel", MessageBoxButtons.YesNo) == DialogResult.Yes;
    static void Open() => Process.Start(new ProcessStartInfo(Page) { UseShellExecute = true });
}
