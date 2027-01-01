using System.IO.Pipes;
using System.Text;
using System.Text.Json;

namespace Laurel;

// shows what is being farmed on your Discord profile, through the Discord app on this PC
static class Discord
{
    // the Application ID from discord.com/developers/applications, it isn't a secret
    const string AppId = "1588431995397218447";

    public static bool Available => AppId.Length > 0;

    static readonly object gate = new();
    static NamedPipeClientStream pipe;
    static string shown;
    static DateTime retry;
    static string connectedAs;
    static bool busy;

    static readonly System.Windows.Forms.Timer timer = new() { Interval = 1000 };
    static DateTime sent, fakeSince;

    static Discord() => timer.Tick += (_, _) => Update();

    // a game you say you're playing, shown instead of anything farmed
    public static string Fake { get; private set; }
    public static bool Faking => Fake != null;
    public static event Action Changed;

    // null or empty stops it
    public static void SetFake(string name)
    {
        name = name?.Trim();
        if (!Available || string.IsNullOrEmpty(name)) name = null;
        if (name != null && name.Length > 100) name = name[..100];
        (Fake, fakeSince) = (name, DateTime.Now);
        Update();
        Changed?.Invoke();
    }

    // cheap to call often, it only talks to Discord when something changed
    public static void Update()
    {
        timer.Start();
        StandIn.Update();
        var first = Settings.Current.Discord ? Farm.Sessions.FirstOrDefault() : null;
        string fake = Fake;
        uint game = first?.AppId ?? 0;
        string activity = !Available ? null
            : fake != null ? Pretend(fake, fakeSince)
            : first != null ? Activity(first, Farm.Sessions.Count - 1) : null;

        if (busy || (activity == null && pipe == null)) return;
        // sent again now and then, in case Discord was restarted
        if (activity != null && activity == shown && (DateTime.Now - sent).TotalSeconds < 30) return;
        if (activity != null && pipe == null && DateTime.Now < retry) return;
        busy = true;
        Task.Run(() =>
        {
            lock (gate)
            {
                string own = activity == null ? null : fake != null ? DiscordGames.Find(fake) : DiscordGames.Find(game);
                if (activity == null) Close();
                // as the game itself when Discord knows it, otherwise as Laurel with the game's name
                else if (own != null && Send(own, Official(activity)) || Send(AppId, activity)) (shown, sent) = (activity, DateTime.Now);
                else
                {
                    Close(); // Discord is closed or restarting, try again later
                    retry = DateTime.Now.AddSeconds(15);
                }
            }
            busy = false;
        });
    }

    static string Pretend(string name, DateTime since) => JsonSerializer.Serialize(new
    {
        name,
        details = name,
        status_display_type = 2,
        timestamps = new { start = new DateTimeOffset(since).ToUnixTimeMilliseconds() }
    });

    static string Activity(Farm.Session s, int others) => JsonSerializer.Serialize(new
    {
        name = s.Name,
        details = s.Name,
        state = others > 0 ? $"and {others} more" : null,
        status_display_type = 2, // the member list shows the game, not "Laurel"
        timestamps = new { start = new DateTimeOffset(s.Started).ToUnixTimeMilliseconds() },
        assets = new { large_image = $"https://cdn.cloudflare.steamstatic.com/steam/apps/{s.AppId}/header.jpg", large_text = s.Name }
    }, new JsonSerializerOptions { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull });

    // Discord has its own name and picture for the game, so only the time and count are sent
    static string Official(string activity)
    {
        var node = System.Text.Json.Nodes.JsonNode.Parse(activity).AsObject();
        foreach (var key in new[] { "name", "details", "status_display_type", "assets" }) node.Remove(key);
        return node.ToJsonString();
    }

    static bool Send(string id, string activity)
    {
        if (id != connectedAs) Close();
        if (pipe == null && !Connect(id)) { Close(); return false; }
        string message = $"{{\"cmd\":\"SET_ACTIVITY\",\"nonce\":\"{Guid.NewGuid()}\",\"args\":{{\"pid\":{Environment.ProcessId},\"activity\":{activity}}}}}";
        return Exchange(1, message) is { } reply && !reply.Contains("\"evt\":\"ERROR\"");
    }

    static bool Connect(string id)
    {
        for (int i = 0; i < 10; i++)
        {
            var next = new NamedPipeClientStream(".", "discord-ipc-" + i, PipeDirection.InOut, PipeOptions.Asynchronous);
            try { next.Connect(100); }
            catch (Exception e) when (e is TimeoutException or IOException or UnauthorizedAccessException)
            {
                next.Dispose();
                continue;
            }
            pipe = next;
            connectedAs = id;
            return Exchange(0, $"{{\"v\":1,\"client_id\":\"{id}\"}}")?.Contains("READY") == true;
        }
        return false;
    }

    // each message is an opcode, a length and that much JSON
    static string Exchange(int opcode, string json)
    {
        try
        {
            using var timeout = new CancellationTokenSource(3000);
            byte[] body = Encoding.UTF8.GetBytes(json);
            byte[] frame = new byte[8 + body.Length];
            BitConverter.GetBytes(opcode).CopyTo(frame, 0);
            BitConverter.GetBytes(body.Length).CopyTo(frame, 4);
            body.CopyTo(frame, 8);
            pipe.WriteAsync(frame, timeout.Token).AsTask().Wait();

            byte[] header = new byte[8];
            pipe.ReadExactlyAsync(header, timeout.Token).AsTask().Wait();
            byte[] answer = new byte[Math.Clamp(BitConverter.ToInt32(header, 4), 0, 65536)];
            pipe.ReadExactlyAsync(answer, timeout.Token).AsTask().Wait();
            return Encoding.UTF8.GetString(answer);
        }
        catch (Exception e) when (e is AggregateException or IOException or InvalidOperationException) { return null; }
    }

    // Discord clears the activity by itself when the connection closes
    static void Close()
    {
        pipe?.Dispose();
        pipe = null;
        shown = null;
        connectedAs = null;
    }
}
