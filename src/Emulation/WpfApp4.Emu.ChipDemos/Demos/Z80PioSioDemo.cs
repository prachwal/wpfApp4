using WpfApp4.Emu.Devices.Z80Pio;
using WpfApp4.Emu.Devices.Z80Sio;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// Z80 PIO i Z80 SIO z Kaypro na prawdziwych klasach <see cref="Z80Pio"/> i <see cref="Z80Sio"/> (Zilog UM0081 i podręcznik Z80 SIO).
/// PIO: tryby 0–3, zatrzask wejścia na STROBE, maska I/O i warunki przerwania trybu bitowego, wektory i priorytet A nad B.
/// SIO: bufor nadawczy bramkowany WR5, trzybajtowa kolejka odbiorcza z przepełnieniem, tryby przerwania odbioru, przerwanie nadawania i RR2.
/// Model jest uproszczony i demo to mówi: brak zegara bitowego i ramek (flagi FE, PE, break), linie RDY/STROBE portu B w trybie 2, DCD/CTS w RR0
/// i polecenie channel reset w WR0 (kod 011).
/// </summary>
public sealed class Z80PioSioDemo : ChipDemo
{
    private static readonly string[] ModeNames = ["0 wyjście", "1 wejście", "2 dwukierunkowy", "3 bitowy"];

    private Rig _rig = new();

