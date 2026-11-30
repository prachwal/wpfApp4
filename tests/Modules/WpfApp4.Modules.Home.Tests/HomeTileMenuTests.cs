using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using WpfApp4.ViewModels;
using WpfApp4.Views;
using Xunit;

namespace WpfApp4.Modules.Home.Tests;

public sealed class HomeTileMenuTests
{
    /// <summary>
    /// The menu is outside the visual tree, so a wrong binding fails silently. This loads the real tile template and checks that
    /// every item gets its text, command and enabled state from the tile.
    /// </summary>
    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TileMenu_TakesTextsCommandsAndEnabledStateFromTheTile(bool active) => RunOnStaThread(() =>
    {
        List<string> executed = [];
        HomeLaunchTile tile = new("msx", "", "MSX", isEmulator: true)
        {
            OpenText = "open",
            ResetText = "reset",
            PowerOffText = "off",
            RemoveText = "remove",
            ToggleRunText = "run",
            IsActive = active,
            OpenCommand = Record("open"),
            ToggleRunCommand = Record("run"),
            ResetCommand = Record("reset"),
            PowerOffCommand = Record("off"),
            RemoveCommand = Record("remove"),
        };

        // The view's resources name two converters that App.xaml provides.
        Application application = Application.Current ?? new Application();
        application.Resources["BooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();
        application.Resources["InverseBooleanToVisibilityConverter"] = new BooleanToVisibilityConverter();

        HomeView view = new();
        DataTemplate template = (DataTemplate)view.Resources["HomeLaunchTileTemplate"];
        Button button = (Button)template.LoadContent();
        button.DataContext = tile;
        ContextMenu menu = button.ContextMenu!;
        menu.PlacementTarget = button;
        menu.ApplyTemplate();
        button.Dispatcher.Invoke(() => { }, System.Windows.Threading.DispatcherPriority.ContextIdle); // let bindings run

        MenuItem[] items = [.. menu.Items.OfType<MenuItem>()];
        Assert.Equal(["open", "run", "reset", "off", "remove"], items.Select(item => (string)item.Header));
        Assert.Equal([true, true, active, active, true], items.Select(item => item.IsEnabled));
        foreach (MenuItem item in items)
        {
            item.Command.Execute(null);
        }

        Assert.Equal(["open", "run", "reset", "off", "remove"], executed);

        CommunityToolkit.Mvvm.Input.RelayCommand Record(string name) => new(() => executed.Add(name));
    });

    private static void RunOnStaThread(Action test)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                test();
            }
            catch (Exception exception)
            {
                failure = exception;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null)
        {
            ExceptionDispatchInfo.Capture(failure).Throw();
        }
    }
}
