namespace WpfApp4.Services;

public interface ITrayIconService : IDisposable
{
    bool IsVisible { get; }

    event EventHandler? ShowRequested;

    event EventHandler? ExitRequested;

    void Initialize(string tooltip);

    void Show();

    void Hide();

    void UpdateTooltip(string tooltip);

    void UpdateLabels(string showLabel, string exitLabel);
}
