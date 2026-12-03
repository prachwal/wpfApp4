using System.Globalization;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Programuje kanał 5 drugiego 8237 i pokazuje adresy słów oraz terminal count 16-bitowego DMA AT.</summary>
public sealed class Dma16BitDemo : ChipDemo
{
    private AtDmaController _dma = new();
    private uint _lastAddress;
    private bool _terminalCount;
    private bool _transferred;

    public override string Id => "dma.16bit";
    public override string Chip => "Intel 8237 AT DMA";
    public override string Group => "IBM PC";
    public override string Title => "8237 — DMA 16-bit";
    public override string Description => "Używa kanału 5, strony 8Bh, adresów wyrównanych do słowa i licznika terminal count.";
    public override long ClockHz => 6_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("address", "Offset słowa", DemoParameterKind.Number, 0x1234, 0, 65535),
        new("page", "Strona fizyczna", DemoParameterKind.Number, 0x34, 0, 255),
        new("count", "Licznik N−1", DemoParameterKind.Number, 1, 0, 65535),
        new("transfer", "Transfer słowa", DemoParameterKind.Action, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("ch5", "Kanał 5 — adresy słów", "Kanał 5 przesyła słowa: adres bajtowy = offset słowa × 2, licznik zlicza słowa.",
            new Dictionary<string, double> { ["address"] = 0x1234, ["page"] = 0x34, ["count"] = 1 }, ["address", "page", "count", "transfer"]),
        new("page", "Strona i adres 24-bit", "Adres fizyczny = strona × 10000h + offset × 2; rejestr strony 8Bh daje bity 16–23.",
            new Dictionary<string, double> { ["address"] = 0x0001, ["page"] = 0xA5, ["count"] = 0 }, ["address", "page", "transfer"]),
        new("cascade", "Kanał 4 = kaskada", "Kanał 4 jest zarezerwowany na kaskadę z 8237 nr 1: DREQ 4 nie daje transferu.",
            new Dictionary<string, double> { ["address"] = 0x0000, ["page"] = 0x00, ["count"] = 1 }, ["address", "page", "count"]),
        new("count0", "Licznik 0 = jeden transfer", "Licznik 0000h to jedno przesłane słowo i od razu TC.",
            new Dictionary<string, double> { ["address"] = 0x2000, ["page"] = 0x00, ["count"] = 0 }, ["address", "page", "count", "transfer"]),
    ];

    protected override void OnReset() { _dma = new AtDmaController(); _lastAddress = 0; _terminalCount = false; _transferred = false; Configure(); }
    protected override void OnStep(long cycles) => _dma.Advance(cycles);

    protected override void OnParameterChanged(string key, double value)
    {
        if (key == "transfer")
        {
            if (value == 0) return;
            _dma.SetDreq(5, true);
            _transferred = _dma.TryNextTransfer(5, out _lastAddress, out _terminalCount);
            Record("DMA5", _transferred ? $"{_lastAddress:X6}{(_terminalCount ? " TC" : string.Empty)}" : "kanał zamaskowany");
        }
        else Configure();
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "ch5" => Channel5Checks(cancellationToken),
        "page" => PageChecks(cancellationToken),
        "cascade" => CascadeChecks(cancellationToken),
        "count0" => Count0Checks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> Channel5Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var dma = NewProgrammedDma(0x1234, 1, 0x34);
        dma.SetDreq(5, true);
        var first = dma.TryNextTransfer(5, out var address1, out var tc1);
        dma.SetDreq(5, false);
        dma.SetDreq(5, true);
        var second = dma.TryNextTransfer(5, out var address2, out var tc2);
        var exhausted = !dma.TryNextTransfer(5, out _, out _);
        yield return DemoCheck.True("Kanał 5: adres word-address i TC po dwóch transferach",
            first && second && address1 == 0x342468 && address2 == 0x34246A && !tc1 && tc2 && exhausted,
            "342468h, 34246Ah + TC, potem brak transferu", $"{address1:X6}/{address2:X6}, TC={tc1}/{tc2}, exhausted={exhausted}");

    }

    private static IEnumerable<DemoCheck> PageChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var page = NewProgrammedDma(0x0001, 0, 0xA5);
        page.SetDreq(5, true);
        var pageWorks = page.TryNextTransfer(5, out var pageAddress, out var pageTc) && pageAddress == 0xA50002 && pageTc;
        yield return DemoCheck.True("Strona DMA 5 buduje adres fizyczny 24-bit", pageWorks, "A50002h", $"{pageAddress:X6}");
    }

    private static IEnumerable<DemoCheck> CascadeChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var reserved = NewProgrammedDma(0, 1, 0);
        reserved.SetDreq(4, true);
        var channel4Blocked = !reserved.TryNextTransfer(4, out _, out _);
        yield return DemoCheck.True("Kanał 4 jest zarezerwowany na kaskadę", channel4Blocked, "brak transferu", channel4Blocked ? "zablokowany" : "transfer");
    }

    private static IEnumerable<DemoCheck> Count0Checks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var count = NewProgrammedDma(0x2000, 0, 0);
        count.SetDreq(5, true);
        var tc = count.TryNextTransfer(5, out _, out var tcFlag) && tcFlag;
        yield return DemoCheck.True("Licznik 0000h oznacza jeden transfer i TC", tc, "TC po jednym słowie", tc ? "TC" : "brak TC");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [
        new("ADDR5", 0xC4, (byte)_lastAddress, $"{_lastAddress:X6}"),
        new("COUNT5", 0xC6, (byte)(Values["count"] - ( _transferred ? 1 : 0)), _terminalCount ? "TC" : Values["count"].ToString("0", CultureInfo.InvariantCulture)),
        new("PAGE5", 0x8B, (byte)Values["page"], $"{(byte)Values["page"]:X2}h")
    ];

    private void Configure()
    {
        _dma = NewProgrammedDma((ushort)Values["address"], (ushort)Values["count"], (byte)Values["page"]);
        _lastAddress = 0; _terminalCount = false; _transferred = false;
    }

    private static AtDmaController NewProgrammedDma(ushort address, ushort count, byte page)
    {
        var dma = new AtDmaController();
        dma.Out(0xD8, 0); // secondary byte pointer clear
        dma.Out(0xC4, (byte)address); dma.Out(0xC4, (byte)(address >> 8));
        dma.Out(0xC6, (byte)count); dma.Out(0xC6, (byte)(count >> 8));
        dma.Out(0xD6, 0x49); // single, device-to-memory, local channel 1 (AT channel 5)
        dma.Out(0xD4, 0x01); // unmask local channel 1
        dma.Out(0x8B, page);
        return dma;
    }
}
