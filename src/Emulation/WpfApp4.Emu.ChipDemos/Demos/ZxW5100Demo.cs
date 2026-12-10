using System.Net;
using System.Net.Sockets;
using WpfApp4.Emu.Machines.ZxSpectrum;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>
/// WIZnet W5100 ze Spectranetu na prawdziwej klasie <see cref="ZxW5100"/> (układ rejestrów: karta katalogowa W5100 i rom/w5100_defs.inc karty):
/// rejestry wspólne (MR, GAR, SUBR, SHAR, SIPR, IR, IMR, RMSR/TMSR), cztery gniazda po 0x100 bajtów od 0x400, bufory 2 KB nadawcze od 0x4000
/// i odbiorcze od 0x6000, polecenia OPEN, CONNECT, SEND, RECV, DISCON i CLOSE oraz przerwania gniazd zbierane w IR.
/// Nic nie wychodzi do sieci: bramka przepuszcza tylko pętlę zwrotną 127.0.0.1, a serwery echo (UDP i TCP) demo uruchamia na niej samo, dopiero gdy są potrzebne.
/// Model jest uproszczony i demo to mówi: LISTEN kończy się przerwaniem TIMEOUT, gniazdo UDP przyjmuje datagramy tylko od adresów, do których coś wysłało,
/// nie ma IPRAW (ping), MACRAW ani PPPoE, rejestry rozmiaru buforów są ignorowane, a adres karty, maska i brama są tylko zapamiętywane.
/// </summary>
public sealed class ZxW5100Demo : ChipDemo, IDisposable
{
    private const int SocketBase = 0x400;
    private const int TxBase = 0x4000;
    private const int RxBase = 0x6000;
    private const byte Tcp = 1, Udp = 2;
    private static readonly string[] TargetNames = ["serwer echo na 127.0.0.1", "8.8.8.8 (zablokowany)", "224.0.0.1 (multicast)", "127.0.0.1 port 0"];

    private Rig _rig = new();
    private readonly byte[] _lastState = new byte[4];
    private readonly byte[] _lastInterrupt = new byte[4];

