using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Machines.Pc;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Programuje kanał DMA 8237 (adres i licznik przez flip-flop) i wykonuje transfery: auto-init, maskę, TC i kierunek adresu.</summary>
public sealed class Dma8237Demo : ChipDemo
{
    private const int CyclesPerTransfer = 4;
    private Dma8237 _dma = new();
    private int _channel;
    private long _cycleRemainder;

    public override string Id => "dma8237.transfers";
    public override string Chip => "DMA 8237";
    public override string Group => "IBM PC";
    public override string Title => "DMA 8237 — kanały i transfery";
    public override string Description => "Sprawdza rejestry adresu/licznika, strony pamięci, kanały 8/16-bit oraz transfery demand/single/block, auto-init, maskę, TC i priorytety.";
    public override long ClockHz => 4_772_727;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("channel", "Kanał", DemoParameterKind.Choice, 2, 0, 3, Choices: [new(0, "0"), new(1, "1"), new(2, "2"), new(3, "3")]),
        new("address", "Adres startowy", DemoParameterKind.Number, 0x1000, 0, 65535),
        new("count", "Licznik (N-1)", DemoParameterKind.Number, 3, 0, 65535),
        new("transferMode", "Tryb transferu", DemoParameterKind.Choice, 1, 0, 2, Choices: [new(0, "Demand"), new(1, "Single"), new(2, "Block")]),
        new("autoInit", "Auto-init", DemoParameterKind.Toggle, 0),
        new("decrement", "Adres malejący", DemoParameterKind.Toggle, 0),
        new("mask", "Maska kanału", DemoParameterKind.Toggle, 0)
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("program", "Programowanie kanału (flip-flop)", "Adres i licznik zapisywane po dwa bajty przez wspólny flip-flop; odczyt wraca to samo, adres zawija się w 16 bitach.",
            new Dictionary<string, double> { ["channel"] = 2, ["address"] = 0x1000, ["count"] = 3, ["transferMode"] = 1, ["autoInit"] = 0, ["decrement"] = 0, ["mask"] = 0 }, ["channel", "address", "count"]),
        new("single", "Transfer do TC (single)", "Licznik N−1 daje TC po N+1 transferach; po TC licznik zawija się, kanał maskuje się, a bit TC w statusie kasuje się odczytem.",
            new Dictionary<string, double> { ["channel"] = 1, ["address"] = 0x2000, ["count"] = 4, ["transferMode"] = 1, ["autoInit"] = 0, ["decrement"] = 0, ["mask"] = 0 }, ["channel", "address", "count"]),
        new("autoinit", "Auto-init", "Po TC adres i licznik wracają do wartości bazowych, a kanał dalej przesyła.",
            new Dictionary<string, double> { ["channel"] = 2, ["address"] = 0x1000, ["count"] = 2, ["transferMode"] = 1, ["autoInit"] = 1, ["decrement"] = 0, ["mask"] = 0 }, ["channel", "address", "count", "autoInit"]),
        new("mask", "Maska i master clear", "Maska pojedynczego kanału i wszystkich naraz (0x0F, 0x0E) blokuje transfer bez zmiany adresu; master clear zeruje flip-flop i maskuje kanały.",
            new Dictionary<string, double> { ["channel"] = 0, ["address"] = 0x2000, ["count"] = 9, ["transferMode"] = 1, ["autoInit"] = 0, ["decrement"] = 0, ["mask"] = 0 }, ["channel", "address", "count", "mask"]),
        new("modes", "Tryby: demand/single/block i kierunek", "Bit 5 wybiera kierunek adresu; demand zatrzymuje się bez DREQ, single kończy cykl, block działa do TC; verify przesuwa adres. Żądania DREQ podaje skrypt testu (druga strona łącza), nie urządzenie.",
            new Dictionary<string, double> { ["channel"] = 1, ["address"] = 0x4000, ["count"] = 2, ["transferMode"] = 0, ["autoInit"] = 0, ["decrement"] = 0, ["mask"] = 0 }, ["channel", "transferMode", "decrement"]),
        new("pages", "Rejestry strony (8/16-bit)", "Adres fizyczny kanału 2 (8-bit) i kanału 5 (16-bit AT) składa się ze strony i adresu.",
            new Dictionary<string, double> { ["channel"] = 2, ["address"] = 0x3456, ["count"] = 0, ["transferMode"] = 1, ["autoInit"] = 0, ["decrement"] = 0, ["mask"] = 0 }, ["channel", "address"]),
    ];

    protected override void OnReset()
    {
        _dma = new Dma8237();
        _cycleRemainder = 0;
        Configure();
    }

    protected override void OnStep(long cycles)
    {
        var total = _cycleRemainder + cycles;
        var transfers = total / CyclesPerTransfer;
        _cycleRemainder = total % CyclesPerTransfer;
        for (long i = 0; i < transfers; i++)
        {
            if (_dma.TryNextAddress(_channel, out var address, out var terminalCount) && terminalCount)
                Record("TC", $"TC kanał {_channel}, ostatni adres {address:X4}");
        }
    }

    protected override void OnParameterChanged(string key, double value) => Configure();

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "program" => ProgramChecks(cancellationToken),
        "single" => SingleChecks(cancellationToken),
        "autoinit" => AutoInitChecks(cancellationToken),
        "mask" => MaskChecks(cancellationToken),
        "modes" => ModesChecks(cancellationToken),
        "pages" => PagesChecks(cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> ProgramChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var flip = new Dma8237();
        flip.Out(0x0C, 0); flip.Out(4, 0x34); flip.Out(4, 0x12);
        var lsb = flip.In(4);
        var msb = flip.In(4);
        yield return DemoCheck.True("Flip-flop: zapis i odczyt LSB→MSB", lsb == 0x34 && msb == 0x12, "LSB=0x34, MSB=0x12", $"LSB=0x{lsb:X2}, MSB=0x{msb:X2}");

        var readBack = ReadWord(flip, 4);
        yield return DemoCheck.Equal("Adres kanału 2 odczytany wstecz", "0x1234", $"0x{readBack:X4}");

        var shared = new Dma8237();
        shared.Out(0x0C, 0); shared.Out(0, 0x34); shared.Out(3, 0x12);
        var sharedCount = ReadWord(shared, 3);
        yield return DemoCheck.Equal("Flip-flop wspólny dla adresów i liczników", "0x1200", $"0x{sharedCount:X4}");

        var wrap = new Dma8237();
        Program(wrap, 0, 0xFFFF, 3);
        wrap.TryNextAddress(0, out var wrap1, out _);
        wrap.TryNextAddress(0, out var wrap2, out _);
        yield return DemoCheck.True("Adres zawija się w 16 bitach", wrap1 == 0xFFFF && wrap2 == 0x0000, "FFFF→0000", $"{wrap1:X4}→{wrap2:X4}");
    }

    private static IEnumerable<DemoCheck> SingleChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var counted = new Dma8237();
        Program(counted, 1, 0x2000, 4);
        var tcAt = 0;
        for (var i = 1; i <= 10 && tcAt == 0; i++)
        {
            counted.TryNextAddress(1, out _, out var terminal);
            if (terminal) tcAt = i;
        }
        yield return DemoCheck.Equal("Licznik N-1: TC po N+1 transferach", 5, tcAt);

        var wrapped = ReadWord(counted, 3);
        yield return DemoCheck.Equal("Licznik po TC zawija się do 0xFFFF", "0xFFFF", $"0x{wrapped:X4}");

        var maskedAfterTc = !counted.TryNextAddress(1, out _, out _);
        yield return DemoCheck.True("Bez auto-init TC maskuje kanał", maskedAfterTc, "kolejny transfer odrzucony", maskedAfterTc ? "odrzucony" : "wykonany");

        var status = new Dma8237();
        Program(status, 1, 0x0000, 0);
        status.TryNextAddress(1, out _, out _);
        var firstStatus = status.In(8);
        var secondStatus = status.In(8);
        yield return DemoCheck.True("Status: bit TC kasowany odczytem", firstStatus == 0x02 && secondStatus == 0x00, "0x02, potem 0x00", $"0x{firstStatus:X2}, potem 0x{secondStatus:X2}");
    }

    private static IEnumerable<DemoCheck> AutoInitChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var auto = new Dma8237();
        Program(auto, 2, 0x1000, 2, autoInit: true);
        var terminals = new List<bool>();
        for (var i = 0; i < 3; i++)
        {
            auto.TryNextAddress(2, out _, out var terminal);
            terminals.Add(terminal);
        }
        var reloadAddress = ReadWord(auto, 4);
        var reloadCount = ReadWord(auto, 5);
        yield return DemoCheck.True("Auto-init: po TC adres i licznik wracają do bazy", terminals.SequenceEqual([false, false, true]) && reloadAddress == 0x1000 && reloadCount == 0x0002, "TC na 3. transferze, adres 0x1000, licznik 0x0002", $"TC={string.Concat(terminals.Select(static t => t ? "1" : "0"))}, adres 0x{reloadAddress:X4}, licznik 0x{reloadCount:X4}");

        var keepsGoing = auto.TryNextAddress(2, out var nextAddress, out _);
        yield return DemoCheck.True("Auto-init nie maskuje kanału po TC", keepsGoing && nextAddress == 0x1000, "transfer dalej z adresu 0x1000", $"transfer={keepsGoing}, adres 0x{nextAddress:X4}");
    }

    private static IEnumerable<DemoCheck> MaskChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var masked = new Dma8237();
        Program(masked, 0, 0x2000, 9);
        masked.Out(0x0A, 0x04);
        var blocked = !masked.TryNextAddress(0, out _, out _);
        var unchanged = ReadWord(masked, 0) == 0x2000;
        masked.Out(0x0A, 0x00);
        var resumed = masked.TryNextAddress(0, out var resumedAddress, out _) && resumedAddress == 0x2000;
        yield return DemoCheck.True("Maska kanału blokuje transfer bez zmiany adresu", blocked && unchanged && resumed, "zablokowany, adres 0x2000, po odmaskowaniu 0x2000", $"blokada={blocked}, adres={unchanged}, wznowienie={resumed}");

        var all = new Dma8237();
        Program(all, 1, 0x2000, 9);
        all.Out(0x0F, 0x0F);
        var allMasked = Enumerable.Range(0, 4).All(channel => !all.TryNextAddress(channel, out _, out _));
        all.Out(0x0E, 0x00);
        var allOpen = all.TryNextAddress(1, out _, out _);
        yield return DemoCheck.True("Rozkazy 0x0F i 0x0E: maska wszystkich kanałów", allMasked && allOpen, "0x0F maskuje 0–3, 0x0E zdejmuje maski", $"zamaskowane={allMasked}, po 0x0E={allOpen}");

        var master = new Dma8237();
        master.Out(0x0C, 0); master.Out(4, 0x34);
        master.Out(0x0D, 0);
        master.Out(4, 0x56); master.Out(4, 0x78);
        var masterAddress = ReadWord(master, 4);
        var masterMasked = !master.TryNextAddress(0, out _, out _);
        yield return DemoCheck.True("Master clear: flip-flop wyzerowany, kanały zamaskowane", masterAddress == 0x7856 && masterMasked, "adres 0x7856, kanały zamaskowane", $"adres 0x{masterAddress:X4}, zamaskowane={masterMasked}");
    }

    private static IEnumerable<DemoCheck> ModesChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var up = new Dma8237();
        Program(up, 3, 0x0100, 5);
        up.TryNextAddress(3, out var up1, out _);
        up.TryNextAddress(3, out var up2, out _);
        var down = new Dma8237();
        Program(down, 3, 0x0100, 5, decrement: true);
        down.TryNextAddress(3, out var down1, out _);
        down.TryNextAddress(3, out var down2, out _);
        yield return DemoCheck.True("Bit 5 trybu: kierunek adresu", up1 == 0x0100 && up2 == 0x0101 && down1 == 0x0100 && down2 == 0x00FF, "w górę 0100→0101, w dół 0100→00FF", $"w górę {up1:X4}→{up2:X4}, w dół {down1:X4}→{down2:X4}");

        var verify = new Dma8237();
        Program(verify, 0, 0x2000, 4, transferType: 0x00);
        verify.RequestVerifyTransfer(0);
        var verifyAddress = ReadWord(verify, 0);
        var verifyCount = ReadWord(verify, 1);
        yield return DemoCheck.True("Transfer verify przesuwa adres i zmniejsza licznik", verifyAddress == 0x2001 && verifyCount == 0x0003, "adres 0x2001, licznik 0x0003", $"adres 0x{verifyAddress:X4}, licznik 0x{verifyCount:X4}");

        var requests = new Dma8237();
        requests.Out(0x09, 0x04 | 2);
        var requestStatus = requests.In(8);
        yield return DemoCheck.Equal("Status: bity 4–7 pokazują żądania DREQ", "0x40", $"0x{requestStatus:X2}");

        var demand = new Dma8237();
        Program(demand, 1, 0x4000, 2, transferMode: 0);
        demand.SetDreq(1, true);
        var demandContinues = demand.TryNextTransfer(1, out _, out _) && demand.TryNextTransfer(1, out _, out _);
        demand.SetDreq(1, false);
        var demandStops = !demand.TryNextTransfer(1, out _, out _);
        var single = new Dma8237();
        Program(single, 1, 0x5000, 2, transferMode: 1);
        single.SetDreq(1, true);
        var singleEnds = single.TryNextTransfer(1, out _, out _) && !single.TryNextTransfer(1, out _, out _);
        var block = new Dma8237();
        Program(block, 1, 0x6000, 2, transferMode: 2);
        block.SetDreq(1, true);
        var blockStarts = block.TryNextTransfer(1, out _, out _);
        block.SetDreq(1, false);
        var blockContinues = block.TryNextTransfer(1, out _, out _) && block.TryNextTransfer(1, out _, out _);
        yield return DemoCheck.True("Tryby: demand zatrzymuje się bez DREQ, single kończy cykl, block działa do TC", demandContinues && demandStops && singleEnds && blockStarts && blockContinues, "zgodne ze stanem DREQ i licznikiem", $"demand={demandContinues && demandStops}, single={singleEnds}, block={blockStarts && blockContinues}");
    }

    private static IEnumerable<DemoCheck> PagesChecks(CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var at = new AtDmaController();
        Program(at.Primary, 2, 0x3456, 0, transferMode: 1);
        at.Out(0x81, 0x12);
        at.SetDreq(2, true);
        var primaryPageWorks = at.TryNextTransfer(2, out var primaryAddress, out _) && primaryAddress == 0x123456;
        at.Out(0xD8, 0);
        at.Out(0xC4, 0x34); at.Out(0xC4, 0x12);
        at.Out(0xC6, 0); at.Out(0xC6, 0);
        at.Out(0xD6, 0x41); at.Out(0xD4, 1);
        at.Out(0x8B, 0x34); at.SetDreq(5, true);
        var secondaryPageWorks = at.TryNextTransfer(5, out var secondaryAddress, out _) && secondaryAddress == 0x342468;
        yield return DemoCheck.True("Rejestry strony: DMA 8-bit i 16-bit tworzą adresy fizyczne", primaryPageWorks && secondaryPageWorks, "kanał 2=123456h, kanał 5=342468h", $"kanał 2={primaryAddress:X6}, kanał 5={secondaryAddress:X6}");
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var address = ReadWord(_dma, (ushort)(_channel * 2));
        var count = ReadWord(_dma, (ushort)(_channel * 2 + 1));
        return [new($"ADR{_channel}", _channel * 2, (byte)address, $"0x{address:X4}"), new($"CNT{_channel}", _channel * 2 + 1, (byte)count, $"{count}")];
    }

    private void Configure()
    {
        var values = Values;
        _channel = (int)values["channel"];
        _cycleRemainder = 0;
        Program(_dma, _channel, (ushort)values["address"], (ushort)values["count"], autoInit: values["autoInit"] != 0, decrement: values["decrement"] != 0, masked: values["mask"] != 0, transferMode: (int)values["transferMode"]);
    }

    /// <summary>Programuje kanał: adres i licznik przez flip-flop, tryb, maska. Licznik podaje się jako N-1.</summary>
    private static void Program(Dma8237 dma, int channel, ushort address, ushort count, byte transferType = 0x08, bool autoInit = false, bool decrement = false, bool masked = false, int transferMode = 1)
    {
        var port = (ushort)(channel * 2);
        dma.Out(0x0C, 0);
        dma.Out(port, (byte)address); dma.Out(port, (byte)(address >> 8));
        dma.Out((ushort)(port + 1), (byte)count); dma.Out((ushort)(port + 1), (byte)(count >> 8));
        var mode = channel | (transferMode << 6) | transferType | (autoInit ? 0x10 : 0) | (decrement ? 0x20 : 0);
        dma.Out(0x0B, (byte)mode);
        dma.Out(0x0A, (byte)(masked ? 0x04 | channel : channel));
    }

    /// <summary>Odczyt 16-bitowego rejestru bez skutków ubocznych: flip-flop wyzerowany przed każdym odczytem.</summary>
    private static ushort ReadWord(Dma8237 dma, ushort port)
    {
        dma.Out(0x0C, 0);
        var low = dma.In(port);
        var high = dma.In(port);
        return (ushort)(low | (high << 8));
    }
}
