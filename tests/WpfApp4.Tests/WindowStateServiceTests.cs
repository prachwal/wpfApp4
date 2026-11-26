using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.Options;
using WpfApp4.Configuration;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class WindowStateServiceTests
{
    private sealed class StubUserSettingsService : IUserSettingsService
    {
        public UserSettings Current => UserSettings.Default;

        public string SettingsFilePath => "settings.json";

        public event EventHandler<UserSettings>? SettingsChanged;

        public Task<UserSettings> LoadAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);

        public Task SaveAsync(UserSettings settings, CancellationToken cancellationToken = default)
        {
            SettingsChanged?.Invoke(this, settings);
            return Task.CompletedTask;
        }

        public Task<UserSettings> UpdateAsync(Func<UserSettings, UserSettings> updater, CancellationToken cancellationToken = default)
        {
            UserSettings next = updater(Current);
            SettingsChanged?.Invoke(this, next);
            return Task.FromResult(next);
        }

        public Task<UserSettings> ResetToDefaultsAsync(CancellationToken cancellationToken = default) =>
            Task.FromResult(Current);
    }

    private static WindowStateService CreateService() =>
        new(
            new StubUserSettingsService(),
            Options.Create(new AppOptions()),
            NullLogger<WindowStateService>.Instance);

    [Fact]
    public void ClampToScreen_WhenInsideBounds_PreservesPlacement()
    {
        WindowStateService service = CreateService();
        ScreenRect screen = new(0, 0, 1920, 1080);
        WindowPlacementSettings placement = new()
        {
            Left = 200,
            Top = 150,
            Width = 1040,
            Height = 680,
            IsMaximized = true
        };

        WindowPlacementSettings result = service.ClampToScreen(placement, screen);

        Assert.Equal(placement, result);
    }

    [Fact]
    public void ClampToScreen_WhenOffScreenBottomRight_ClampsInsideScreen()
    {
        WindowStateService service = CreateService();
        ScreenRect screen = new(0, 0, 1920, 1080);
        WindowPlacementSettings placement = new()
        {
            Left = 2500,
            Top = 1500,
            Width = 1000,
            Height = 700
        };

        WindowPlacementSettings result = service.ClampToScreen(placement, screen);

        Assert.Equal(920, result.Left);
        Assert.Equal(380, result.Top);
        Assert.Equal(1000, result.Width);
        Assert.Equal(700, result.Height);
    }

    [Fact]
    public void ClampToScreen_WhenOffScreenTopLeft_ClampsToVirtualOrigin()
    {
        WindowStateService service = CreateService();
        ScreenRect screen = new(-1920, 0, 3840, 1080);
        WindowPlacementSettings placement = new()
        {
            Left = -2400,
            Top = -120,
            Width = 900,
            Height = 600
        };

        WindowPlacementSettings result = service.ClampToScreen(placement, screen);

        Assert.Equal(-1920, result.Left);
        Assert.Equal(0, result.Top);
        Assert.Equal(900, result.Width);
        Assert.Equal(600, result.Height);
    }

    [Fact]
    public void ClampToScreen_WhenLargerThanScreen_ShrinksToVirtualScreenSize()
    {
        WindowStateService service = CreateService();
        ScreenRect screen = new(0, 0, 1280, 720);
        WindowPlacementSettings placement = new()
        {
            Left = 100,
            Top = 100,
            Width = 2000,
            Height = 1400
        };

        WindowPlacementSettings result = service.ClampToScreen(placement, screen);

        Assert.Equal(0, result.Left);
        Assert.Equal(0, result.Top);
        Assert.Equal(1280, result.Width);
        Assert.Equal(720, result.Height);
    }

    [Fact]
    public void ClampToScreen_WhenNonFiniteOrNonPositive_SanitizesToCenteredValidBounds()
    {
        WindowStateService service = CreateService();
        ScreenRect screen = new(0, 0, 1920, 1080);
        WindowPlacementSettings placement = new()
        {
            Left = double.NaN,
            Top = double.PositiveInfinity,
            Width = -100,
            Height = 0
        };

        WindowPlacementSettings result = service.ClampToScreen(placement, screen);

        Assert.Equal(WindowPlacementSettings.DefaultWidth, result.Width);
        Assert.Equal(WindowPlacementSettings.DefaultHeight, result.Height);
        Assert.Equal((1920 - WindowPlacementSettings.DefaultWidth) / 2, result.Left);
        Assert.Equal((1080 - WindowPlacementSettings.DefaultHeight) / 2, result.Top);
    }
}
