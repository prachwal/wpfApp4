using System.Windows;
using WpfApp4.Behaviors;

namespace WpfApp4.Modules.ChipDemos.Tests;

public sealed class BindingProxyTests
{
    [Fact]
    public void Data_RoundTripsValue()
    {
        // DependencyObject creation needs an STA thread, as in the other WPF tests in this repo.
        object value = new();
        object? read = null;
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                BindingProxy proxy = new() { Data = value };
                read = proxy.Data;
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
        Assert.Same(value, read);
    }
}
