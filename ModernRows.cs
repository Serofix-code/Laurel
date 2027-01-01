using System.ComponentModel;
using System.Windows.Media;

namespace Laurel;

abstract class Row : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler PropertyChanged;
    protected void Changed(string name) => PropertyChanged?.Invoke(this, new(name));
}

sealed class GameCard : Row
{
    ImageSource art;
    public Game Game { get; init; }
    public string Name => Game.Name;
    public string Progress => Library.Describe(Game).Progress;
    public string Notes => Library.Describe(Game).Notes;
    public double Share => Game.Total > 0 && Game.Done > 0 && !Program.Demo ? (double)Game.Done / Game.Total : 0;
    public ImageSource Art { get => art; set { art = value; Changed(nameof(Art)); } }
}

sealed class AchievementRow : Row
{
    ImageSource icon;
    bool ticked, focused;
    public bool Focused { get => focused; set { focused = value; Changed(nameof(Focused)); } }
    public AchievementState State { get; init; }
    public string Name => State.Name;
    public string Description => State.Description;
    public bool Open => !State.Protected;
    public double Fade => State.Protected ? 0.55 : 1;
    public double Percent => Math.Max(0, State.Percent);
    public string Players => State.Percent >= 0 ? $"{State.Percent:0.0}% of players" : "";
    public string Note => State.Protected ? "protected"
        : State.Time > 0 && !Program.Demo ? DateTimeOffset.FromUnixTimeSeconds(State.Time).LocalDateTime.ToString("g")
        : State.Hidden ? "hidden" : "";
    public bool Checked { get => ticked; set { if (Open) ticked = value; Changed(nameof(Checked)); } }
    public ImageSource Icon { get => icon; set { icon = value; Changed(nameof(Icon)); } }
}

sealed class StatRow : Row
{
    public StatState State { get; init; }
    public string Name => State.Name;
    public bool Protected => State.Protected;
    public string Note => State.Protected ? "protected" : State.IncrementOnly ? "can only go up" : "";
    public string Value { get; set; }
}
