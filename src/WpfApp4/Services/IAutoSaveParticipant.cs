namespace WpfApp4.Services;

public interface IAutoSaveParticipant
{
    bool HasPendingChanges { get; }

    Task AutoSaveAsync(CancellationToken cancellationToken = default);
}
