namespace Laurel;

// keeps games showing as running in Steam so they gather hours, without starting them
static class Farm
{
    public sealed class Session
    {
        public uint AppId;
        public string Name;
        public DateTime Started;
        public double Hours; // 0 means until stopped
        public double? Before; // what Steam had when it started
        public Worker.Link Link;
    }

    // Steam won't show more games than this at once
    const int Most = 32;

    static readonly List<Session> sessions = new();
    static readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };

    static Farm()
    {
        timer.Tick += (_, _) => Tick();
        Changed += Discord.Update;
    }

    public static IReadOnlyList<Session> Sessions => sessions;
    public static bool Active => sessions.Count > 0;
    public static bool Running(uint appId) => sessions.Any(s => s.AppId == appId);
    public static event Action Changed;
    public static event Action<string> Finished;

    // returns what went wrong, or null
    public static async Task<string> Start(uint appId, string name, double hours)
    {
        if (Running(appId)) return name + " is already running.";
        if (sessions.Count >= Most) return $"Steam only allows {Most} games at once.";

        var session = new Session { AppId = appId, Name = name, Hours = hours, Started = DateTime.Now,
            Before = Steam.Hours().TryGetValue(appId, out double had) ? had : null, Link = new Worker.Link(appId) };
        sessions.Add(session);
        var reply = await session.Link.Ask(new Request("play"));
        if (reply.Error != null)
        {
            Stop(session);
            return reply.Error;
        }
        timer.Start();
        Changed?.Invoke();
        return null;
    }

    public static void Stop(Session session)
    {
        if (!sessions.Remove(session)) return;
        session.Link.Dispose();
        if (!Active) timer.Stop();
        Changed?.Invoke();
    }

    public static void StopAll()
    {
        foreach (var s in sessions.ToList()) Stop(s);
    }

    static void Tick()
    {
        bool steam = System.Diagnostics.Process.GetProcessesByName("steam").Length > 0;
        foreach (var s in sessions.ToList())
        {
            if (!steam || !s.Link.Alive)
            {
                Stop(s);
                Finished?.Invoke($"Stopped {s.Name}, Steam closed the connection.");
            }
            else if (s.Hours > 0 && (DateTime.Now - s.Started).TotalHours >= s.Hours)
            {
                Stop(s);
                Finished?.Invoke($"{s.Name} reached {s.Hours:0.#} hours.");
            }
        }
        Changed?.Invoke();
    }
}
