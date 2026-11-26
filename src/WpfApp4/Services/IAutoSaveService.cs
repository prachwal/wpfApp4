namespace WpfApp4.Services;

public interface IAutoSaveService : IDisposable
{
    TimeSpan Interval { get; }

    bool IsRunning { get; }

    void Start();

    Task StopAsync();

    Task TriggerSaveAsync(CancellationToken cancellationToken = default);
}
