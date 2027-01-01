using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;

namespace Laurel;

// Discord only keeps a game under Recent Activity when it sees the game's program
// running, so this starts a small window under that program's name
static class StandIn
{
    // Discord and the taskbar get crowded past this
    const int Most = 5;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool CreateHardLink(string link, string existing, IntPtr security);

    static readonly Dictionary<string, (Process Process, string File)> running = new();
    static bool busy, stopped;

    static string Folder => Path.Combine(Settings.Folder, "standin");

    // follows what Discord is meant to show: the faked game, or else the farmed ones
    public static void Update()
    {
        if (busy || stopped) return;
        var wanted = new List<(uint AppId, string Name)>();
        if (Settings.Current.StandIn)
        {
            if (Discord.Fake is { } fake) wanted.Add((0, fake));
            else if (Settings.Current.Discord)
                wanted.AddRange(Farm.Sessions.Take(Most).Select(s => (s.AppId, s.Name)));
        }
        if (wanted.Count == 0 && running.Count == 0) return;

        busy = true;
        Task.Run(() =>
        {
            lock (running)
            {
                if (!stopped) Match(wanted);
            }
            busy = false;
        });
    }

    static void Match(List<(uint AppId, string Name)> wanted)
    {
        var keys = wanted.Select(w => $"{w.AppId}:{w.Name}").ToList();
        foreach (var key in running.Keys.Except(keys).ToList()) Stop(key);

        for (int i = 0; i < wanted.Count; i++)
        {
            // a window you closed yourself stays closed
            if (running.ContainsKey(keys[i])) continue;
            string id = wanted[i].AppId != 0 ? DiscordGames.Find(wanted[i].AppId) : DiscordGames.Find(wanted[i].Name);
            if (id != null && DiscordGames.Program(id) is { } program) Start(keys[i], id, program, wanted[i].Name);
        }
    }

    static void Start(string key, string id, string program, string title)
    {
        // the list comes from outside, so only plain names below our own folder
        var parts = program.Split('/', '\\');
        string name = parts[^1].ToLowerInvariant();
        if (parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            || !name.EndsWith(".exe") || name is "steam.exe" or "discord.exe" or "laurel.exe" or "explorer.exe") return;

        string file = Path.Combine(parts.Prepend(id).Prepend(Folder).ToArray());
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            if (!File.Exists(file) && !CreateHardLink(file, Environment.ProcessPath, IntPtr.Zero))
                File.Copy(Environment.ProcessPath, file);
            var start = new ProcessStartInfo(file) { UseShellExecute = false, RedirectStandardInput = true };
            start.ArgumentList.Add("--standin");
            start.ArgumentList.Add(title);
            running[key] = (Process.Start(start), file);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception) { }
    }

    static void Stop(string key)
    {
        var (process, file) = running[key];
        running.Remove(key);
        try
        {
            process.StandardInput.Close();
            if (!process.WaitForExit(3000)) process.Kill();
            File.Delete(file);
        }
        catch (Exception e) when (e is IOException or InvalidOperationException or UnauthorizedAccessException) { }
        process.Dispose();
    }

    public static void StopAll()
    {
        stopped = true;
        lock (running)
            foreach (var key in running.Keys.ToList()) Stop(key);
    }

    // anything a crash left behind
    public static void Tidy()
    {
        try { if (Directory.Exists(Folder)) Directory.Delete(Folder, true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { }
    }

    // the stand-in's own side: a window that closes when Laurel lets go of it
    public static void Show(string title)
    {
        var form = new Window { Text = title };
        form.Controls.Add(new Label
        {
            Dock = DockStyle.Fill, TextAlign = ContentAlignment.MiddleCenter,
            Text = "Not the real game. Laurel opened this so Discord lists it\nunder Recent Activity. It closes by itself."
        });
        form.Load += (_, _) =>
        {
            var area = Screen.PrimaryScreen.WorkingArea;
            form.Location = new Point(area.Right - form.Width - 12, area.Bottom - form.Height - 12);
            Task.Run(() =>
            {
                using var input = Console.OpenStandardInput();
                while (input.ReadByte() >= 0) { }
                form.BeginInvoke(form.Close);
            });
        };
        Application.Run(form);
    }

    sealed class Window : Form
    {
        public Window()
        {
            ClientSize = new Size(380, 80);
            MaximizeBox = false;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            StartPosition = FormStartPosition.Manual;
        }

        // it mustn't take the keyboard from whatever you're playing
        protected override bool ShowWithoutActivation => true;
    }
}
