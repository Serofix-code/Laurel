namespace Laurel;

// the icon by the clock, there while something is queued
static class Tray
{
    static NotifyIcon icon;

    // set by whichever window is open
    public static Action Restore;
    public static Action Quit;

    public static void Start()
    {
        icon = new NotifyIcon { Icon = Icon.ExtractAssociatedIcon(Environment.ProcessPath), Text = "Laurel" };
        var menu = new ContextMenuStrip();
        menu.Items.Add("Open Laurel", null, (_, _) => Restore?.Invoke());
        menu.Items.Add("Timed unlock queue", null, (_, _) => { Restore?.Invoke(); TimedForm.Open(); });
        menu.Items.Add("Pause or resume", null, (_, _) => Runner.SetPaused(!Runner.Paused));
        menu.Items.Add("Quit", null, (_, _) => Quit?.Invoke());
        icon.ContextMenuStrip = menu;
        icon.DoubleClick += (_, _) => Restore?.Invoke();

        Runner.Changed += Update;
        Runner.Finished += message => icon.ShowBalloonTip(5000, "Laurel", message, ToolTipIcon.Info);
        Update();
    }

    static void Update()
    {
        // a finished balloon needs the icon to stay
        if (Runner.Active) icon.Visible = true;
        string text = "Laurel. " + Runner.Status();
        icon.Text = text.Length > 63 ? text[..63] : text;
    }

    // asks what closing should do while a timed unlock is going, true means really quit
    public static bool ConfirmQuit(Action minimize)
    {
        if (!Runner.Active || Runner.Paused) return true;
        var answer = MessageBox.Show(
            "A timed unlock is running. Keep it going in the tray?\n\nNo quits, and you can resume it next time.",
            "Laurel", MessageBoxButtons.YesNoCancel);
        if (answer == DialogResult.Yes) minimize();
        return answer == DialogResult.No;
    }

    public static void Dispose() => icon?.Dispose();
}
