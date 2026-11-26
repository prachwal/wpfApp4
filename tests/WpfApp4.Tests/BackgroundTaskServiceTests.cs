using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class BackgroundTaskServiceTests
{
    [Fact]
    public async Task RunAsync_ReportsProgressExecutesOffCallingThreadAndResetsBusyState()
    {
        using NotificationService notificationService = new(NullLogger<NotificationService>.Instance);
        LocalizationService localizationService = new();
        using BackgroundTaskService taskService = new(
            notificationService,
            localizationService,
            NullLogger<BackgroundTaskService>.Instance);

        List<double> observedPercents = [];
        List<string?> observedMessages = [];
        taskService.PropertyChanged += (_, args) =>
        {
            if (args.PropertyName == nameof(IBackgroundTaskService.ProgressPercent) && taskService.IsBusy)
            {
                observedPercents.Add(taskService.ProgressPercent);
            }
            else if (args.PropertyName == nameof(IBackgroundTaskService.CurrentMessage) && taskService.IsBusy)
            {
                observedMessages.Add(taskService.CurrentMessage);
            }
        };

        int callerThreadId = Environment.CurrentManagedThreadId;
        int? workerThreadId = null;

        string? result = await taskService.RunAsync(
            async (progress, ct) =>
            {
                workerThreadId = Environment.CurrentManagedThreadId;
                Assert.True(taskService.IsBusy);
                Assert.True(taskService.CancelCommand.CanExecute(null));

                progress.Report(new TaskProgress(45, "Halfway"));
                await Task.Delay(10, ct);
                progress.Report(new TaskProgress(100, "Done"));
                return "ok";
            },
            initialMessage: "Starting...");

        Assert.Equal("ok", result);
        Assert.NotNull(workerThreadId);
        Assert.NotEqual(callerThreadId, workerThreadId);
        Assert.False(taskService.IsBusy);
        Assert.False(taskService.CancelCommand.CanExecute(null));
        Assert.Null(taskService.CurrentMessage);
        Assert.Equal(0, taskService.ProgressPercent);
        Assert.Contains(45d, observedPercents);
        Assert.Contains(100d, observedPercents);
        Assert.Contains("Starting...", observedMessages);
        Assert.Contains("Halfway", observedMessages);
        Assert.Contains("Done", observedMessages);
        Assert.Empty(notificationService.Notifications);
    }

    [Fact]
    public async Task CancelCommand_CancelsRunningWorkWithoutErrorNotification()
    {
        using NotificationService notificationService = new(NullLogger<NotificationService>.Instance);
        LocalizationService localizationService = new();
        using BackgroundTaskService taskService = new(
            notificationService,
            localizationService,
            NullLogger<BackgroundTaskService>.Instance);

        TaskCompletionSource started = new(TaskCreationOptions.RunContinuationsAsynchronously);

        Task<int> runTask = taskService.RunAsync(
            async (_, ct) =>
            {
                started.TrySetResult();
                await Task.Delay(TimeSpan.FromSeconds(10), ct);
                return 123;
            },
            initialMessage: "Working");

        await started.Task.WaitAsync(TimeSpan.FromSeconds(2));
        Assert.True(taskService.CancelCommand.CanExecute(null));

        taskService.CancelCommand.Execute(null);
        int result = await runTask;

        Assert.Equal(0, result);
        Assert.False(taskService.IsBusy);
        Assert.Empty(notificationService.Notifications);
    }

    [Fact]
    public async Task RunAsync_WhenWorkThrows_ShowsErrorNotificationAndResetsState()
    {
        using NotificationService notificationService = new(NullLogger<NotificationService>.Instance);
        LocalizationService localizationService = new();
        localizationService.SetLanguage("en-US");
        using BackgroundTaskService taskService = new(
            notificationService,
            localizationService,
            NullLogger<BackgroundTaskService>.Instance);

        await taskService.RunAsync((_, _) => throw new InvalidOperationException("Boom!"));

        Assert.False(taskService.IsBusy);
        NotificationMessage notification = Assert.Single(notificationService.Notifications);
        Assert.Equal(NotificationSeverity.Error, notification.Severity);
        Assert.Equal("Background operation failed", notification.Title);
        Assert.Equal("Boom!", notification.Message);
    }
}
