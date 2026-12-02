using WpfApp4.Services;
using WpfApp4.ViewModels;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class PrinterExpansionDefinitionsTests
{
    private sealed class Host : IPrinterExpansionHost
    {
        public PrinterStatus? PrinterStatus { get; set; }
        public List<(string Id, bool Attached)> Calls { get; } = [];

        public bool SetPrinter(string profileId, bool attached)
        {
            Calls.Add((profileId, attached));
            return true;
        }
    }

    private static readonly IReadOnlyList<PrinterPanelChoice> Printers =
        [new("fx80", "Epson FX-80"), new("fx100", "Epson FX-100")];

    [Fact]
    public void Definitions_IdsArePrinterPrefixedAndCopyScoped()
    {
        IReadOnlyList<ExpansionDefinition<Host>> definitions =
            PrinterExpansionViewModel.Definitions<Host>("msx", ExpansionBus.Centronics, Printers);

        Assert.Equal(["printer-fx80", "printer-fx100"], definitions.Select(d => d.Info.Id));
        Assert.All(definitions, d =>
        {
            Assert.Equal("msx", d.Info.MachineId);
            Assert.Equal(ExpansionBus.Centronics, d.Info.Bus);
            Assert.Equal(ExpansionScope.Copy, d.Info.Scope);
        });
        Assert.Equal("Epson FX-80", definitions[0].Info.Name);
    }

    [Fact]
    public void Definitions_IsAttachedFollowsProfile()
    {
        IReadOnlyList<ExpansionDefinition<Host>> definitions =
            PrinterExpansionViewModel.Definitions<Host>("msx", ExpansionBus.Centronics, Printers);
        Host host = new() { PrinterStatus = new PrinterStatus("FX100", "Epson FX-100", null, 0, false) };

        Assert.False(definitions[0].IsAttached(host));
        Assert.True(definitions[1].IsAttached(host));

        Assert.True(definitions[0].SetAttached(host, true));
        Assert.Equal([("fx80", true)], host.Calls);
    }

    [Fact]
    public void Definitions_PassUnavailableKey()
    {
        IReadOnlyList<ExpansionDefinition<Host>> definitions =
            PrinterExpansionViewModel.Definitions<Host>("msx", ExpansionBus.Centronics, Printers, h => "Reason.Key");

        Assert.Equal("Reason.Key", definitions[0].UnavailableReasonKey?.Invoke(new Host()));
        Assert.Null(PrinterExpansionViewModel.Definitions<Host>("msx", ExpansionBus.Centronics, Printers)[0].UnavailableReasonKey);
    }
}
