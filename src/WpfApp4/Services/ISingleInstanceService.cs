namespace WpfApp4.Services;

public interface ISingleInstanceService : IDisposable
{
    bool IsPrimaryInstance { get; }

    event EventHandler<IReadOnlyList<string>>? SecondInstanceActivated;

    bool TryAcquirePrimary(string[] args);

    void StartListening();
}
