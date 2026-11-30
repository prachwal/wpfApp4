using System.Runtime.ExceptionServices;
using System.Windows;
using System.Windows.Controls;
using Xunit;

namespace WpfApp4.Tests;

public sealed class MachineLogoTests
{
    /// <summary>A machine without a badge falls back to a shared font icon without any error, so check every machine.</summary>
    [Fact]
    public void EveryMachine_HasItsOwnBadge()
    {
        Exception? failure = null;
        Thread thread = new(() =>
        {
            try
            {
                // The compiled dictionary: x:Shared works only there.
                _ = System.IO.Packaging.PackUriHelper.UriSchemePack;
                ResourceDictionary logos = (ResourceDictionary)Application.LoadComponent(
                    new Uri("/WpfApp4;component/Resources/MachineLogos.xaml", UriKind.Relative));
                string[] machines = ["emulator", "amstrad", "msx", "zxspectrum", "kaypro", "atari800", "console6502", "apple1", "cpm", "trs80", "vic20", "plus4", "pet"];
                foreach (string machine in machines)
                {
                    Viewbox first = Assert.IsType<Viewbox>(logos[$"MachineLogo.{machine}"]);
                    Assert.NotSame(first, logos[$"MachineLogo.{machine}"]); // the sidebar and a tile show it at once
                }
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
