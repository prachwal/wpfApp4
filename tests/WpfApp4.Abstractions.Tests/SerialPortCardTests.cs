using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WpfApp4.Behaviors;
using WpfApp4.Views;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class SerialPortCardTests
{
    /// <summary>Hosts a card on an STA thread (with <paramref name="hostTarget"/> set on it when given) and returns the device combo box's target.</summary>
    private static string? DeviceComboTarget(string? hostTarget)
    {
        string? result = null;
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                SerialPortCard card = new();
                if (hostTarget is not null) ReturnFocusBehavior.SetTargetAutomationId(card, hostTarget);
                Window window = new() { Content = card };
                window.Show();
                window.UpdateLayout();
                try
                {
                    result = ReturnFocusBehavior.GetTargetAutomationId(FindComboBox(card, "SerialDeviceComboBox"));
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
        return result;
    }

    private static ComboBox FindComboBox(DependencyObject root, string automationId) =>
        FindComboBoxOrNull(root, automationId) ?? throw new InvalidOperationException($"No ComboBox with AutomationId {automationId}.");

    private static ComboBox? FindComboBoxOrNull(DependencyObject root, string automationId)
    {
        if (root is ComboBox box && System.Windows.Automation.AutomationProperties.GetAutomationId(box) == automationId) return box;
        foreach (object child in LogicalTreeHelper.GetChildren(root))
        {
            if (child is DependencyObject item && FindComboBoxOrNull(item, automationId) is { } found) return found;
        }

        return null;
    }

    [Fact]
    public void UnhostedCard_TargetsTheRasterMachineScreen()
    {
        Assert.Equal("MachineScreenBorder", DeviceComboTarget(null));
    }

    [Fact]
    public void HostedCard_PassesItsHostScreenToItsComboBoxes()
    {
        Assert.Equal("EmulatorScreenBorder", DeviceComboTarget("EmulatorScreenBorder"));
    }
}
