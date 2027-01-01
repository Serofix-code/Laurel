using System.Diagnostics;
using System.Drawing.Imaging;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Laurel;

record AchievementState(string Id, string Name, string Description, bool Hidden, bool Protected, bool Unlocked, uint Time, float Percent);
record StatState(string Id, string Name, string Value, bool Protected, bool IncrementOnly);
record Request(string Command, List<string> Ids = null, Dictionary<string, bool> Achievements = null, Dictionary<string, string> Stats = null, bool NoBackup = false);
record Reply(string Error = null, string Message = null, List<AchievementState> Achievements = null,
    List<StatState> Stats = null, Dictionary<string, string> Icons = null);

// Steam treats a process as one game until it exits, so each open game gets a
// small helper process and the window talks to it over stdin and stdout
static class Worker
{
    const char Marker = '\u0001';

    public static void Run(uint appId)
    {
        var input = new StreamReader(Console.OpenStandardInput(), new UTF8Encoding(false));
        var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)) { AutoFlush = true };
        SteamClient steam = null;
        var achievements = new List<Achievement>();
        var stats = new List<Stat>();

        while (input.ReadLine() is { } line)
        {
            Reply reply;
            try
            {
                var request = JsonSerializer.Deserialize<Request>(line);
                // just being connected is what makes the game count as running
                if (request.Command == "play") steam ??= Open(appId);
                else if (stats.Count == 0 && achievements.Count == 0) (steam, achievements, stats) = Connect(appId);
                reply = request.Command switch
                {
                    "play" => new Reply(Message: "Running."),
                    "state" => State(steam, achievements, stats),
                    "icons" => Icons(steam, request.Ids),
                    "backup" => MakeBackup(steam, appId, achievements, stats),
                    "save" => Save(steam, appId, achievements, stats, request),
                    _ => new Reply(Error: "Unknown command.")
                };
            }
            catch (Exception e)
            {
                reply = new Reply(Error: e.Message);
            }
            output.WriteLine(Marker + JsonSerializer.Serialize(reply));
        }
        steam?.Dispose();
    }

    static SteamClient Open(uint appId)
    {
        Environment.SetEnvironmentVariable("SteamAppId", appId.ToString());
        var steam = new SteamClient();
        if (!steam.OwnsApp(appId))
        {
            steam.Dispose();
            throw new Exception("This account doesn't own this game.");
        }
        return steam;
    }

    static (SteamClient, List<Achievement>, List<Stat>) Connect(uint appId)
    {
        var steam = Open(appId);
        steam.RequestStats();

        // Steam writes the achievement list to disk if it didn't have it yet
        for (int i = 0; i < 100; i++)
        {
            var (_, list, stats) = Steam.Schema(appId);
            if (list.Count > 0 && steam.IsUnlocked(list[0].Id) != null)
            {
                for (int wait = 0; wait < 30 && steam.Percent(list[0].Id) < 0; wait++) Thread.Sleep(100);
                return (steam, list, stats);
            }
            Thread.Sleep(100);
        }
        steam.Dispose();
        throw new Exception("Steam sent no achievements for this game. It may not have any.");
    }

    static string Read(SteamClient steam, Stat s) => s.IsFloat
        ? steam.ReadFloat(s.Id)?.ToString(CultureInfo.InvariantCulture)
        : steam.ReadInt(s.Id)?.ToString(CultureInfo.InvariantCulture);

    static bool Write(SteamClient steam, Stat s, string value) => s.IsFloat
        ? float.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out float f) && steam.Write(s.Id, f)
        : int.TryParse(value, NumberStyles.Integer, CultureInfo.InvariantCulture, out int i) && steam.Write(s.Id, i);

    static Reply State(SteamClient steam, List<Achievement> achievements, List<Stat> stats) => new(
        Achievements: achievements.Select(a => new AchievementState(a.Id, a.Name, a.Description, a.Hidden, a.Protected,
            steam.IsUnlocked(a.Id) == true, steam.UnlockTime(a.Id), steam.Percent(a.Id))).ToList(),
        Stats: stats.Select(s => new StatState(s.Id, s.Name, Read(steam, s) ?? "", s.Protected, s.IncrementOnly)).ToList());

    static Reply Icons(SteamClient steam, List<string> ids)
    {
        var icons = new Dictionary<string, string>();
        foreach (var id in ids ?? new())
        {
            using var picture = steam.Icon(id);
            if (picture == null) continue;
            using var memory = new MemoryStream();
            picture.Save(memory, ImageFormat.Png);
            icons[id] = Convert.ToBase64String(memory.ToArray());
        }
        return new Reply(Icons: icons);
    }

    static Reply MakeBackup(SteamClient steam, uint appId, List<Achievement> achievements, List<Stat> stats)
    {
        var values = new Dictionary<string, string>();
        foreach (var s in stats)
            if (Read(steam, s) is { } value) values[s.Id] = value;
        new Backup(appId, achievements.Where(a => steam.IsUnlocked(a.Id) == true).Select(a => a.Id).ToList(), values).Write();
        return new Reply(Message: "Backup saved.");
    }

    static Reply Save(SteamClient steam, uint appId, List<Achievement> achievements, List<Stat> stats, Request request)
    {
        if (!request.NoBackup) MakeBackup(steam, appId, achievements, stats);
        int total = 0, failed = 0;
        var done = new List<Change>();
        string game = Steam.Name(appId) ?? "App " + appId;

        foreach (var s in stats.Where(s => !s.Protected))
            if (request.Stats?.GetValueOrDefault(s.Id) is { } value && value != Read(steam, s))
            {
                total++;
                string before = Read(steam, s);
                if (!Write(steam, s, value)) failed++;
                else done.Add(new Change(DateTime.Now, appId, game, s.Id, s.Name, false, true, before, value));
            }

        foreach (var a in achievements.Where(a => !a.Protected))
            if (request.Achievements != null && request.Achievements.TryGetValue(a.Id, out bool want)
                && steam.IsUnlocked(a.Id) != want)
            {
                total++;
                if (!(want ? steam.Unlock(a.Id) : steam.Lock(a.Id))) failed++;
                else done.Add(new Change(DateTime.Now, appId, game, a.Id, a.Name, want, false, null, null));
            }

        if (total == 0) return new Reply(Message: "Nothing to change.");
        if (!steam.Store()) return new Reply(Error: "Steam refused to save.");
        if (done.Count > 0) History.Add(done);
        Thread.Sleep(1000);
        return new Reply(Message: failed > 0 ? $"Saved, but Steam refused {failed} of {total}." : $"Saved {total} changes.");
    }

    // the window's side of the conversation
    public sealed class Link : IDisposable
    {
        readonly Process process;
        readonly SemaphoreSlim turn = new(1);

        public Link(uint appId) => process = Process.Start(new ProcessStartInfo(Environment.ProcessPath, $"--worker {appId}")
        {
            UseShellExecute = false,
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            StandardInputEncoding = new UTF8Encoding(false),
            StandardOutputEncoding = Encoding.UTF8
        });

        public async Task<Reply> Ask(Request request)
        {
            await turn.WaitAsync();
            try
            {
                await process.StandardInput.WriteLineAsync(JsonSerializer.Serialize(request));
                await process.StandardInput.FlushAsync();
                while (await process.StandardOutput.ReadLineAsync() is { } line)
                    if (line.Length > 0 && line[0] == Marker) return JsonSerializer.Deserialize<Reply>(line[1..]);
                return new Reply(Error: "Lost the connection to Steam.");
            }
            catch (Exception e) when (e is IOException or InvalidOperationException)
            {
                return new Reply(Error: "Lost the connection to Steam.");
            }
            finally { turn.Release(); }
        }

        public bool Alive => !process.HasExited;

        // closing the helper is what makes Steam stop showing the game as running
        public void Dispose()
        {
            try
            {
                process.StandardInput.Close();
                if (!process.WaitForExit(2000)) process.Kill();
            }
            catch (Exception e) when (e is IOException or InvalidOperationException) { }
            process.Dispose();
        }
    }
}
