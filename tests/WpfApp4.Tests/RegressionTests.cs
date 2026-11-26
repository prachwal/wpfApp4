using System.IO;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Tests;

public sealed class RegressionTests : IDisposable
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(5);

    private readonly string _tempDirectory = Path.Combine(Path.GetTempPath(), $"WpfApp4Tests_{Guid.NewGuid():N}");

    public void Dispose()
    {
        if (Directory.Exists(_tempDirectory))
        {
            Directory.Delete(_tempDirectory, recursive: true);
        }
    }

    [Fact]
    public async Task SettingsViewModelSave_WhileAnotherUpdateIsInFlight_KeepsThatUpdate()
    {
        using JsonUserSettingsService settings = CreateSettingsService();
        SettingsViewModel viewModel = new(
            new ThemeService(),
            settings,
            new AppVersionProvider(),
            new LocalizationService(),
            new WindowsShellService(NullLogger<WindowsShellService>.Instance),
            new NavigationService(new EmptyServiceProvider()),
            Options.Create(new AppOptions()),
            NullLogger<SettingsViewModel>.Instance);
        viewModel.ConfirmBeforeExit = true;

        using ManualResetEventSlim updateStarted = new();
        using ManualResetEventSlim finishUpdate = new();
        Task otherUpdate = Task.Run(() => settings.UpdateAsync(current =>
        {
            updateStarted.Set();
            finishUpdate.Wait(Timeout);
            return current with { IsNavigationPaneOpen = false };
        }));
        Assert.True(updateStarted.Wait(Timeout));

        Task save = viewModel.SaveCommand.ExecuteAsync(null);
        finishUpdate.Set();
        await Task.WhenAll(otherUpdate, save).WaitAsync(Timeout);

        Assert.True(settings.Current.ConfirmBeforeExit);
        Assert.False(settings.Current.IsNavigationPaneOpen);
        Assert.False(viewModel.HasUnsavedChanges);
    }

    [Fact]
    public async Task SettingsChanged_WhenSubscriberIsSlow_IsNotOvertakenByNewerNotification()
    {
        using JsonUserSettingsService settings = CreateSettingsService();
        using ManualResetEventSlim firstDelivery = new();
        using ManualResetEventSlim releaseFirst = new();
        using ManualResetEventSlim newerDelivery = new();
        settings.SettingsChanged += (_, changed) =>
        {
            if (changed.ConfirmBeforeExit)
            {
                newerDelivery.Set();
                return;
            }

            firstDelivery.Set();
            releaseFirst.Wait(Timeout);
        };

        Task first = Task.Run(() => settings.UpdateAsync(current => current with { ShowStatusBar = false }));
        Assert.True(firstDelivery.Wait(Timeout));
        Task second = Task.Run(() => settings.UpdateAsync(current => current with { ConfirmBeforeExit = true }));

        bool overtaken = newerDelivery.Wait(TimeSpan.FromMilliseconds(500));
        releaseFirst.Set();
        await Task.WhenAll(first, second).WaitAsync(Timeout);

        Assert.False(overtaken);
        Assert.True(newerDelivery.IsSet);
    }

    [Fact]
    public void TryAcquirePrimary_WhenPipeDeniesAccess_ReturnsFalseWithoutThrowing()
    {
        string key = $"Test_{Guid.NewGuid():N}";
        using SingleInstanceService primary = new(NullLogger<SingleInstanceService>.Instance, key);
        Assert.True(primary.TryAcquirePrimary([]));

        PipeSecurity security = new();
        security.AddAccessRule(new PipeAccessRule(
            WindowsIdentity.GetCurrent().User!, PipeAccessRights.ReadWrite, AccessControlType.Deny));
        using NamedPipeServerStream deniedPipe = NamedPipeServerStreamAcl.Create(
            $"WpfApp4_Pipe_{key}", PipeDirection.In, 1, PipeTransmissionMode.Byte, PipeOptions.None, 0, 0, security);

        // A mutex is re-entrant per thread, but createdNew is still false for the second instance.
        using SingleInstanceService secondary = new(NullLogger<SingleInstanceService>.Instance, key);

        Assert.False(secondary.TryAcquirePrimary(["--open"]));
    }

    [Fact]
    public async Task ListenLoop_WhenPipeCannotBeCreated_BacksOffBetweenAttempts()
    {
        string key = $"Test_{Guid.NewGuid():N}";
        using NamedPipeServerStream blocker = new($"WpfApp4_Pipe_{key}", PipeDirection.In, 1);
        CountingLogger logger = new();
        using SingleInstanceService service = new(logger, key);
        Assert.True(service.TryAcquirePrimary([]));

        service.StartListening();
        await Task.Delay(600);

        Assert.InRange(logger.Warnings, 1, 3);
    }

    private JsonUserSettingsService CreateSettingsService() => new(
        Options.Create(new AppOptions()),
        NullLogger<JsonUserSettingsService>.Instance,
        Path.Combine(_tempDirectory, "settings.json"));

    private sealed class EmptyServiceProvider : IServiceProvider
    {
        public object? GetService(Type serviceType) => null;
    }

    private sealed class CountingLogger : ILogger<SingleInstanceService>
    {
        private int _warnings;

        public int Warnings => Volatile.Read(ref _warnings);

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (logLevel == LogLevel.Warning)
            {
                Interlocked.Increment(ref _warnings);
            }
        }
    }
}
