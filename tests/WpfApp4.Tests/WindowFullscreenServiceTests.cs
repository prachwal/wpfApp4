using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Tests;

public sealed class WindowFullscreenServiceTests
{
    [Fact]
    public void SetFullScreen_FiresEventOnlyWhenStateChanges()
    {
        WindowFullscreenService service = new();
        List<bool> events = [];
        service.FullScreenChanged += (_, value) => events.Add(value);

        Assert.False(service.IsFullScreen);

        service.SetFullScreen(false);
        Assert.Empty(events);

        service.SetFullScreen(true);
        Assert.True(service.IsFullScreen);
        Assert.Equal([true], events);

        service.SetFullScreen(true);
        Assert.Equal([true], events);

        service.SetFullScreen(false);
        Assert.False(service.IsFullScreen);
        Assert.Equal([true, false], events);
    }

    [Fact]
    public void ToggleFullScreen_FlipsStateAndNotifies()
    {
        WindowFullscreenService service = new();
        List<bool> events = [];
        service.FullScreenChanged += (_, value) => events.Add(value);

        service.ToggleFullScreen();
        Assert.True(service.IsFullScreen);

        service.ToggleFullScreen();
        Assert.False(service.IsFullScreen);
        Assert.Equal([true, false], events);
    }
}