    public override string Id => "kaypro.z80piosio";
    public override string Chip => "Z80 PIO / SIO";
    public override string Group => "Kaypro";
    public override string Title => "Z80 PIO i SIO — tryby portów, przerwania i kanały szeregowe";
    public override string Description => "Dwa układy Zilog z Kaypro: równoległy PIO (tryby 0–3, STROBE, maski i przerwania bitowe, wektory) i szeregowy SIO (WR/RR, kolejka odbiorcza, przerwania odbioru i nadawania, RR2). Skrypt sprawdza zachowanie z kart katalogowych; zegara bitowego, ramek i linii modemowych model nie ma.";
    public override long ClockHz => 2_500_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("port", "Port PIO / kanał SIO", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, "A"), new(1, "B")]),
        new("mode", "Tryb PIO", DemoParameterKind.Choice, 3, 0, 3, Choices: ModeNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("iomask", "Maska I/O (1 = wejście)", DemoParameterKind.Number, 0x0F, 0, 255),
        new("intmask", "Maska przerwań (1 = pomijany)", DemoParameterKind.Number, 0xFE, 0, 255),
        new("activehigh", "Przerwanie przy stanie wysokim", DemoParameterKind.Toggle, 1),
        new("andmode", "Warunek AND (zamiast OR)", DemoParameterKind.Toggle, 0),
        new("inten", "Przerwania PIO włączone", DemoParameterKind.Toggle, 1),
        new("vector", "Wektor przerwania", DemoParameterKind.Number, 0x20, 0, 254, 2),
        new("data", "Bajt", DemoParameterKind.Number, 0xA5, 0, 255),
        new("program", "PIO: zaprogramuj port", DemoParameterKind.Action, 0),
        new("pioout", "PIO: zapis portu", DemoParameterKind.Action, 0),
        new("pioin", "PIO: ustaw linie wejściowe", DemoParameterKind.Action, 0),
        new("strobe", "PIO: impuls STROBE", DemoParameterKind.Action, 0),
        new("ack", "PIO: potwierdzenie przerwania", DemoParameterKind.Action, 0),
        new("rxmode", "SIO: przerwanie odbioru", DemoParameterKind.Choice, 0, 0, 2, Choices: [new(0, "wyłączone"), new(1, "tylko pierwszy znak"), new(2, "każdy znak")]),
        new("txint", "SIO: przerwanie nadawania", DemoParameterKind.Toggle, 0),
        new("txenable", "SIO: nadajnik włączony (WR5 bit 3)", DemoParameterKind.Toggle, 1),
        new("sioreceive", "SIO: znak z linii", DemoParameterKind.Action, 0),
        new("siowrite", "SIO: zapis danych", DemoParameterKind.Action, 0),
        new("sioread", "SIO: odczyt danych", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("pio-modes", "PIO: tryby 0, 1 i 2", "Wyjście z odczytem zwrotnym, wejście z zatrzaskiem na STROBE i przerwaniem, tryb 2 tylko na porcie A i bez słowa maski.",
            ParameterKeys: ["port", "mode", "vector", "inten", "data", "program", "pioout", "pioin", "strobe", "ack"]),
        new("pio-bit", "PIO: tryb 3 i przerwania bitowe", "Maska I/O dzieli port na wejścia i wyjścia, maska przerwań wybiera linie, warunki OR/AND i polaryzacja, zbocze zamiast poziomu, priorytet A nad B i słowo wyłączenia przerwań.",
            ParameterKeys: ["port", "iomask", "intmask", "activehigh", "andmode", "inten", "vector", "data", "program", "pioout", "pioin", "ack"]),
        new("sio-async", "SIO: nadajnik i odbiornik", "Nadajnik czeka na WR5 bit 3, RR0 pokazuje znak i pusty bufor, kolejka odbiorcza mieści trzy znaki, czwarty to przepełnienie (RR1) kasowane poleceniem error reset.",
            ParameterKeys: ["port", "txenable", "data", "sioreceive", "siowrite", "sioread"]),
        new("sio-int", "SIO: przerwania i RR2", "Odbiór: tylko pierwszy znak albo każdy, ponowne uzbrojenie poleceniem 100; nadawanie: przerwanie po opróżnieniu bufora, kasowane poleceniem 101; RR2 kanału B niesie priorytet warunku w bitach 3..1 wektora.",
            ParameterKeys: ["port", "rxmode", "txint", "txenable", "data", "sioreceive", "siowrite", "sioread"]),
    ];

    protected override void OnReset()
    {
        _rig = new Rig();
        _rig.Pio.PortAOutput += value => Record("PIO", $"wyjście A = {value:X2}");
        _rig.Pio.PortBOutput += value => Record("PIO", $"wyjście B = {value:X2}");
        _rig.Sio.TransmitA += value => Record("SIO", $"kanał A nadał {value:X2}");
        _rig.Sio.TransmitB += value => Record("SIO", $"kanał B nadał {value:X2}");
        Configure();
    }

    protected override void OnStep(long cycles) { /* Z80 PIO i SIO w emulatorze nie mają zegara: stan zmienia się tylko zapisem, odczytem i liniami */ }

    protected override void OnParameterChanged(string key, double value)
    {
        var port = (int)Values["port"];
        var data = (byte)(int)Values["data"];
        switch (key)
        {
            case "program" when value != 0:
                Program(_rig.Pio, port, (int)Values["mode"], (byte)(int)Values["iomask"], (byte)(int)Values["intmask"], Values["activehigh"] != 0, Values["andmode"] != 0, Values["inten"] != 0, (byte)(int)Values["vector"]);
                Record("PIO", $"port {(port == 0 ? 'A' : 'B')}: tryb {ModeNames[(int)Values["mode"]]}, wektor {(int)Values["vector"]:X2}");
                break;
            case "pioout" when value != 0:
                _rig.Pio.Out((ushort)port, data);
                Record("PIO", $"zapis portu {(port == 0 ? 'A' : 'B')}: {data:X2}");
                break;
            case "pioin" when value != 0:
                if (port == 0) _rig.Pio.PortAInput = data; else _rig.Pio.PortBInput = data;
                Record("PIO", $"linie wejściowe {(port == 0 ? 'A' : 'B')} = {data:X2}");
                break;
            case "strobe" when value != 0:
                _rig.Pio.SetStrobe(port, false);
                _rig.Pio.SetStrobe(port, true);
                Record("PIO", $"STROBE {(port == 0 ? 'A' : 'B')}");
                break;
            case "ack" when value != 0:
                Record("PIO", _rig.Pio.TryAcknowledgeInterrupt(out var vector) ? $"INTA: wektor {vector:X2}" : "brak przerwania");
                break;
            case "rxmode" or "txint" or "txenable":
                Configure();
                break;
            case "sioreceive" when value != 0:
                Record("SIO", _rig.Sio.TryReceive(port, data) ? $"kanał {(port == 0 ? 'A' : 'B')} odebrał {data:X2}" : $"kanał {(port == 0 ? 'A' : 'B')}: przepełnienie, znak {data:X2} utracony");
                break;
            case "siowrite" when value != 0:
                _rig.Sio.Out((ushort)port, data);
                Record("SIO", $"zapis danych {(port == 0 ? 'A' : 'B')}: {data:X2}");
                break;
            case "sioread" when value != 0:
                Record("SIO", $"odczyt danych {(port == 0 ? 'A' : 'B')}: {_rig.Sio.In((ushort)port):X2}");
                break;
        }
    }

    private void Configure()
    {
        var values = Values;
        var channel = (int)values["port"];
        var control = (ushort)(2 + channel);
        _rig.Sio.Out(control, 0x01);
        _rig.Sio.Out(control, (byte)(((int)values["rxmode"] == 1 ? 0x08 : (int)values["rxmode"] == 2 ? 0x10 : 0) | (values["txint"] != 0 ? 0x02 : 0)));
        _rig.Sio.Out(control, 0x05);
        _rig.Sio.Out(control, (byte)(values["txenable"] != 0 ? 0x08 : 0));
    }

    private static void Program(Z80Pio pio, int port, int mode, byte ioMask, byte intMask, bool activeHigh, bool andMode, bool enable, byte vector)
    {
        var control = (ushort)(2 + port);
        pio.Out(control, (byte)(vector & 0xFE));
        pio.Out(control, (byte)((mode << 6) | 0x0F));
        if (mode == 3) pio.Out(control, ioMask);
        if (mode == 3)
        {
            pio.Out(control, (byte)((enable ? 0x80 : 0) | (andMode ? 0x40 : 0) | (activeHigh ? 0x20 : 0) | 0x17));
            pio.Out(control, intMask);
        }
        else
        {
            pio.Out(control, (byte)((enable ? 0x80 : 0) | 0x03));
        }
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "pio-modes" => PioModeChecks(),
        "pio-bit" => PioBitChecks(),
        "sio-async" => SioAsyncChecks(),
        "sio-int" => SioInterruptChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> PioModeChecks()
    {
        var pio = new Z80Pio();
        var out0 = new List<byte>();
        pio.PortAOutput += out0.Add;
        yield return DemoCheck.Equal("Po resecie port A jest w trybie 1 (wejście)", 1, pio.CaptureState().Modes[0]);
        pio.Out(0, 0x11);
        yield return DemoCheck.True("W trybie wejścia zapis danych jest ignorowany", out0.Count == 0, "brak zdarzenia wyjścia", $"{out0.Count} zdarzeń");

        pio.Out(2, 0x0F);
        pio.Out(0, 0xA5);
        yield return DemoCheck.Equal("Tryb 0: słowo trybu wystawia rejestr wyjściowy (00), zapis trafia na wyjście", "00 A5", string.Join(' ', out0.Select(static b => $"{b:X2}")));
        yield return DemoCheck.Equal("Tryb 0: odczyt zwraca rejestr wyjściowy", (byte)0xA5, pio.In(0));

        pio.Out(2, 0x4F);
        pio.PortAInput = 0x3C;
        yield return DemoCheck.Equal("Tryb 1: odczyt przy nieaktywnym STROBE pobiera stan linii", (byte)0x3C, pio.In(0));
        pio.SetStrobe(0, true);
        pio.PortAInput = 0x99;
        yield return DemoCheck.Equal("Tryb 1: STROBE zatrzaskuje linie, późniejsza zmiana ich nie rusza", (byte)0x3C, pio.In(0));

        pio.SetStrobe(0, false);
        pio.Out(2, 0x20);
        pio.Out(2, 0x83);
        yield return DemoCheck.True("Tryb 1: bez zbocza STROBE nie ma przerwania", !pio.InterruptRequested, "INT = 0", $"INT = {pio.InterruptRequested}");
        pio.SetStrobe(0, true);
        pio.SetStrobe(0, false);
        yield return DemoCheck.True("Tryb 1: zwolnienie STROBE zgłasza INT", pio.InterruptRequested, "INT = 1", $"INT = {pio.InterruptRequested}");
        var acknowledged = pio.TryAcknowledgeInterrupt(out var vector);
        yield return DemoCheck.True("INTA zwraca wektor z rejestru portu i zdejmuje żądanie", acknowledged && vector == 0x20 && !pio.InterruptRequested, "wektor 20, INT = 0", $"{vector:X2}, INT = {pio.InterruptRequested}");

        var fresh = new Z80Pio();
        fresh.Out(2, 0x8F);
        fresh.Out(2, 0xA0);
        yield return DemoCheck.Equal("Tryb 2 (UM0081): po słowie trybu następny bajt to wektor, nie maska I/O", (byte)0xA0, fresh.InterruptVector);
        var outB = new List<byte>();
        fresh.PortBOutput += outB.Add;
        fresh.Out(3, 0x0F);
        fresh.Out(3, 0x8F);
        fresh.Out(1, 0x55);
        yield return DemoCheck.True("Tryb 2 istnieje tylko na porcie A: słowo na porcie B jest ignorowane", outB.SequenceEqual(new byte[] { 0, 0x55 }), "00 55 (tryb 0 bez zmian)", string.Join(' ', outB.Select(static b => $"{b:X2}")));
    }

    private static IEnumerable<DemoCheck> PioBitChecks()
    {
        var pio = new Z80Pio();
        var outA = new List<byte>();
        pio.PortAOutput += outA.Add;
        pio.Out(2, 0xCF);
        pio.Out(2, 0x0F);
        pio.Out(0, 0xF0);
        pio.PortAInput = 0x05;
        yield return DemoCheck.Equal("Tryb 3: wyjście tylko na liniach z zerem w masce I/O", "F0", outA.Count == 0 ? "" : $"{outA[^1]:X2}");
        yield return DemoCheck.Equal("Tryb 3: odczyt miesza wejścia (maska = 1) i rejestr wyjściowy", (byte)0xF5, pio.In(0));

        var edge = new Z80Pio();
        edge.Out(2, 0xCF); edge.Out(2, 0xFF);
        edge.Out(2, 0x40); // wektor
        edge.Out(2, 0xB7); edge.Out(2, 0xFE); // włączone, OR, stan wysoki, maska: tylko bit 0
        edge.PortAInput = 0x02;
        yield return DemoCheck.True("Linia spoza maski (bit 1) nie wywołuje przerwania", !edge.InterruptRequested, "INT = 0", $"INT = {edge.InterruptRequested}");
        edge.PortAInput = 0x03;
        yield return DemoCheck.True("Bit 0 w stanie wysokim wywołuje przerwanie", edge.InterruptRequested, "INT = 1", $"INT = {edge.InterruptRequested}");
        edge.TryAcknowledgeInterrupt(out _);
        edge.PortAInput = 0x03;
        yield return DemoCheck.True("Utrzymanie linii nie powtarza przerwania (zbocze, nie poziom)", !edge.InterruptRequested, "INT = 0", $"INT = {edge.InterruptRequested}");
        edge.PortAInput = 0x00;
        edge.PortAInput = 0x01;
        yield return DemoCheck.True("Opadnięcie i ponowny wzrost linii daje nowe przerwanie", edge.InterruptRequested, "INT = 1", $"INT = {edge.InterruptRequested}");

        var and = new Z80Pio();
        and.Out(2, 0xCF); and.Out(2, 0xFF);
        and.Out(2, 0xF7); and.Out(2, 0xFC); // AND, stan wysoki, bity 0 i 1
        and.PortAInput = 0x01;
        yield return DemoCheck.True("Warunek AND: jedna z dwóch linii nie wystarcza", !and.InterruptRequested, "INT = 0", $"INT = {and.InterruptRequested}");
        and.PortAInput = 0x03;
        yield return DemoCheck.True("Warunek AND: obie linie dają przerwanie", and.InterruptRequested, "INT = 1", $"INT = {and.InterruptRequested}");

        var low = new Z80Pio();
        low.PortAInput = 0x01;
        low.Out(2, 0xCF); low.Out(2, 0xFF);
        low.Out(2, 0x97); low.Out(2, 0xFE); // OR, stan niski
        yield return DemoCheck.True("Polaryzacja niska: linia w stanie wysokim nie przerywa", !low.InterruptRequested, "INT = 0", $"INT = {low.InterruptRequested}");
        low.PortAInput = 0x00;
        yield return DemoCheck.True("Polaryzacja niska: opadnięcie linii przerywa", low.InterruptRequested, "INT = 1", $"INT = {low.InterruptRequested}");

        var disabled = new Z80Pio();
        disabled.Out(2, 0xCF); disabled.Out(2, 0xFF);
        disabled.Out(2, 0xB7); disabled.Out(2, 0xFE);
        disabled.Out(2, 0x03);
        disabled.Out(2, 0x83);
        yield return DemoCheck.True("Słowo wyłączenia (xxxx0011) zmienia tylko bit 7: polaryzacja zostaje wysoka", !disabled.InterruptRequested, "INT = 0 po ponownym włączeniu", $"INT = {disabled.InterruptRequested}");
        disabled.PortAInput = 0x01;
        yield return DemoCheck.True("… a wzrost linii nadal przerywa", disabled.InterruptRequested, "INT = 1", $"INT = {disabled.InterruptRequested}");

        var daisy = new Z80Pio();
        foreach (var port in new ushort[] { 2, 3 })
        {
            daisy.Out(port, (byte)(port == 2 ? 0x10 : 0x30));
            daisy.Out(port, 0xCF); daisy.Out(port, 0xFF);
            daisy.Out(port, 0xB7); daisy.Out(port, 0xFE);
        }
        daisy.PortBInput = 0x01;
        daisy.PortAInput = 0x01;
        daisy.TryAcknowledgeInterrupt(out var first);
        daisy.TryAcknowledgeInterrupt(out var second);
        yield return DemoCheck.True("Łańcuch priorytetów: port A przed portem B", first == 0x10 && second == 0x30, "10, potem 30", $"{first:X2}, {second:X2}");

        var masked = new Z80Pio();
        masked.Out(2, 0xCF); masked.Out(2, 0xFF);
        masked.Out(2, 0xB7); masked.Out(2, 0xFF);
        masked.PortAInput = 0xFF;
        yield return DemoCheck.True("Maska 0xFF wyklucza wszystkie linie: brak przerwań", !masked.InterruptRequested, "INT = 0", $"INT = {masked.InterruptRequested}");
    }

    private static IEnumerable<DemoCheck> SioAsyncChecks()
    {
        var sio = new Z80Sio();
        var sent = new List<byte>();
        sio.TransmitA += sent.Add;
        yield return DemoCheck.Equal("Po resecie RR0 kanału A: bufor nadawczy pusty", (byte)0x04, ReadRr(sio, 0, 0));
        sio.Out(0, 0x42);
        yield return DemoCheck.True("Nadajnik wyłączony (WR5 bit 3 = 0): znak czeka w buforze", sent.Count == 0 && (ReadRr(sio, 0, 0) & 0x04) == 0, "brak nadania, RR0 bit 2 = 0", $"{sent.Count} znaków, RR0 = {ReadRr(sio, 0, 0):X2}");
        sio.Out(2, 0x05); sio.Out(2, 0x08);
        yield return DemoCheck.True("Włączenie nadajnika wypycha znak i opróżnia bufor", sent.SequenceEqual(new byte[] { 0x42 }) && (ReadRr(sio, 0, 0) & 0x04) != 0, "42, RR0 bit 2 = 1", $"{string.Join(' ', sent.Select(static b => $"{b:X2}"))}, RR0 = {ReadRr(sio, 0, 0):X2}");

        sio.TryReceive(0, 0x41);
        yield return DemoCheck.Equal("Odebrany znak: RR0 bit 0", (byte)0x01, (byte)(ReadRr(sio, 0, 0) & 0x01));
        yield return DemoCheck.Equal("Kanał B nie widzi znaku z kanału A", (byte)0, (byte)(ReadRr(sio, 1, 0) & 0x01));
        yield return DemoCheck.Equal("Odczyt danych zwraca znak", (byte)0x41, sio.In(0));
        yield return DemoCheck.Equal("Po odczycie RR0 bit 0 = 0", (byte)0, (byte)(ReadRr(sio, 0, 0) & 0x01));
        yield return DemoCheck.Equal("Odczyt z pustej kolejki zwraca 0", (byte)0, sio.In(0));

        var overrun = new Z80Sio();
        var accepted = Enumerable.Range(1, 4).Select(i => overrun.TryReceive(0, (byte)i)).ToArray();
        yield return DemoCheck.True("Kolejka odbiorcza mieści trzy znaki, czwarty to przepełnienie", accepted.SequenceEqual(new[] { true, true, true, false }), "true true true false", string.Join(' ', accepted));
        yield return DemoCheck.Equal("RR1 bit 5 = przepełnienie odbioru", (byte)0x20, (byte)(ReadRr(overrun, 0, 1) & 0x20));
        overrun.Out(2, 0x30);
        yield return DemoCheck.Equal("Polecenie error reset (WR0 = 110) kasuje przepełnienie", (byte)0, (byte)(ReadRr(overrun, 0, 1) & 0x20));
        yield return DemoCheck.Equal("Trzy znaki w kolejce zachowane w kolejności", "01 02 03", $"{overrun.In(0):X2} {overrun.In(0):X2} {overrun.In(0):X2}");

        var pointer = new Z80Sio();
        pointer.Out(2, 0x01);
        var rr1 = pointer.In(2);
        var rr0 = pointer.In(2);
        yield return DemoCheck.True("Wskaźnik rejestru działa raz: po odczycie RR1 następny odczyt to znów RR0", rr1 == 0x01 && rr0 == 0x04, "RR1 = 01, RR0 = 04", $"RR1 = {rr1:X2}, RR0 = {rr0:X2}");
    }

    private static IEnumerable<DemoCheck> SioInterruptChecks()
    {
        var first = new Z80Sio();
        first.Out(2, 0x01); first.Out(2, 0x08);
        first.TryReceive(0, 0x01);
        yield return DemoCheck.True("Tryb „pierwszy znak”: pierwszy znak zgłasza przerwanie (RR0 bit 1)", first.InterruptRequested && (ReadRr(first, 0, 0) & 0x02) != 0, "INT = 1", $"INT = {first.InterruptRequested}");
        first.In(0);
        yield return DemoCheck.True("Odczyt znaku zdejmuje przerwanie", !first.InterruptRequested, "INT = 0", $"INT = {first.InterruptRequested}");
        first.TryReceive(0, 0x02);
        yield return DemoCheck.True("Kolejny znak bez uzbrojenia nie przerywa", !first.InterruptRequested, "INT = 0", $"INT = {first.InterruptRequested}");
        first.In(0);
        first.Out(2, 0x20);
        first.TryReceive(0, 0x03);
        yield return DemoCheck.True("Polecenie „enable int on next char” (WR0 = 100) uzbraja kolejny znak", first.InterruptRequested, "INT = 1", $"INT = {first.InterruptRequested}");

        var all = new Z80Sio();
        all.Out(2, 0x01); all.Out(2, 0x10);
        all.TryReceive(0, 0x0A);
        all.TryReceive(0, 0x0B);
        all.In(0);
        yield return DemoCheck.True("Tryb „każdy znak”: przerwanie trwa, póki w kolejce jest znak", all.InterruptRequested, "INT = 1", $"INT = {all.InterruptRequested}");
        all.In(0);
        yield return DemoCheck.True("… i gaśnie po opróżnieniu kolejki", !all.InterruptRequested, "INT = 0", $"INT = {all.InterruptRequested}");

        var tx = new Z80Sio();
        tx.Out(2, 0x01); tx.Out(2, 0x02);
        tx.Out(2, 0x05); tx.Out(2, 0x08);
        tx.Out(0, 0x55);
        yield return DemoCheck.True("Przerwanie nadawania po opróżnieniu bufora (WR1 bit 1)", tx.InterruptRequested, "INT = 1", $"INT = {tx.InterruptRequested}");
        tx.Out(2, 0x28);
        yield return DemoCheck.True("Polecenie „reset Tx int pending” (WR0 = 101) kasuje je", !tx.InterruptRequested, "INT = 0", $"INT = {tx.InterruptRequested}");

        var vector = new Z80Sio();
        vector.Out(3, 0x02); vector.Out(3, 0x10);
        yield return DemoCheck.Equal("RR2 bez „status affects vector” = WR2", (byte)0x10, ReadRr(vector, 1, 2));
        vector.Out(3, 0x01); vector.Out(3, 0x04);
        yield return DemoCheck.Equal("Status w wektorze, nic nie czeka: bity 3..1 = 011", (byte)0x16, ReadRr(vector, 1, 2));
        vector.Out(3, 0x01); vector.Out(3, 0x14);
        vector.TryReceive(1, 0x42);
        yield return DemoCheck.Equal("Znak w kanale B: bity 3..1 = 010", (byte)0x14, ReadRr(vector, 1, 2));
        vector.Out(2, 0x01); vector.Out(2, 0x10);
        vector.TryReceive(0, 0x41);
        yield return DemoCheck.Equal("Znak w kanale A ma pierwszeństwo: bity 3..1 = 110", (byte)0x1C, ReadRr(vector, 1, 2));
    }

    private static byte ReadRr(Z80Sio sio, int channel, int register)
    {
        var control = (ushort)(2 + channel);
        if (register != 0) sio.Out(control, (byte)register);
        return sio.In(control);
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var pio = _rig.Pio.CaptureState();
        var sio = _rig.Sio.CaptureState();
        var views = new List<RegisterView>(20);
        for (var port = 0; port < 2; port++)
        {
            var name = port == 0 ? "A" : "B";
            var mode = pio.Modes[port];
            views.Add(new($"PIO {name} tryb", port * 8, (byte)mode, ModeNames[mode]));
            views.Add(new($"PIO {name} wyjście", port * 8 + 1, pio.Outputs[port]));
            views.Add(new($"PIO {name} wejście", port * 8 + 2, pio.Inputs[port]));
            views.Add(new($"PIO {name} maska I/O", port * 8 + 3, pio.IoSelect[port]));
            views.Add(new($"PIO {name} maska INT", port * 8 + 4, pio.InterruptMask[port]));
            views.Add(new($"PIO {name} sterowanie INT", port * 8 + 5, pio.InterruptControl[port], $"{((pio.InterruptControl[port] & 0x80) != 0 ? "włączone" : "wyłączone")}, {((pio.InterruptControl[port] & 0x40) != 0 ? "AND" : "OR")}, {((pio.InterruptControl[port] & 0x20) != 0 ? "wysoki" : "niski")}"));
            views.Add(new($"PIO {name} wektor", port * 8 + 6, pio.InterruptVectors[port]));
            views.Add(new($"PIO {name} INT oczekuje", port * 8 + 7, (byte)(pio.InterruptPending[port] ? 1 : 0)));
        }

        for (var channel = 0; channel < 2; channel++)
        {
            var name = channel == 0 ? "A" : "B";
            var wr = channel == 0 ? sio.WriteRegistersCh0 : sio.WriteRegistersCh1;
            views.Add(new($"SIO {name} WR1", 0x20 + channel * 8, wr[1], $"RX {((wr[1] & 0x18) == 0x08 ? "pierwszy znak" : (wr[1] & 0x18) == 0x10 ? "każdy znak" : "wył.")}, TX INT {((wr[1] & 2) != 0 ? "tak" : "nie")}"));
            views.Add(new($"SIO {name} WR5", 0x21 + channel * 8, wr[5], (wr[5] & 8) != 0 ? "nadajnik włączony" : "nadajnik wyłączony"));
            views.Add(new($"SIO {name} kolejka RX", 0x22 + channel * 8, (byte)(channel == 0 ? sio.ReceiveCh0.Length : sio.ReceiveCh1.Length), $"{(channel == 0 ? sio.ReceiveCh0.Length : sio.ReceiveCh1.Length)}/{Z80Sio.ReceiveFifoDepth}"));
        }

        views.Add(new("SIO WR2 (wektor)", 0x30, sio.WriteRegistersCh1[2]));
        views.Add(new("SIO RR2 (B)", 0x31, _rig.Sio.ReadVector()));
        return views;
    }

    private sealed class Rig
    {
        public Z80Pio Pio { get; } = new();
        public Z80Sio Sio { get; } = new();
    }
}
