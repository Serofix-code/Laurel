using System.Text.Json;

namespace Laurel;

record TimedItem(string Id, string Name, double Wait);

class TimedJob
{
    public uint AppId { get; set; }
    public string Game { get; set; }
    public int Total { get; set; }
    public int Refused { get; set; }
    public List<TimedItem> Left { get; set; } = new();
}

// the timed unlock queue, which keeps going whatever screen is open
static class Runner
{
    class Saved
    {
        public List<TimedJob> Jobs { get; set; } = new();
        public double Remaining { get; set; }
    }

    static string FilePath => Path.Combine(Settings.Folder, "timed.json");
    static Saved state = new();
    static readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    static Worker.Link link;
    static uint linkApp;
    static uint backedUp;
    static DateTime last;
    static bool working;
    static int sinceSave;

    public static List<TimedJob> Jobs => state.Jobs;
    public static bool Paused { get; private set; }
    public static bool Active => Jobs.Count > 0;
    public static string Problem { get; private set; }
    public static event Action Changed;
    public static event Action<string> Finished;

    // whatever was left last time comes back paused
    public static void Load()
    {
        try { state = JsonSerializer.Deserialize<Saved>(File.ReadAllText(FilePath)) ?? new(); }
        catch (Exception e) when (e is IOException or JsonException or UnauthorizedAccessException) { state = new(); }
        state.Jobs.RemoveAll(j => j.Left.Count == 0);
        Paused = Active;
        timer.Tick += async (_, _) => await Tick();
        last = DateTime.Now;
        timer.Start();
    }

    public static void Save()
    {
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(state));
        }
        catch (IOException) { }
    }

    public static bool Queued(uint appId, string id) => Jobs.Any(j => j.AppId == appId && j.Left.Any(i => i.Id == id));

    public static void Add(TimedJob job)
    {
        if (!Active) state.Remaining = job.Left[0].Wait;
        Jobs.Add(job);
        SetPaused(false);
    }

    public static void Remove(TimedJob job)
    {
        bool first = Jobs.Count > 0 && Jobs[0] == job;
        Jobs.Remove(job);
        if (first)
        {
            CloseLink();
            state.Remaining = Active ? Jobs[0].Left[0].Wait : 0;
        }
        Save();
        Changed?.Invoke();
    }

    public static void SetPaused(bool paused)
    {
        Paused = paused;
        Problem = null;
        if (paused) CloseLink(); // so Steam stops showing the game as running
        last = DateTime.Now;
        Save();
        Changed?.Invoke();
    }

    public static string Status()
    {
        if (!Active) return "Nothing queued.";
        if (Problem != null) return "Paused. " + Problem;
        if (Paused) return "Paused.";
        var left = TimeSpan.FromSeconds(Math.Max(0, state.Remaining));
        return $"Next is \"{Jobs[0].Left[0].Name}\" in {(int)left.TotalHours:00}:{left:mm\\:ss}.";
    }

    static void CloseLink()
    {
        link?.Dispose();
        link = null;
    }

    public static void Stop()
    {
        timer.Stop();
        CloseLink();
        Save();
    }

    static async Task Tick()
    {
        // counting real time, but a sleeping PC must not release everything at once
        double passed = Math.Min(5, (DateTime.Now - last).TotalSeconds);
        last = DateTime.Now;
        if (Paused || !Active || working) return;

        state.Remaining -= passed;
        if (++sinceSave >= 30) { sinceSave = 0; Save(); }
        if (state.Remaining > 0) { Changed?.Invoke(); return; }

        working = true;
        try { await Step(); }
        finally { working = false; last = DateTime.Now; }
        Changed?.Invoke();
    }

    static async Task Step()
    {
        var job = Jobs[0];
        if (link == null || linkApp != job.AppId)
        {
            CloseLink();
            link = new Worker.Link(job.AppId);
            linkApp = job.AppId;
        }
        var current = link;

        if (backedUp != job.AppId)
        {
            var backup = await current.Ask(new Request("backup"));
            if (current != link) return;
            if (backup.Error != null) { Fail(backup.Error); return; }
            backedUp = job.AppId;
        }

        var item = job.Left[0];
        var reply = await current.Ask(new Request("save", Achievements: new() { [item.Id] = true }, NoBackup: true));
        if (current != link || !Jobs.Contains(job)) return;
        if (reply.Error != null) { Fail(reply.Error); return; }
        if (reply.Message.Contains("refused")) job.Refused++;

        job.Left.RemoveAt(0);
        if (job.Left.Count == 0)
        {
            Jobs.Remove(job);
            CloseLink();
            Finished?.Invoke(job.Refused > 0 ? $"{job.Game} is done. Steam refused {job.Refused}." : $"{job.Game} is done.");
        }
        if (Active) state.Remaining = Jobs[0].Left[0].Wait;
        Save();
    }

    static void Fail(string problem)
    {
        SetPaused(true);
        Problem = problem;
    }
}
