using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using WpfApp4.Behaviors;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class ReturnFocusBehaviorTests
{
    private static readonly string[] Items = ["a", "b"];

    /// <summary>Runs the body on an STA thread with a shown window holding a combo box and a focusable screen.</summary>
    private static void RunInWindow(Action<ComboBox, Border, Window> body)
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                Border screen = new() { Focusable = true };
                AutomationProperties.SetAutomationId(screen, "Screen");
                ComboBox combo = new() { ItemsSource = Items, SelectedIndex = 0 };
                ReturnFocusBehavior.SetTargetAutomationId(combo, "Screen");
                StackPanel root = new();
                root.Children.Add(combo);
                root.Children.Add(screen);
                Window window = new() { Content = root };
                window.Show();
                window.UpdateLayout();
                try
                {
                    body(combo, screen, window);
                }
                finally
                {
                    window.Close();
                }
            }
            catch (Exception ex)
            {
                failure = ex;
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        Assert.Null(failure);
    }

    [Fact]
    public void PickingAnItemInTheList_MovesFocusToTheTargetElement()
    {
        RunInWindow((combo, screen, window) =>
        {
            combo.Focus();
            combo.IsDropDownOpen = true;
            combo.SelectedIndex = 1;
            combo.IsDropDownOpen = false;
            Assert.Same(screen, FocusManager.GetFocusedElement(window));
        });
    }

    [Fact]
    public void ArrowKeysThroughAClosedComboBox_KeepTheFocusOnIt()
    {
        RunInWindow((combo, screen, window) =>
        {
            combo.Focus();

            foreach ((Key key, int expected) in new[] { (Key.Down, 1), (Key.Up, 0) })
            {
                combo.RaiseEvent(new KeyEventArgs(Keyboard.PrimaryDevice, PresentationSource.FromVisual(window), 0, key)
                {
                    RoutedEvent = Keyboard.KeyDownEvent
                });

                Assert.Equal(expected, combo.SelectedIndex);
                Assert.Same(combo, FocusManager.GetFocusedElement(window));
            }
        });
    }

    [Fact]
    public void SelectionFromTheViewModel_LeavesTheFocusWhereItIs()
    {
        RunInWindow((combo, screen, window) =>
        {
            combo.Focus();
            combo.SelectedIndex = 1;

            Assert.Same(combo, FocusManager.GetFocusedElement(window));
        });
    }
}
