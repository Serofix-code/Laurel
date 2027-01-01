namespace Laurel;

// how the ticked achievements get spread out over time
sealed class TimedDialog : Form
{
    readonly NumericUpDown hours = new() { Minimum = 0.1m, Maximum = 1000, DecimalPlaces = 1, Value = 5, Width = 90 };
    readonly NumericUpDown gap = new() { Minimum = 0.5m, Maximum = 1000, DecimalPlaces = 1, Value = 3, Width = 90 };
    readonly NumericUpDown randomness = new() { Minimum = 0, Maximum = 100, Value = 60, Width = 90 };
    readonly CheckBox common = new() { Text = "Most common first, rarest last", Checked = true, AutoSize = true };

    public TimedDialog(int count)
    {
        Text = "Timed unlock";
        FormBorderStyle = FormBorderStyle.FixedDialog;
        MaximizeBox = MinimizeBox = false;
        StartPosition = FormStartPosition.CenterParent;
        AutoSize = true;
        AutoSizeMode = AutoSizeMode.GrowAndShrink;
        Padding = new Padding(12);

        var table = new TableLayoutPanel { AutoSize = true, ColumnCount = 2 };
        void Row(string text, Control control)
        {
            table.Controls.Add(new Label { Text = text, AutoSize = true, Padding = new Padding(0, 5, 12, 0) });
            table.Controls.Add(control);
        }
        void Wide(Control control)
        {
            table.Controls.Add(control);
            table.SetColumnSpan(control, 2);
        }

        Wide(new Label { Text = $"{count} achievements will unlock one at a time.", AutoSize = true, Padding = new Padding(0, 0, 0, 8) });
        Row("Spread over (hours)", hours);
        Row("At least this far apart (minutes)", gap);
        Row("Randomness (%)", randomness);
        Wide(common);
        Wide(new Label
        {
            Text = "Laurel has to stay running, in the tray is fine, and the PC awake.\nSites that track achievements may still notice.",
            AutoSize = true, Padding = new Padding(0, 8, 0, 8)
        });

        var buttons = new FlowLayoutPanel { AutoSize = true };
        var start = new Button { Text = "Start", DialogResult = DialogResult.OK, AutoSize = true };
        var cancel = new Button { Text = "Cancel", DialogResult = DialogResult.Cancel, AutoSize = true };
        buttons.Controls.AddRange(new Control[] { start, cancel });
        Wide(buttons);

        Controls.Add(table);
        AcceptButton = start;
        CancelButton = cancel;
        Load += (_, _) => Theme.Apply(this);
    }

    // asks how to spread them and puts them in the queue
    public static bool Ask(uint appId, string game, List<AchievementState> picked)
    {
        using var dialog = new TimedDialog(picked.Count);
        if (dialog.ShowDialog() != DialogResult.OK) return false;
        if (dialog.common.Checked) picked = picked.OrderByDescending(a => a.Percent).ToList();
        var waits = dialog.Waits(picked.Count);
        Runner.Add(new TimedJob
        {
            AppId = appId, Game = game, Total = picked.Count,
            Left = picked.Select((a, i) => new TimedItem(a.Id, a.Name, waits[i].TotalSeconds)).ToList()
        });
        return true;
    }

    // the wait before each unlock, never shorter than the chosen minimum
    public List<TimeSpan> Waits(int count)
    {
        double spread = (double)randomness.Value / 100;
        var weights = Enumerable.Range(0, count).Select(_ => 1 + spread * (Random.Shared.NextDouble() * 2 - 1) + 0.05).ToList();
        double shortest = (double)gap.Value;
        double extra = Math.Max(0, (double)hours.Value * 60 - shortest * count);
        double sum = weights.Sum();
        return weights.Select(w => TimeSpan.FromMinutes(shortest + extra * w / sum)).ToList();
    }
}
