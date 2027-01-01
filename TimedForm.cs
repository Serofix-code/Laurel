namespace Laurel;

sealed class TimedForm : Form
{
    static TimedForm open;

    readonly ListBox list = new() { Dock = DockStyle.Fill, BorderStyle = BorderStyle.None, IntegralHeight = false };
    readonly Label status = new() { Dock = DockStyle.Bottom, Height = 44, TextAlign = ContentAlignment.MiddleLeft };
    readonly Button pause = new() { AutoSize = true };
    string shown;

    public static void Open()
    {
        if (open == null || open.IsDisposed) open = new TimedForm();
        open.Show();
        open.Activate();
    }

    TimedForm()
    {
        Text = "Timed unlock queue";
        ClientSize = new Size(480, 320);
        StartPosition = FormStartPosition.CenterScreen;

        var bar = new FlowLayoutPanel { Dock = DockStyle.Top, AutoSize = true, Padding = new Padding(3) };
        var remove = new Button { Text = "Remove selected", AutoSize = true };
        bar.Controls.AddRange(new Control[] { pause, remove });
        Controls.Add(list);
        Controls.Add(bar);
        Controls.Add(status);

        pause.Click += (_, _) => Runner.SetPaused(!Runner.Paused);
        remove.Click += (_, _) =>
        {
            int i = list.SelectedIndex;
            if (i >= 0 && i < Runner.Jobs.Count) Runner.Remove(Runner.Jobs[i]);
        };
        Runner.Changed += Fill;
        FormClosed += (_, _) => Runner.Changed -= Fill;
        Load += (_, _) => Theme.Apply(this);
        Fill();
    }

    void Fill()
    {
        var lines = Runner.Jobs.Select(j => $"{j.Game}: {j.Left.Count} of {j.Total} left").ToArray();
        if (shown != string.Join("\n", lines))
        {
            shown = string.Join("\n", lines);
            list.Items.Clear();
            list.Items.AddRange(lines);
        }
        status.Text = Runner.Status();
        pause.Text = Runner.Paused ? "Resume" : "Pause";
        pause.Enabled = Runner.Active;
    }
}
