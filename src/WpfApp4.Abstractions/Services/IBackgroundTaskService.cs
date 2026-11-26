using System.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace WpfApp4.Services;

public interface IBackgroundTaskService : INotifyPropertyChanged
{
    bool IsBusy { get; }

    string? CurrentMessage { get; }

    double ProgressPercent { get; }

    bool IsIndeterminate { get; }

    IRelayCommand CancelCommand { get; }

    Task RunAsync(
        Func<IProgress<TaskProgress>, CancellationToken, Task> work,
        string? initialMessage = null,
        bool isIndeterminate = true,
        CancellationToken cancellationToken = default);

    Task<TResult?> RunAsync<TResult>(
        Func<IProgress<TaskProgress>, CancellationToken, Task<TResult>> work,
        string? initialMessage = null,
        bool isIndeterminate = true,
        CancellationToken cancellationToken = default);
}
