using System.Globalization;
using System.Text;
using WpfApp4.Emu.ChipDemos.Tools;
using WpfApp4.Emu.Devices.Pia;

namespace WpfApp4.Emu.ChipDemos.Demos;

/// <summary>Przesyła tekst między dwoma układami PIA 6820 z potwierdzeniem handshake.</summary>
public sealed class Pia6820LinkDemo : ChipDemo
{
    private const string HelloText = "HELLO PIA";
    private const string PolishText = "ZAZOLC GESLA JAZN";
    private readonly StringBuilder _received = new();
    private Pia6820 _sender = new();
    private Pia6820 _receiver = new();
    private byte[] _payload = [];
    private int _nextByte;
    private long _cyclesSinceByte;
    private bool _waitingAck;
    private int _receivedIrqs;

    public override string Id => "pia6820.link";
    public override string Chip => "PIA 6820 × 2";
    public override string Group => "Wspólne 65xx";
    public override string Title => "Dwa PIA — przesyłanie bajtów z potwierdzeniem";
    public override string Description => "Przesyła tekst między układami PIA z handshake i potwierdzeniem każdego bajtu.";
    public override long ClockHz => 1_000_000;
    public override DemoCapabilities Capabilities => DemoCapabilities.Registers | DemoCapabilities.Events | DemoCapabilities.Text;
    public override IReadOnlyList<DemoParameter> Parameters =>
    [
        new("text", "Tekst", DemoParameterKind.Choice, 0, 0, 1, Choices: [new(0, HelloText), new(1, PolishText)]),
        new("bytePeriodCycles", "Odstęp bajtów", DemoParameterKind.Number, 1000, 10, 10000, 1, "takty")
    ];

    public override IReadOnlyList<ChipScenario> Scenarios =>
    [
        new("ascii", "Tekst ASCII", "Wysyła „HELLO PIA” bajt po bajcie z handshake CB2/CA1 i potwierdzeniem CA2. Druga strona łącza jest skryptem odpowiadającym pętli CPU.",
            new Dictionary<string, double> { ["text"] = 0 }, ["bytePeriodCycles"]),
        new("polish", "Tekst z polskimi znakami", "Wysyła „ZAZOLC GESLA JAZN” (polskie litery zapisane bez ogonków) z potwierdzeniem każdego bajtu. Druga strona łącza jest skryptem odpowiadającym pętli CPU.",
            new Dictionary<string, double> { ["text"] = 1 }, ["bytePeriodCycles"]),
    ];

    protected override void OnReset()
    {
        _received.Clear();
        _nextByte = 0;
        _cyclesSinceByte = 0;
        _waitingAck = false;
        _receivedIrqs = 0;
        _payload = Encoding.ASCII.GetBytes(Values["text"] == 0 ? HelloText : PolishText);
        _sender = new Pia6820();
        _receiver = new Pia6820();
        _sender.PortBOutput += value => _receiver.PortAInput = value;
        _sender.Cb2OutputChanged += OnSenderCb2Changed;
        _receiver.Ca2OutputChanged += OnReceiverCa2Changed;
        _sender.Write(2, 0xFF); // DDRB: nadajnik
        _sender.Write(3, 0x25); // CB2 handshake, aktywne zbocze CB1 opadające
        _receiver.Write(1, 0x05); // CRA: port danych, aktywne CA1 opadające, IRQ włączone
        _receiver.Write(1, 0x2D); // CA2: impuls po odczycie PRA
    }

    protected override void OnStep(long cycles)
    {
        _sender.Advance(cycles);
        _receiver.Advance(cycles);
        _cyclesSinceByte += cycles;
        while (!_waitingAck && _nextByte < _payload.Length && _cyclesSinceByte >= Values["bytePeriodCycles"])
        {
            _cyclesSinceByte -= (long)Values["bytePeriodCycles"];
            SendNextByte();
        }
    }

    protected override IEnumerable<DemoCheck> RunChecks(IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => RunAllScenarioChecks(values, cancellationToken);

    protected override IEnumerable<DemoCheck> RunScenarioChecks(string scenarioId, IReadOnlyDictionary<string, double> values, CancellationToken cancellationToken) => scenarioId switch
    {
        "ascii" => TextChecks(HelloText, values["bytePeriodCycles"], cancellationToken),
        "polish" => TextChecks(PolishText, values["bytePeriodCycles"], cancellationToken),
        _ => throw new KeyNotFoundException(scenarioId),
    };

    private static IEnumerable<DemoCheck> TextChecks(string text, double bytePeriodCycles, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var demo = new Pia6820LinkDemo();
        demo.SetParameter("text", text == HelloText ? 0 : 1);
        demo.Reset();
        var maxCycles = (long)(text.Length + 1) * (long)bytePeriodCycles;
        while (demo._received.Length < text.Length && maxCycles > 0)
        {
            var slice = Math.Min(100, maxCycles);
            demo.Step(slice);
            maxCycles -= slice;
        }
        yield return DemoCheck.True($"Odebrany tekst {text}", demo._received.ToString() == text, text, demo._received.ToString());
        yield return DemoCheck.Equal($"IRQ odbiornika {text}", text.Length, demo._receivedIrqs);
        yield return DemoCheck.True($"Potwierdzenie każdego bajtu {text}", !demo._waitingAck && demo._nextByte == text.Length, $"{text.Length} bajtów potwierdzonych", $"{demo._nextByte} wysłanych");
    }

    protected override void OnParameterChanged(string key, double value)
    {
        if (key is "text" or "bytePeriodCycles") Reset();
    }

    protected override IReadOnlyList<RegisterView> ReadRegisters() =>
    [new("TX",2,(byte)_nextByte,$"{_nextByte}/{_payload.Length}"),new("RX",0,(byte)_received.Length,_received.Length.ToString(CultureInfo.InvariantCulture)),new("CRA",1,_receiver.Peek(1)),new("CRB",3,_sender.Peek(3))];
    protected override IReadOnlyList<DemoLed> ReadLeds() => [new("IRQA RX",_receiver.IrqA,LedColor.Red),new("WAIT ACK",_waitingAck,LedColor.Amber)];
    protected override string? ReadText() => _received.ToString();

    private void SendNextByte()
    {
        if (_nextByte >= _payload.Length) return;
        var value = _payload[_nextByte];
        _waitingAck = true;
        Record("LINK", $"zapis {value:X2}");
        _sender.Write(2, value);
        _nextByte++;
    }

    private void OnSenderCb2Changed(bool level)
    {
        _receiver.SetCa1(level);
        if (!level && _receiver.IrqA)
        {
            _receivedIrqs++;
            Record("IRQ", "IRQA odbiornika");
            var value = _receiver.Read(0);
            _received.Append((char)value);
            Record("LINK", $"odczyt {value:X2}");
            _receiver.Advance(1);
        }
        else if (level && _waitingAck)
        {
            _waitingAck = false;
            Record("LINK", "ack");
        }
    }

    private void OnReceiverCa2Changed(bool level) => _sender.SetCb1(level);
}