    public override string Id => "zx.w5100";
    public override string Chip => "W5100 (Spectranet)";
    public override string Group => "Sinclair";
    public override string Title => "W5100 — rejestry, gniazda TCP/UDP i bufory (Spectranet)";
    public override string Description => "Kontroler Ethernetu karty Spectranet: rejestry wspólne, cztery gniazda z buforami 2 KB, polecenia OPEN/CONNECT/SEND/RECV/DISCON/CLOSE i przerwania. Ruch idzie wyłącznie po pętli zwrotnej do serwera echo uruchamianego przez demo; adresy spoza niej bramka odrzuca.";
    public override long ClockHz => 3_500_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events;

    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("socket", "Gniazdo", DemoParameterKind.Choice, 0, 0, 3, Choices: [new(0, "0"), new(1, "1"), new(2, "2"), new(3, "3")]),
        new("mode", "Tryb gniazda (Sn_MR)", DemoParameterKind.Choice, Tcp, 0, 2, Choices: [new(0, "zamknięte"), new(Tcp, "TCP"), new(Udp, "UDP")]),
        new("target", "Cel", DemoParameterKind.Choice, 0, 0, 3, Choices: TargetNames.Select(static (n, i) => new DemoChoice(i, n)).ToArray()),
        new("length", "Długość danych", DemoParameterKind.Number, 8, 1, 64, 1, "B"),
        new("open", "OPEN", DemoParameterKind.Action, 0),
        new("connect", "CONNECT (TCP)", DemoParameterKind.Action, 0),
        new("listen", "LISTEN (TCP)", DemoParameterKind.Action, 0),
        new("send", "SEND", DemoParameterKind.Action, 0),
        new("recv", "Odczytaj bufor i RECV", DemoParameterKind.Action, 0),
        new("discon", "DISCON", DemoParameterKind.Action, 0),
        new("close", "CLOSE", DemoParameterKind.Action, 0),
        new("clearint", "Skasuj przerwania gniazda", DemoParameterKind.Action, 0),
        new("chipreset", "Reset układu (MR bit 7)", DemoParameterKind.Action, 0),
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("registers", "Rejestry wspólne i bufory", "Stan po resecie (RMSR/TMSR = 0x55), zapamiętywanie GAR/SIPR, reset bitem 7 MR, odczyt spoza mapy zwraca 0xFF, bufory TX i RX wydzielone na gniazda.",
            ParameterKeys: ["chipreset"]),
        new("sockets", "Gniazda: stany i odmowy", "OPEN ustawia INIT (TCP) albo UDP, rejestry tylko do odczytu, wskaźniki TX, LISTEN kończy się TIMEOUT, a adres zablokowany, multicast i port 0 są odrzucane przerwaniem TIMEOUT widocznym w IR.",
            ParameterKeys: ["socket", "mode", "target", "open", "connect", "listen", "close", "clearint"]),
        new("udp", "UDP przez pętlę zwrotną", "Datagram do serwera echo, odpowiedź z 8-bajtowym nagłówkiem (adres, port, długość), RECV zwalnia bufor, a obcy nadawca jest pomijany.",
            ParameterKeys: ["socket", "length", "open", "send", "recv", "close"]),
        new("tcp", "TCP przez pętlę zwrotną", "CONNECT przechodzi przez SYNSENT do ESTABLISHED z przerwaniem CON, SEND i SENDOK, odbiór echa, zamknięcie przez serwer daje CLOSE_WAIT i DISCON.",
            ParameterKeys: ["socket", "length", "open", "connect", "send", "recv", "discon", "close"]),
    ];

    /// <summary>Zwalnia serwery echo na pętli zwrotnej; zwalnia je też każdy reset demo.</summary>
    public void Dispose() => _rig.Dispose();

    protected override void OnReset()
    {
        _rig.Dispose();
        _rig = new Rig();
        Array.Clear(_lastState);
        Array.Clear(_lastInterrupt);
    }

    protected override void OnStep(long cycles)
    {
        _rig.Pump();
        for (var n = 0; n < 4; n++)
        {
            var state = _rig.W.Read(SocketBase + n * 0x100 + 3);
            var interrupt = _rig.W.Read(SocketBase + n * 0x100 + 2);
            if (state != _lastState[n]) Record("gniazdo " + n, $"stan: {StateName(state)}");
            if (interrupt != _lastInterrupt[n] && interrupt != 0) Record("gniazdo " + n, $"przerwanie: {InterruptNames(interrupt)}");
            _lastState[n] = state;
            _lastInterrupt[n] = interrupt;
        }
    }

    protected override void OnParameterChanged(string key, double value)
    {
        var n = (int)Values["socket"];
        var w = _rig.W;
        var length = (int)Values["length"];
        switch (key)
        {
            case "open" when value != 0:
                Open(w, n, (byte)(int)Values["mode"]);
                Record("gniazdo " + n, $"OPEN, tryb {(int)Values["mode"]}");
                break;
            case "connect" when value != 0:
                SetDestination(w, n, Target((int)Values["target"], _rig));
                Command(w, n, 0x04);
                Record("gniazdo " + n, $"CONNECT → {TargetNames[(int)Values["target"]]}");
                break;
            case "listen" when value != 0:
                Command(w, n, 0x02);
                Record("gniazdo " + n, "LISTEN");
                break;
            case "send" when value != 0:
                if (w.Read(SocketBase + n * 0x100 + 3) == 0x22) SetDestination(w, n, Target((int)Values["target"], _rig));
                Send(w, n, Payload(length));
                Record("gniazdo " + n, $"SEND {length} B");
                break;
            case "recv" when value != 0:
                var received = Receive(w, n);
                Record("gniazdo " + n, received.Length == 0 ? "RECV: bufor pusty" : $"RECV: {received.Length} B: {Convert.ToHexString(received)}");
                break;
            case "discon" when value != 0:
                Command(w, n, 0x08);
                Record("gniazdo " + n, "DISCON");
                break;
            case "close" when value != 0:
                Command(w, n, 0x10);
                Record("gniazdo " + n, "CLOSE");
                break;
            case "clearint" when value != 0:
                w.Write(SocketBase + n * 0x100 + 2, 0xFF);
                Record("gniazdo " + n, "Sn_IR skasowany");
                break;
            case "chipreset" when value != 0:
                w.Write(0, 0x80);
                Record("układ", "reset programowy (MR bit 7)");
                break;
        }
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters()
    {
        var w = _rig.W;
        var n = (int)Values["socket"];
        var s = SocketBase + n * 0x100;
        return
        [
            new("MR", 0x00, w.Read(0x00)),
            new("IR", 0x15, w.Read(0x15), "bit n = przerwanie gniazda n"),
            new("IMR", 0x16, w.Read(0x16)),
            new("SIPR", 0x0F, w.Read(0x0F), $"{w.Read(0x0F)}.{w.Read(0x10)}.{w.Read(0x11)}.{w.Read(0x12)}"),
            new("RMSR/TMSR", 0x1A, w.Read(0x1A), $"RMSR {w.Read(0x1A):X2}, TMSR {w.Read(0x1B):X2}"),
            new($"S{n}_MR", s, w.Read(s)),
            new($"S{n}_SR", s + 3, w.Read(s + 3), StateName(w.Read(s + 3))),
            new($"S{n}_IR", s + 2, w.Read(s + 2), InterruptNames(w.Read(s + 2))),
            new($"S{n}_TX_FSR", s + 0x20, (byte)Read16(w, s + 0x20), $"{Read16(w, s + 0x20)} B wolne"),
            new($"S{n}_TX_RD/WR", s + 0x22, (byte)Read16(w, s + 0x22), $"RD {Read16(w, s + 0x22):X4}, WR {Read16(w, s + 0x24):X4}"),
            new($"S{n}_RX_RSR", s + 0x26, (byte)Read16(w, s + 0x26), $"{Read16(w, s + 0x26)} B do odczytu"),
            new($"S{n}_RX_RD", s + 0x28, (byte)Read16(w, s + 0x28), $"{Read16(w, s + 0x28):X4}"),
        ];
    }

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "registers" => RegisterChecks(),
        "sockets" => SocketChecks(),
        "udp" => UdpChecks(),
        "tcp" => TcpChecks(),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    private static IEnumerable<DemoCheck> RegisterChecks()
    {
        using var w = new ZxW5100(static _ => true);
        yield return DemoCheck.True("Po resecie RMSR i TMSR = 0x55 (po 2 KB na gniazdo)", w.Read(0x1A) == 0x55 && w.Read(0x1B) == 0x55, "55 55", $"{w.Read(0x1A):X2} {w.Read(0x1B):X2}");

        byte[] address = [192, 168, 1, 77];
        for (var i = 0; i < 4; i++) w.Write(0x0F + i, address[i]);
        yield return DemoCheck.Equal("SIPR (0x0F…0x12) zapamiętuje adres karty", "192.168.1.77", $"{w.Read(0x0F)}.{w.Read(0x10)}.{w.Read(0x11)}.{w.Read(0x12)}");
        w.Write(0x01, 10);
        yield return DemoCheck.Equal("GAR (0x01) zapamiętuje bramę", (byte)10, w.Read(0x01));

        w.Write(0x00, 0x80);
        yield return DemoCheck.True("Bit 7 MR resetuje rejestry wspólne do stanu początkowego", w.Read(0x0F) == 0 && w.Read(0x01) == 0 && w.Read(0x1A) == 0x55, "SIPR = 0, GAR = 0, RMSR = 55", $"SIPR {w.Read(0x0F):X2}, RMSR {w.Read(0x1A):X2}");
        yield return DemoCheck.Equal("Odczyt spoza mapy rejestrów i buforów (0x0800) zwraca 0xFF", (byte)0xFF, w.Read(0x0800));

        w.Write(TxBase + 0x800 + 5, 0x5A);
        yield return DemoCheck.True("Bufor TX gniazda 1 (0x4800) jest osobny od gniazda 0", w.Read(TxBase + 0x800 + 5) == 0x5A && w.Read(TxBase + 5) == 0, "5A / 00", $"{w.Read(TxBase + 0x800 + 5):X2} / {w.Read(TxBase + 5):X2}");
        w.Write(RxBase + 3, 0x77);
        yield return DemoCheck.Equal("Bufor RX jest tylko do odczytu dla procesora (zapis na 0x6003 ignorowany)", (byte)0, w.Read(RxBase + 3));

        w.Write(SocketBase + 0x100 + 0x0C, 10);
        w.Write(0x00, 0x80);
        yield return DemoCheck.Equal("Reset układu czyści też rejestry gniazd", (byte)0, w.Read(SocketBase + 0x100 + 0x0C));
    }

    private static IEnumerable<DemoCheck> SocketChecks()
    {
        using var w = new ZxW5100(static _ => false);
        Open(w, 0, Tcp);
        yield return DemoCheck.Equal("OPEN w trybie TCP ustawia Sn_SR = 0x13 (INIT)", (byte)0x13, w.Read(SocketBase + 3));
        yield return DemoCheck.Equal("Rejestr poleceń Sn_CR czyta się jako 0 (polecenie przyjęte)", (byte)0, w.Read(SocketBase + 1));
        w.Write(SocketBase + 3, 0x77);
        yield return DemoCheck.Equal("Sn_SR jest tylko do odczytu", (byte)0x13, w.Read(SocketBase + 3));
        yield return DemoCheck.Equal("Wolne miejsce nadawcze po OPEN to 0x0800", 0x800, Read16(w, SocketBase + 0x20));
        Write16(w, SocketBase + 0x24, 5);
        yield return DemoCheck.Equal("Zapis 5 bajtów (Sn_TX_WR = 5) zmniejsza TX_FSR do 0x7FB", 0x7FB, Read16(w, SocketBase + 0x20));

        Open(w, 1, Udp);
        yield return DemoCheck.Equal("OPEN w trybie UDP ustawia Sn_SR = 0x22", (byte)0x22, w.Read(SocketBase + 0x100 + 3));
        Open(w, 2, 0);
        yield return DemoCheck.Equal("OPEN w trybie 0 zostawia gniazdo zamknięte", (byte)0, w.Read(SocketBase + 0x200 + 3));

        Command(w, 0, 0x02);
        yield return DemoCheck.True("LISTEN kończy się TIMEOUT i zamknięciem (nic nie nasłuchuje)", w.Read(SocketBase + 3) == 0 && (w.Read(SocketBase + 2) & 0x08) != 0, "SR 00, IR TIMEOUT", $"SR {w.Read(SocketBase + 3):X2}, IR {w.Read(SocketBase + 2):X2}");
        yield return DemoCheck.Equal("Bit 0 w IR (0x15) wskazuje gniazdo z przerwaniem", (byte)0x01, w.Read(0x15));
        w.Write(SocketBase + 2, 0x08);
        yield return DemoCheck.True("Zapis jedynki do Sn_IR kasuje przerwanie, a IR gaśnie", w.Read(SocketBase + 2) == 0 && w.Read(0x15) == 0, "Sn_IR 00, IR 00", $"Sn_IR {w.Read(SocketBase + 2):X2}, IR {w.Read(0x15):X2}");

        (string Name, byte[] Ip, int Port, Func<IPAddress, bool> Gate)[] refused =
        [
            ("zablokowany adres (bramka)", [8, 8, 8, 8], 80, static _ => true),
            ("multicast 224.0.0.1", [224, 0, 0, 1], 80, static _ => false),
            ("rozgłoszenie 255.255.255.255", [255, 255, 255, 255], 80, static _ => false),
            ("port 0", [127, 0, 0, 1], 0, static _ => false),
        ];
        foreach (var (name, ip, port, gate) in refused)
        {
            using var strict = new ZxW5100(gate);
            Open(strict, 0, Tcp);
            SetDestination(strict, 0, (ip, port));
            Command(strict, 0, 0x04);
            yield return DemoCheck.True($"CONNECT: {name} jest odrzucony przerwaniem TIMEOUT bez otwierania gniazda hosta", strict.Read(SocketBase + 3) == 0 && (strict.Read(SocketBase + 2) & 0x08) != 0, "SR 00, TIMEOUT", $"SR {strict.Read(SocketBase + 3):X2}, IR {strict.Read(SocketBase + 2):X2}");
        }

        using var udpGate = new ZxW5100(static _ => true);
        Open(udpGate, 0, Udp);
        SetDestination(udpGate, 0, ([8, 8, 8, 8], 53));
        Send(udpGate, 0, [1, 2, 3]);
        yield return DemoCheck.True("UDP: datagram do zablokowanego adresu kończy się TIMEOUT, bufor jest opróżniony", (udpGate.Read(SocketBase + 2) & 0x08) != 0 && Read16(udpGate, SocketBase + 0x22) == Read16(udpGate, SocketBase + 0x24), "TIMEOUT, TX_RD = TX_WR", $"IR {udpGate.Read(SocketBase + 2):X2}");
    }

    private static IEnumerable<DemoCheck> UdpChecks()
    {
        using var server = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
        var serverPort = ((IPEndPoint)server.Client.LocalEndPoint!).Port;
        using var w = new ZxW5100(static ip => !IPAddress.IsLoopback(ip));
        Open(w, 0, Udp);
        SetDestination(w, 0, ([127, 0, 0, 1], serverPort));
        byte[] request = "PING"u8.ToArray();
        Send(w, 0, request);
        yield return DemoCheck.True("SEND zgłasza SENDOK (bit 4) i wskaźnik odczytu dochodzi do zapisu", (w.Read(SocketBase + 2) & 0x10) != 0 && Read16(w, SocketBase + 0x22) == 4, "SENDOK, TX_RD = 4", $"IR {w.Read(SocketBase + 2):X2}, TX_RD {Read16(w, SocketBase + 0x22)}");

        var got = Wait(() => server.Available > 0, w, 2000);
        var sender = new IPEndPoint(IPAddress.Any, 0);
        var echoed = got ? server.Receive(ref sender) : [];
        yield return DemoCheck.Equal("Serwer na pętli zwrotnej dostał ten sam datagram", "PING", System.Text.Encoding.ASCII.GetString(echoed));

        if (got) server.Send("PONG!"u8.ToArray(), sender);
        var arrived = Wait(() => Read16(w, SocketBase + 0x26) > 0, w, 2000);
        yield return DemoCheck.Equal("Odebrany datagram zajmuje 8 bajtów nagłówka + 5 danych", 13, arrived ? Read16(w, SocketBase + 0x26) : -1);
        var received = Receive(w, 0);
        var header = received.Length >= 8 ? received[..8] : [];
        yield return DemoCheck.True("Nagłówek: adres nadawcy 127.0.0.1, jego port, długość 5", header.Length == 8 && header[0] == 127 && header[3] == 1 && ((header[4] << 8) | header[5]) == serverPort && ((header[6] << 8) | header[7]) == 5, $"127.0.0.1:{serverPort}, 5 B", Convert.ToHexString(header));
        yield return DemoCheck.Equal("Dane po nagłówku to PONG!", "PONG!", received.Length > 8 ? System.Text.Encoding.ASCII.GetString(received[8..]) : string.Empty);
        yield return DemoCheck.Equal("Po poleceniu RECV bufor odbiorczy jest pusty", 0, Read16(w, SocketBase + 0x26));

        using var stranger = new UdpClient(new IPEndPoint(IPAddress.Parse("127.0.0.2"), 0));
        // Serwer widział nadawcę jako port hosta gniazda W5100: obcy adres 127.0.0.2 pisze wprost na ten port.
        if (got) stranger.Send("spoof"u8.ToArray(), new IPEndPoint(IPAddress.Loopback, sender.Port));
        Wait(() => Read16(w, SocketBase + 0x26) > 0, w, 300);
        yield return DemoCheck.Equal("Datagram od adresu, do którego nic nie wysłano, jest pomijany", 0, Read16(w, SocketBase + 0x26));
    }

    private static IEnumerable<DemoCheck> TcpChecks()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var w = new ZxW5100(static ip => !IPAddress.IsLoopback(ip));
        Open(w, 0, Tcp);
        SetDestination(w, 0, ([127, 0, 0, 1], port));
        Command(w, 0, 0x04);
        var state = w.Read(SocketBase + 3);
        yield return DemoCheck.True("CONNECT: stan SYNSENT (0x15) albo już ESTABLISHED (0x17) na pętli zwrotnej", state is 0x15 or 0x17, "15 lub 17", $"{state:X2}");
        var up = Wait(() => w.Read(SocketBase + 3) == 0x17, w, 2000);
        yield return DemoCheck.True("Po zestawieniu połączenia Sn_SR = ESTABLISHED i przerwanie CON (bit 0)", up && (w.Read(SocketBase + 2) & 0x01) != 0, "17, CON", $"SR {w.Read(SocketBase + 3):X2}, IR {w.Read(SocketBase + 2):X2}");
        w.Write(SocketBase + 2, 0xFF);

        var accepted = SpinWait.SpinUntil(listener.Pending, 2000);
        using var peer = accepted ? listener.AcceptTcpClient() : new TcpClient();
        byte[] request = "HELLO"u8.ToArray();
        Send(w, 0, request);
        yield return DemoCheck.True("SEND przy ESTABLISHED: SENDOK i wskaźnik odczytu = zapisu", (w.Read(SocketBase + 2) & 0x10) != 0 && Read16(w, SocketBase + 0x22) == Read16(w, SocketBase + 0x24), "SENDOK, RD = WR", $"IR {w.Read(SocketBase + 2):X2}");

        var buffer = new byte[16];
        var count = 0;
        if (accepted)
        {
            var stream = peer.GetStream();
            stream.ReadTimeout = 2000;
            count = stream.Read(buffer, 0, buffer.Length);
            stream.Write("WORLD"u8);
        }
        yield return DemoCheck.Equal("Serwer odebrał dokładnie to, co karta wysłała", "HELLO", System.Text.Encoding.ASCII.GetString(buffer, 0, count));

        var arrived = Wait(() => Read16(w, SocketBase + 0x26) >= 5, w, 2000);
        var received = arrived ? Receive(w, 0) : [];
        yield return DemoCheck.Equal("Odpowiedź serwera trafia do bufora RX (RECV zwalnia miejsce)", "WORLD", System.Text.Encoding.ASCII.GetString(received));

        if (accepted) peer.Close();
        var closeWait = Wait(() => w.Read(SocketBase + 3) == 0x1C, w, 2000);
        yield return DemoCheck.True("Zamknięcie połączenia przez serwer: CLOSE_WAIT (0x1C) i przerwanie DISCON (bit 1)", closeWait && (w.Read(SocketBase + 2) & 0x02) != 0, "1C, DISCON", $"SR {w.Read(SocketBase + 3):X2}, IR {w.Read(SocketBase + 2):X2}");
        Command(w, 0, 0x08);
        yield return DemoCheck.Equal("DISCON z CLOSE_WAIT zamyka gniazdo", (byte)0, w.Read(SocketBase + 3));
    }

    private static string StateName(byte state) => state switch
    {
        0x00 => "zamknięte",
        0x13 => "INIT",
        0x15 => "SYNSENT",
        0x17 => "ESTABLISHED",
        0x1C => "CLOSE_WAIT",
        0x22 => "UDP",
        _ => $"{state:X2}",
    };

    private static string InterruptNames(byte value)
    {
        if (value == 0) return "brak";
        var names = new List<string>(5);
        if ((value & 0x01) != 0) names.Add("CON");
        if ((value & 0x02) != 0) names.Add("DISCON");
        if ((value & 0x04) != 0) names.Add("RECV");
        if ((value & 0x08) != 0) names.Add("TIMEOUT");
        if ((value & 0x10) != 0) names.Add("SENDOK");
        return string.Join('|', names);
    }

    private static int Read16(ZxW5100 w, int address) => (w.Read(address) << 8) | w.Read(address + 1);

    private static void Write16(ZxW5100 w, int address, int value)
    {
        w.Write(address, (byte)(value >> 8));
        w.Write(address + 1, (byte)value);
    }

    private static void Command(ZxW5100 w, int socket, byte command) => w.Write(SocketBase + socket * 0x100 + 1, command);

    private static void Open(ZxW5100 w, int socket, byte mode)
    {
        w.Write(SocketBase + socket * 0x100, mode);
        Command(w, socket, 0x01);
    }

    private static void SetDestination(ZxW5100 w, int socket, (byte[] Ip, int Port) target)
    {
        var s = SocketBase + socket * 0x100;
        for (var i = 0; i < 4; i++) w.Write(s + 0x0C + i, target.Ip[i]);
        Write16(w, s + 0x10, target.Port);
    }

    private static void Send(ZxW5100 w, int socket, byte[] data)
    {
        var s = SocketBase + socket * 0x100;
        var write = Read16(w, s + 0x24);
        for (var i = 0; i < data.Length; i++) w.Write(TxBase + socket * 0x800 + ((write + i) & 0x7FF), data[i]);
        Write16(w, s + 0x24, (write + data.Length) & 0xFFFF);
        Command(w, socket, 0x20);
    }

    private static byte[] Receive(ZxW5100 w, int socket)
    {
        var s = SocketBase + socket * 0x100;
        var size = Read16(w, s + 0x26);
        var read = Read16(w, s + 0x28);
        var data = new byte[size];
        for (var i = 0; i < size; i++) data[i] = w.Read(RxBase + socket * 0x800 + ((read + i) & 0x7FF));
        Write16(w, s + 0x28, (read + size) & 0xFFFF);
        Command(w, socket, 0x40);
        return data;
    }

    private static byte[] Payload(int length)
    {
        var data = new byte[length];
        for (var i = 0; i < length; i++) data[i] = (byte)('A' + i % 26);
        return data;
    }

    private static bool Wait(Func<bool> condition, ZxW5100 w, int milliseconds) => SpinWait.SpinUntil(() =>
    {
        w.Poll();
        return condition();
    }, milliseconds);

    private static (byte[] Ip, int Port) Target(int choice, Rig rig) => choice switch
    {
        0 => ([127, 0, 0, 1], rig.EchoPort),
        1 => ([8, 8, 8, 8], 53),
        2 => ([224, 0, 0, 1], 5000),
        _ => ([127, 0, 0, 1], 0),
    };

    private sealed class Rig : IDisposable
    {
        private UdpClient? _udp;
        private TcpListener? _tcp;
        private readonly List<TcpClient> _clients = [];

        public ZxW5100 W { get; } = new(static ip => !IPAddress.IsLoopback(ip));

        /// <summary>Port serwera echo na pętli zwrotnej. UDP i TCP mają osobne przestrzenie portów, więc TCP słucha pod tym samym numerem (gdy zajęty, echo TCP jest niedostępne).</summary>
        public int EchoPort
        {
            get
            {
                // Serwery startują dopiero przy pierwszym użyciu celu „echo”; oba na pętli zwrotnej.
                if (_udp is null)
                {
                    _udp = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
                    _tcp = new TcpListener(IPAddress.Loopback, ((IPEndPoint)_udp.Client.LocalEndPoint!).Port);
                    try { _tcp.Start(); }
                    catch (SocketException) { _tcp = null; }
                }
                return ((IPEndPoint)_udp.Client.LocalEndPoint!).Port;
            }
        }

        public void Pump()
        {
            W.Poll();
            if (_udp is not null)
            {
                while (_udp.Available > 0)
                {
                    var from = new IPEndPoint(IPAddress.Any, 0);
                    var data = _udp.Receive(ref from);
                    _udp.Send(data, data.Length, from);
                }
            }

            if (_tcp is null) return;
            while (_tcp.Pending()) _clients.Add(_tcp.AcceptTcpClient());
            for (var i = _clients.Count - 1; i >= 0; i--)
            {
                var client = _clients[i];
                var stream = client.GetStream();
                if (stream.DataAvailable)
                {
                    var buffer = new byte[256];
                    var count = stream.Read(buffer, 0, buffer.Length);
                    stream.Write(buffer, 0, count);
                }
                else if (client.Client.Poll(0, SelectMode.SelectRead) && client.Client.Available == 0)
                {
                    client.Dispose();
                    _clients.RemoveAt(i);
                }
            }
        }

        public void Dispose()
        {
            foreach (var client in _clients) client.Dispose();
            _clients.Clear();
            _tcp?.Stop();
            _udp?.Dispose();
            W.Dispose();
        }
    }
}
