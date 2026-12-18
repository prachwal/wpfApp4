using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Devices.Cia;

/// <summary>Flagi przerwań układu CIA 6526, rejestr <c>$D019</c>-podobny ICR.</summary>
/// <remarks>
/// Bity 0–4 to źródła, bit 7 to master. Układ jest w linii MOS-a następcą 6522 VIA,
/// więc semantyka maski i zatrzasku jest ta sama: źródło ustawia bit, maska decyduje
/// o linii, a odczyt kasuje zatrzask.
/// </remarks>
[Flags]
[SuppressMessage("Naming", "CA1711", Justification = "Nazwa zgodna z nazwą rejestru flag układu CIA 6526; zmiana zerwałaby czytelność API.")]

public enum Cia6526IrqFlags : byte
{
    /// <summary>Brak flagi.</summary>
    None = 0,

    /// <summary>Underflow timera A ustawił bit 0.</summary>
    TimerA = 0x01,

    /// <summary>Underflow timera B ustawił bit 1.</summary>
    TimerB = 0x02,

    /// <summary>Zgodność zegara TOD z alarmem ustawiła bit 2.</summary>
    TimeOfDayAlarm = 0x04,

    /// <summary>Odebrany bajt SDR ustawił bit 3.</summary>
    SerialData = 0x08,

    /// <summary>Zbocze na wejściu FLAG ustawiło bit 4.</summary>
    Flag = 0x10,

    /// <summary>Linia przerwania jest opuszczona (bit 7).</summary>
    IrqAsserted = 0x80,
}

/// <summary>Wariant zegara systemowego dla dzielnika TOD.</summary>
/// <remarks>
/// PAL: 985 248 Hz, NTSC: 1 022 727 Hz. Dzielnik impulsu TOD wynika z zegara
/// i wyboru 50/60 Hz bitem CRA7, więc wołający podaje wariant przy tworzeniu.
/// </remarks>
public enum CiaSystemClock
{
    /// <summary>Zegar PAL 985 248 Hz.</summary>
    Pal = 0,

    /// <summary>Zegar NTSC 1 022 727 Hz.</summary>
    Ntsc = 1,
}

/// <summary>Rewizja układu: różni się opóźnieniem linii przerwania względem flag w ICR.</summary>
public enum Cia6526Revision
{
    /// <summary>Oryginalny MOS 6526: bit 7 ICR i linia /IRQ pojawiają się takt po fladze.</summary>
    Mos6526 = 0,

    /// <summary>MOS 6526A i 8520: bit 7 ICR i linia /IRQ pojawiają się razem z flagą.</summary>
    Mos6526A = 1,
}

/// <summary>Układ CIA 6526: dwa porty 8-bitowe, dwa timery 16-bitowe, zegar TOD i rejestr przesuwny.</summary>
/// <remarks>
/// Port z implementacji `Cia6526Chip` z repozytorium `prachwal/personal-002`
/// (`lib/Chips/MosTechnology/Cia6526/Cia6526Chip.cs`), przeniesiony na konwencje tego repozytorium:
/// polskie komentarze XML, strażniki argumentów i brak zależności od zewnętrznych interfejsów
/// urządzeń. Zachowanie jest to samo, co w źródle, włącznie z jego ograniczeniami opisanymi
/// w karcie układu.
/// Układ nie zna magistrali ani procesora: wejścia portów podaje wołający, a poziom przerwania
/// odczytuje przez <see cref="IrqAsserted"/> i podaje dalej sam.
/// </remarks>
public sealed class Cia6526 : IMemoryMapped
{
    /// <summary>Częstotliwość zegara PAL w Hz.</summary>
    public const int PalClockHz = 985248;

    /// <summary>Częstotliwość zegara NTSC w Hz.</summary>
    public const int NtscClockHz = 1022727;

    private CiaSystemClock _systemClock;
    private readonly int _clockHz;
    private readonly int _mainsHz;
    /// <summary>Liczba rejestrów w oknie CIA.</summary>
    public const int WindowSize = 0x10;

    /// <summary>Offset rejestru danych portu A.</summary>
    public const int PortAOffset = 0x00;

    /// <summary>Offset rejestru danych portu B.</summary>
    public const int PortBOffset = 0x01;

    /// <summary>Offset rejestru kierunku portu A.</summary>
    public const int DataDirectionAOffset = 0x02;

    /// <summary>Offset rejestru kierunku portu B.</summary>
    public const int DataDirectionBOffset = 0x03;

    /// <summary>Offset młodszego bajtu timera A.</summary>
    public const int TimerALowOffset = 0x04;

    /// <summary>Offset starszego bajtu timera A.</summary>
    public const int TimerAHighOffset = 0x05;

    /// <summary>Offset młodszego bajtu timera B.</summary>
    public const int TimerBLowOffset = 0x06;

    /// <summary>Offset starszego bajtu timera B.</summary>
    public const int TimerBHighOffset = 0x07;

    /// <summary>Offset dziesiątych sekundy zegara TOD.</summary>
    public const int TimeOfDayTenthsOffset = 0x08;

    /// <summary>Offset sekund zegara TOD.</summary>
    public const int TimeOfDaySecondsOffset = 0x09;

    /// <summary>Offset minut zegara TOD.</summary>
    public const int TimeOfDayMinutesOffset = 0x0A;

    /// <summary>Offset godzin zegara TOD.</summary>
    public const int TimeOfDayHoursOffset = 0x0B;

    /// <summary>Offset rejestru danych szeregowych.</summary>
    public const int SerialDataOffset = 0x0C;

    /// <summary>Offset rejestru sterowania przerwaniami.</summary>
    public const int InterruptControlOffset = 0x0D;

    /// <summary>Offset rejestru sterowania timera A.</summary>
    public const int ControlAOffset = 0x0E;

    /// <summary>Offset rejestru sterowania timera B.</summary>
    public const int ControlBOffset = 0x0F;

    private byte _portA;
    private byte _portB;
    private byte _dataDirectionA;
    private byte _dataDirectionB;
    private ushort _timerACounter;
    private ushort _timerALatch;
    private ushort _timerBCounter;
    private ushort _timerBLatch;
    // TOD: cztery bajty wg rejestrów $08-$0B (dziesiąte, sekundy, minuty, godziny), alarm i zatrzask odczytu.
    private readonly byte[] _tod = new byte[4];
    private readonly byte[] _alarm = new byte[4];
    private readonly byte[] _todReadLatch = new byte[4];
    private bool _todStopped;
    private bool _todExternallyClocked;
    private bool _cntOutputLevel;
    private byte _serialData;
    private byte _interruptLatch;
    private byte _interruptMask;
    private byte _controlA;
    private byte _controlB;

    // Wejścia pinów są podciągnięte do 1 jak w sprzęcie, także przed pierwszym Reset (zgodnie z Reset()).
    private byte _portAInput = 0xFF;
    private byte _portBInput = 0xFF;
    // Kopia przy zapisie: odczyt iteruje po lokalnej referencji, więc źródło może się odłączyć w Sample bez pomijania innych.
    private ICiaPortInputSource[] _inputSources = [];
    private bool _cntPinHigh = true;
    private bool _flagPinHigh = true;
    private int _timeOfDayPulses;
    private bool _todLatched;
    private int _pcPulseRemaining;
    private bool _spPinHigh = true;
    private bool _spOutputLevel;
    private byte _serialShift;
    private int _serialBitsIn;
    private int _serialBitsLeft;
    private bool _serialHalfPhase;
    private bool _serialActive;
    private bool _serialBuffered;
    private byte _serialBuffer;
    // Pin level of PB6/PB7 as driven by the timer (toggle flip-flop in toggle mode, one-cycle pulse otherwise), and the flip-flops.
    private bool _timerAOutput;
    private bool _timerBOutput;
    private bool _toggleA;
    private bool _toggleB;
    private int _timerAPulseRemaining;
    private int _timerBPulseRemaining;
    // Potok timera (CIA 6526, model Nuotio/VICE): zapis CR -> COUNT2 -> COUNT3 -> odliczenie; FLOAD -> LOAD1 -> LOAD; STEP z kaskady A.
    private int _taState = PipelinePhi2In;
    private int _tbState = PipelinePhi2In;
    private const int PipelineStart = 0x01;
    private const int PipelineStep = 0x04;
    private const int PipelineOneShot = 0x08;
    private const int PipelineForceLoad = 0x10;
    private const int PipelinePhi2In = 0x20;
    private const int PipelineCount2 = 0x100;
    private const int PipelineCount3 = 0x200;
    private const int PipelineOneShot0 = 0x800;
    private const int PipelineLoad1 = 0x1000;
    private const int PipelineOneShotDelayed = 0x80000;
    private const int PipelineLoad = 0x100000;
    private const int PipelineReload = 0x200000;
    private int _timeOfDayCounter;
    private ulong _tick;

    /// <summary>Wartość wystawiana na piny wejściowe portu A.</summary>
    public byte PortAInput
    {
        get => _portAInput;
        set => _portAInput = value;
    }

    /// <summary>Wartość wystawiana na piny wejściowe portu B.</summary>
    public byte PortBInput
    {
        get => _portBInput;
        set => _portBInput = value;
    }

    /// <summary>Dołącza źródło wejść portów; wejścia wszystkich źródeł łączy się funkcją AND.</summary>
    /// <param name="source">Źródło wejść. Ponowne dodanie tego samego źródła nie ma efektu.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> jest <see langword="null"/>.</exception>
    /// <remarks>
    /// Ręcznie ustawione <see cref="PortAInput"/> i <see cref="PortBInput"/> pozostają wejściem bazowym,
    /// z którym źródła łączą się przez AND. Nie są nadpisywane przez źródła.
    /// </remarks>
    public void AddInputSource(ICiaPortInputSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        if (Array.IndexOf(_inputSources, source) < 0)
            _inputSources = [.. _inputSources, source];
    }

    /// <summary>Odłącza wcześniej dołączone źródło wejść portów; nieznane źródło jest ignorowane.</summary>
    /// <param name="source">Źródło do odłączenia.</param>
    /// <exception cref="ArgumentNullException"><paramref name="source"/> jest <see langword="null"/>.</exception>
    public void RemoveInputSource(ICiaPortInputSource source)
    {
        ArgumentNullException.ThrowIfNull(source);
        int index = Array.IndexOf(_inputSources, source);
        if (index >= 0)
            _inputSources = [.. _inputSources[..index], .. _inputSources[(index + 1)..]];
    }

    /// <summary>Wartość zapisana do rejestru wyjściowego portu A.</summary>
    public byte OutputPortA => _portA;

    /// <summary>Wartość zapisana do rejestru wyjściowego portu B.</summary>
    public byte OutputPortB => _portB;

    /// <summary>Rejestr kierunku portu A: bit 1 oznacza wyjście.</summary>
    public byte DataDirectionA => _dataDirectionA;

    /// <summary>Rejestr kierunku portu A (alias zgodny z upstream).</summary>
    public byte DDRA => _dataDirectionA;

    /// <summary>Rejestr kierunku portu B: bit 1 oznacza wyjście.</summary>
    public byte DataDirectionB => _dataDirectionB;

    /// <summary>Rejestr kierunku portu B (alias zgodny z upstream).</summary>
    public byte DDRB => _dataDirectionB;

    /// <summary>Poziomy pinów portu A widoczne na złączu.</summary>
    /// <remarks>
    /// Bity wyjściowe (DDR=1) niosą wartość rejestru wyjściowego, bity wejściowe (DDR=0)
    /// pływają i są podciągnięte do 1.
    /// </remarks>
    public byte PortAPins => (byte)((_portA & _dataDirectionA) | (byte)~_dataDirectionA);

    /// <summary>Poziomy pinów portu B widoczne na złączu.</summary>
    /// <remarks>
    /// Bity wyjściowe (DDR=1) niosą wartość rejestru wyjściowego, bity wejściowe (DDR=0)
    /// pływają i są podciągnięte do 1. Wyjścia timera na PB6/PB7 (<see cref="TimerAOutputOnPortB"/>,
    /// <see cref="TimerBOutputOnPortB"/>) nadpisują DDRB i rejestr wyjściowy, więc wchodzą do tej wartości.
    /// </remarks>
    public byte PortBPins
    {
        get
        {
            byte pins = (byte)((_portB & _dataDirectionB) | (byte)~_dataDirectionB);
            if (TimerAOutputOnPortB)
                pins = _timerAOutput ? (byte)(pins | 0x40) : (byte)(pins & ~0x40);
            if (TimerBOutputOnPortB)
                pins = _timerBOutput ? (byte)(pins | 0x80) : (byte)(pins & ~0x80);
            return pins;
        }
    }

    /// <summary>Rejestr sterowania timera A.</summary>
    public byte ControlA => _controlA;

    /// <summary>Rejestr sterowania timera B.</summary>
    public byte ControlB => _controlB;

    /// <summary>Rejestr sterowania timera A (alias zgodny z upstream).</summary>
    public byte CRA => _controlA;

    /// <summary>Rejestr sterowania timera B (alias zgodny z upstream).</summary>
    public byte CRB => _controlB;

    /// <summary>Zatrzask przerwań bez bitu master.</summary>
    public byte InterruptLatch => _interruptLatch;

    /// <summary>Rejestr danych szeregowych.</summary>
    public byte SerialData => _serialData;

    /// <summary>Bieżący licznik timera A.</summary>
    public ushort TimerACounter => _timerACounter;

    /// <summary>Bieżący licznik timera A (alias zgodny z upstream).</summary>
    public ushort TACounter => _timerACounter;

    /// <summary>Zatrzask timera A.</summary>
    public ushort TimerALatch => _timerALatch;

    /// <summary>Zatrzask timera A (alias zgodny z upstream).</summary>
    public ushort TALatch => _timerALatch;

    /// <summary>Bieżący licznik timera B.</summary>
    public ushort TimerBCounter => _timerBCounter;

    /// <summary>Bieżący licznik timera B (alias zgodny z upstream).</summary>
    public ushort TBCounter => _timerBCounter;

    /// <summary>Zatrzask timera B.</summary>
    public ushort TimerBLatch => _timerBLatch;

    /// <summary>Zatrzask timera B (alias zgodny z upstream).</summary>
    public ushort TBLatch => _timerBLatch;

    /// <summary>Dziesiąte sekundy zegara TOD.</summary>
    public byte TimeOfDayTenths => _tod[0];

    /// <summary>Dziesiąte sekundy zegara TOD (alias zgodny z upstream).</summary>
    public byte TOD10 => _tod[0];

    /// <summary>Sekundy zegara TOD.</summary>
    public byte TimeOfDaySeconds => _tod[1];

    /// <summary>Sekundy zegara TOD (alias zgodny z upstream).</summary>
    public byte TODSec => _tod[1];

    /// <summary>Minuty zegara TOD.</summary>
    public byte TimeOfDayMinutes => _tod[2];

    /// <summary>Minuty zegara TOD (alias zgodny z upstream).</summary>
    public byte TODMin => _tod[2];

    /// <summary>Godziny zegara TOD.</summary>
    public byte TimeOfDayHours => _tod[3];

    /// <summary>Godziny zegara TOD (alias zgodny z upstream).</summary>
    public byte TODHr => _tod[3];

    /// <summary>Czy timer A jest włączony (bit 0 rejestru sterowania).</summary>
    public bool TimerAEnabled => (_controlA & 0x01) != 0;

    /// <summary>Czy timer A jest włączony (alias zgodny z upstream).</summary>
    public bool TAEnabled => TimerAEnabled;

    /// <summary>Czy timer A pracuje w trybie one-shot (bit 3).</summary>
    public bool TimerAOneShot => (_controlA & 0x08) != 0;

    /// <summary>Czy timer A pracuje w trybie one-shot (alias zgodny z upstream).</summary>
    public bool TAOneShot => TimerAOneShot;

    /// <summary>Czy timer A pracuje w trybie ciągłym.</summary>
    public bool TimerAFreeRun => !TimerAOneShot;

    /// <summary>Czy timer A pracuje w trybie ciągłym (alias zgodny z upstream).</summary>
    public bool TAFreeRun => TimerAFreeRun;

    /// <summary>Czy timer B jest włączony (bit 0 rejestru sterowania).</summary>
    public bool TimerBEnabled => (_controlB & 0x01) != 0;

    /// <summary>Czy timer B jest włączony (alias zgodny z upstream).</summary>
    public bool TBEnabled => TimerBEnabled;

    /// <summary>Czy timer B pracuje w trybie one-shot (bit 3).</summary>
    public bool TimerBOneShot => (_controlB & 0x08) != 0;

    /// <summary>Czy timer B pracuje w trybie one-shot (alias zgodny z upstream).</summary>
    public bool TBOneShot => TimerBOneShot;

    /// <summary>Czy timer B pracuje w trybie ciągłym.</summary>
    public bool TimerBFreeRun => !TimerBOneShot;

    /// <summary>Czy timer B pracuje w trybie ciągłym (alias zgodny z upstream).</summary>
    public bool TBFreeRun => TimerBFreeRun;

    /// <summary>Czy timer A liczy impulsy CNT (bit 5 CRA).</summary>
    /// <remarks>Datasheet: 1 = TIMER A counts positive CNT transitions, 0 = phi2 pulses.</remarks>
    public bool TimerACountsCnt => (_controlA & 0x20) != 0;

    /// <summary>Tryb wejścia timera B z bitów CRB5–6.</summary>
    /// <remarks>
    /// Datasheet: 00 = phi2, 01 = CNT, 10 = underflow A, 11 = underflow A przy wysokim CNT.
    /// </remarks>
    public int TimerBInputMode => (_controlB >> 5) & 0x03;

    /// <summary>Czy wyjście timera A jest wystawione na PB6 (bit 1 CRA).</summary>
    /// <remarks>Datasheet: funkcja nadpisuje DDRB i wymusza wyjście na tej linii.</remarks>
    public bool TimerAOutputOnPortB => (_controlA & 0x02) != 0;

    /// <summary>Czy wyjście timera B jest wystawione na PB7 (bit 1 CRB).</summary>
    public bool TimerBOutputOnPortB => (_controlB & 0x02) != 0;

    /// <summary>Czy timer A pracuje w trybie przełączania (bit 2 CRA).</summary>
    /// <remarks>Datasheet: 1 = TOGGLE, 0 = PULSE jednocykowy.</remarks>
    public bool TimerATogglesOutput => (_controlA & 0x04) != 0;

    /// <summary>Czy timer B pracuje w trybie przełączania (bit 2 CRB).</summary>
    public bool TimerBTogglesOutput => (_controlB & 0x04) != 0;

    /// <summary>Bieżący poziom wyjścia timera A (PB6 w trybie PBON).</summary>
    public bool TimerAOutputLevel => _timerAOutput;

    /// <summary>Bieżący poziom wyjścia timera B (PB7 w trybie PBON).</summary>
    public bool TimerBOutputLevel => _timerBOutput;

    /// <summary>Poziom pinu CNT podawany przez wołającego.</summary>
    public bool CntPinHigh => _cntPinHigh;

    /// <summary>Poziom pinu FLAG podawany przez wołającego.</summary>
    public bool FlagPinHigh => _flagPinHigh;

    /// <summary>Czy wyjście /PC jest opuszczone (impuls po dostępie do portu B).</summary>
    /// <remarks>
    /// Datasheet: /PC will go low for one cycle following a read or write of PORT B.
    /// Poziom wysoki w spoczynku, niski przez jeden takt po dostępie.
    /// </remarks>
    public bool PcOutputLow => _pcPulseRemaining > 0;

    /// <summary>Czy port szeregowy pracuje w trybie wyjścia (bit 6 CRA).</summary>
    /// <remarks>Datasheet: 1 = SERIAL PORT output (CNT sources shift clock), 0 = input.</remarks>
    public bool SerialPortOutput => (_controlA & 0x40) != 0;

    /// <summary>Poziom pinu SP podawany przez wołającego (tryb wejścia).</summary>
    public bool SpPinHigh => _spPinHigh;

    /// <summary>Poziom wystawiany na SP w trybie wyjścia.</summary>
    /// <remarks>Datasheet: dane wychodzą MSB first, ważne na opadającym zboczu CNT.</remarks>
    public bool SerialOutputLevel => _spOutputLevel;

    /// <summary>Czy TOD wymaga 50 Hz na pinie (bit 7 CRA).</summary>
    /// <remarks>Datasheet: 1 = 50Hz clock required on TOD pin, 0 = 60Hz.</remarks>
    public bool TimeOfDay50Hz => (_controlA & 0x80) != 0;

    /// <summary>
    /// Wariant 8520 z Amigi: TOD to 24-bitowy licznik binarny taktowany tylko impulsami z pinu, a zapis wyższego bajtu
    /// timera w trybie one-shot go uruchamia (Amiga Hardware Reference Manual, dodatek F). Reszta jest jak w 6526.
    /// </summary>
    public bool Is8520 { get; init; }

    /// <summary>Nazwa układu.</summary>
    public string Name => Is8520 ? "CIA 8520" : "CIA 6526";

    /// <summary>Poziomy pinów portu A bez źródeł wejść: wyjścia z rejestru, wejścia z <see cref="PortAInput"/>.</summary>
    public byte PortALevels => (byte)((_portA & _dataDirectionA) | (_portAInput & ~_dataDirectionA));

    /// <summary>Poziomy pinów portu B bez źródeł wejść: wyjścia (DDRB i wyjścia timerów) z rejestru, wejścia z <see cref="PortBInput"/>.</summary>
    public byte PortBLevels
    {
        get
        {
            byte outMask = (byte)(_dataDirectionB | PortBTimerMask);
            return (byte)((PortBPins & outMask) | (_portBInput & ~outMask));
        }
    }

    /// <summary>Poziom pinu CNT wystawiany przez układ, gdy SDR pracuje jako wyjście (taktuje przesuw).</summary>
    public bool CntOutputLevel => _cntOutputLevel;

    /// <summary>Zmiana poziomu SP w trybie wyjścia SDR.</summary>
    public event Action<bool>? SerialOutputChanged;

    /// <summary>Zmiana poziomu CNT wystawianego w trybie wyjścia SDR.</summary>
    public event Action<bool>? CntOutputChanged;

    /// <summary>Tworzy układ z zegarem PAL.</summary>
    public Cia6526()
        : this(CiaSystemClock.Pal)
    {
    }

    /// <summary>Tworzy układ z wybranym zegarem systemowym.</summary>
    /// <param name="systemClock">Wariant zegara dla dzielnika TOD.</param>
    public Cia6526(CiaSystemClock systemClock)
    {
        _systemClock = systemClock;
        _clockHz = systemClock == CiaSystemClock.Pal ? PalClockHz : NtscClockHz;
        _mainsHz = systemClock == CiaSystemClock.Pal ? 50 : 60;
    }

    /// <summary>Wariant zegara systemowego użyty do dzielnika TOD.</summary>
    public CiaSystemClock SystemClock => _systemClock;

    /// <summary>Częstotliwość sieci doprowadzonej do pinu TOD: 50 Hz w PAL, 60 Hz w NTSC.</summary>
    public int MainsHz => _mainsHz;

    /// <summary>Czy linia przerwania jest opuszczona: co najmniej jedno odmaskowane źródło.</summary>
    public bool IrqAsserted => _interruptHeld || ((_interruptLatch & _interruptMask & 0x1F) != 0 && (Revision == Cia6526Revision.Mos6526A || _irqVisible));

    /// <summary>Rewizja układu; domyślnie oryginalny 6526 (linia IRQ opóźniona o takt względem flagi).</summary>
    public Cia6526Revision Revision { get; init; }

    // Stary 6526: IR/IRQ widzą stan zatrzasku i maski sprzed taktu: flaga z taktu k jest widoczna po takcie k+1, a zmiana maski
    // lub kasowanie przez CPU w cyklu k działa na linię dopiero od taktu k+1.
    private bool _irqVisible;
    private bool _irqPrev;

    // The interrupt register (ICR bit 7) is a flip-flop of its own: once a flag has fired while enabled it keeps /IRQ and bit 7
    // up when the mask is cleared afterwards, until the ICR is read (Lorenz imr, "imr=$7f may not clear int").
    private bool _interruptHeld;

    /// <summary>Wywoływane przy każdej zmianie poziomu linii przerwania.</summary>
    /// <remarks>
    /// Datasheet: <c>/IRQ is an open drain output</c>, aktywne nisko, dopóki flaga
    /// i maska wskazują przerwanie. Wołający (pętla maszyny) podpina tu
    /// Host maszyny odczytuje tę flagę i podłącza linię przerwania zgodnie z okablowaniem układu.
    /// Zdarzenie niesie nowy poziom <see cref="IrqAsserted"/>, żeby host nie musiał
    /// odpytywać układu po każdym takcie.
    /// </remarks>
    public event Action<bool>? IrqLineChanged;

    /// <summary>Wywoływane po zmianie poziomów pinów portu A; niesie nowy poziom <see cref="PortAPins"/>.</summary>
    /// <remarks>
    /// Zdarzenie idzie wyłącznie po zmianie rejestru danych lub kierunku portu A, nie przy
    /// każdym zapisie. Wołający (np. matryca klawiatury lub bank VIC) reaguje na realną zmianę linii.
    /// </remarks>
    public event Action<byte>? PortAPinsChanged;

    /// <summary>Wywoływane po zmianie poziomów pinów portu B; niesie nowy poziom <see cref="PortBPins"/>.</summary>
    /// <remarks>
    /// Zdarzenie idzie wyłącznie po zmianie poziomu pinu: rejestru danych lub kierunku portu B albo
    /// wyjścia timera na PB6/PB7, nie przy każdym zapisie.
    /// </remarks>
    public event Action<byte>? PortBPinsChanged;

    /// <summary>Impuls /PC po dostępie procesora do portu B.</summary>
    public event Action? PcPulsed;

    /// <summary>Wywoływane tuż przed odczytem portu B (synchronizacja matrycy klawiatury).</summary>
    /// <remarks>
    /// Zachowane ze źródła: matryca klawiatury C64 jest skanowana przez porty CIA1, więc wołający
    /// musi mieć szansę ustawić wejście portu B po zapisaniu wiersza do portu A, a przed odczytem.
    /// </remarks>
    public Action? BeforeReadPortB { get; set; }

    /// <summary>Podaje poziom pinu CNT; narastające zbocze taktuje timery w trybie CNT.</summary>
    /// <param name="high"><see langword="true"/> dla poziomu wysokiego.</param>
    /// <remarks>
    /// Datasheet: TIMER A counts positive CNT transitions; TIMER B ma tryb 01 (CNT)
    /// oraz 11 (underflow A przy wysokim CNT). Zbocze jest wykrywane względem
    /// poprzedniego poziomu, więc wołający podaje pełny przebieg, nie impulsy.
    /// </remarks>
    public void SetCntPin(bool high)
    {
        bool before = IrqAsserted;
        bool rising = high && !_cntPinHigh;
        _cntPinHigh = high;
        if (rising)
        {
            // Zbocze CNT jest asynchroniczne względem taktu, więc zlicza się od razu (bez potoku taktu).
            if (TimerAEnabled && TimerACountsCnt)
                CountTimerA();
            if (TimerBEnabled && TimerBInputMode == 0x01)
                CountTimerB();
            if (!SerialPortOutput)
                ShiftSerialIn();
        }

        NotifyIrqLineChanged(before);
    }

    /// <summary>Synchronizuje poziom CNT po przełączeniu połączenia, bez generowania zbocza.</summary>
    public void SynchronizeCntPin(bool high) => _cntPinHigh = high;

    /// <summary>Podaje poziom wejścia FLAG; opadające zbocze stawia bit 4 ICR.</summary>
    /// <param name="high"><see langword="true"/> dla poziomu wysokiego.</param>
    /// <remarks>
    /// Datasheet: Any negative transition on /FLAG will set the /FLAG interrupt bit.
    /// Wejście służy kasecie (Datasette) i szynie IEC, więc faza 3 odblokowuje C64-M09.
    /// </remarks>
    public void SetFlagPin(bool high)
    {
        bool before = IrqAsserted;
        bool falling = !high && _flagPinHigh;
        _flagPinHigh = high;
        if (falling)
            _interruptLatch |= (byte)Cia6526IrqFlags.Flag;
        NotifyIrqLineChanged(before);
    }

    /// <summary>Podaje poziom pinu SP; narastające zbocze CNT wsuwa go w trybie wejścia.</summary>
    /// <param name="high"><see langword="true"/> dla poziomu wysokiego.</param>
    /// <remarks>
    /// Datasheet: In input mode, data on the SP pin is shifted into the shift register
    /// on the rising edge of the signal applied to the CNT pin. Wołający ustawia SP
    /// przed zboczem CNT podanym przez <see cref="SetCntPin"/>.
    /// </remarks>
    public void SetSerialPin(bool high) => _spPinHigh = high;

    /// <summary>Odczytuje rejestr CIA.</summary>
    /// <param name="offset">Offset w oknie <c>0</c>–<c>$0F</c>.</param>
    /// <returns>Bajt widoczny dla CPU.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Offset jest spoza okna.</exception>
    public byte Read(ushort offset)
    {
        if (offset >= WindowSize)
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "CIA register offset must be below $10.");

        return offset switch
        {
            PortAOffset => ReadPortA(),
            PortBOffset => ReadPortB(),
            DataDirectionAOffset => _dataDirectionA,
            DataDirectionBOffset => _dataDirectionB,
            TimerALowOffset => (byte)(_timerACounter & 0xFF),
            TimerAHighOffset => (byte)(_timerACounter >> 8),
            TimerBLowOffset => (byte)(_timerBCounter & 0xFF),
            TimerBHighOffset => (byte)(_timerBCounter >> 8),
            >= TimeOfDayTenthsOffset and <= TimeOfDayHoursOffset => ReadTod(offset - TimeOfDayTenthsOffset),
            SerialDataOffset => _serialData,
            InterruptControlOffset => ReadInterruptControl(),
            ControlAOffset => _controlA,
            ControlBOffset => _controlB,
            _ => 0,
        };
    }

    /// <summary>Zapisuje rejestr CIA.</summary>
    /// <param name="offset">Offset w oknie <c>0</c>–<c>$0F</c>.</param>
    /// <param name="value">Bajt wystawiony przez CPU.</param>
    /// <exception cref="ArgumentOutOfRangeException">Offset jest spoza okna.</exception>
    public void Write(ushort offset, byte value)
    {
        if (offset >= WindowSize)
            throw new ArgumentOutOfRangeException(nameof(offset), offset, "CIA register offset must be below $10.");

        byte pinsA = PortAPins;
        byte pinsB = PortBPins;
        switch (offset)
        {
            case PortAOffset: _portA = value; break;
            case PortBOffset: _portB = value; PulsePcOutput(); break;
            case DataDirectionAOffset: _dataDirectionA = value; break;
            case DataDirectionBOffset: _dataDirectionB = value; break;
            case TimerALowOffset: _timerALatch = (ushort)((_timerALatch & 0xFF00) | value); break;
            case TimerAHighOffset:
                _timerALatch = (ushort)((_timerALatch & 0x00FF) | (value << 8));
                if (Is8520 && TimerAOneShot) { _timerACounter = _timerALatch; WriteControlA((byte)(_controlA | 0x01)); }
                else if (!TimerAEnabled) _timerACounter = _timerALatch;
                break;
            case TimerBLowOffset: _timerBLatch = (ushort)((_timerBLatch & 0xFF00) | value); break;
            case TimerBHighOffset:
                _timerBLatch = (ushort)((_timerBLatch & 0x00FF) | (value << 8));
                if (Is8520 && TimerBOneShot) { _timerBCounter = _timerBLatch; WriteControlB((byte)(_controlB | 0x01)); }
                else if (!TimerBEnabled) _timerBCounter = _timerBLatch;
                break;
            case >= TimeOfDayTenthsOffset and <= TimeOfDayHoursOffset: WriteTod(offset - TimeOfDayTenthsOffset, value); break;
            case SerialDataOffset: WriteSerialData(value); break;
            case InterruptControlOffset: WriteInterruptControl(value); break;
            case ControlAOffset: WriteControlA(value); break;
            case ControlBOffset: WriteControlB(value); break;
        }

        NotifyPortPinsChanged(pinsA, pinsB);
    }

    /// <summary>Zapisuje pełny stan wewnętrzny układu.</summary>
    public Cia6526State CaptureState() => new(
        Cia6526State.CurrentVersion, _systemClock, _portA, _portB, _dataDirectionA, _dataDirectionB,
        _timerACounter, _timerALatch, _timerBCounter, _timerBLatch,
        _tod[0], _tod[1], _tod[2], _tod[3],
        _alarm[0], _alarm[1], _alarm[2], _alarm[3],
        _serialData, _interruptLatch, _interruptMask, _controlA, _controlB, _portAInput, _portBInput,
        _cntPinHigh, _flagPinHigh, _timeOfDayPulses, _todLatched, _todReadLatch[0], _todReadLatch[1], _todReadLatch[2],
        _pcPulseRemaining, _spPinHigh, _spOutputLevel, _serialShift, _serialBitsIn, _serialBitsLeft,
        _serialHalfPhase, _serialActive, _serialBuffered, _serialBuffer, _toggleA, _toggleB,
        _timerAPulseRemaining, _timerBPulseRemaining, _timeOfDayCounter, _tick,
        _todReadLatch[3], _todStopped, _todExternallyClocked, _cntOutputLevel, _taState, _tbState, _interruptHeld);

    /// <summary>Waliduje stan bez mutowania układu.</summary>
    /// <exception cref="ArgumentException">Stan ma nieznaną wersję, inny zegar systemowy albo wartości spoza zakresu.</exception>
    public void ValidateState(Cia6526State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != Cia6526State.CurrentVersion)
            throw new ArgumentException($"Nieobsługiwana wersja stanu CIA: {state.Version}.", nameof(state));
        if (state.SystemClock != _systemClock)
            throw new ArgumentException("Stan CIA pochodzi z innego zegara systemowego.", nameof(state));
        if (state.InterruptLatch > 0x1F || state.InterruptMask > 0x1F)
            throw new ArgumentException("Zatrzask i maska przerwań CIA używają tylko bitów 0–4.", nameof(state));
        if (state.TimeOfDayPulses < 0 || state.TimeOfDayCounter < 0 || state.PcPulseRemaining < 0
            || state.TimerAPulseRemaining < 0 || state.TimerBPulseRemaining < 0)
            throw new ArgumentException("Liczniki impulsów CIA nie mogą być ujemne.", nameof(state));
        if (state.SerialBitsIn is < 0 or > 8 || state.SerialBitsLeft is < 0 or > 8)
            throw new ArgumentException("Liczniki bitów rejestru szeregowego CIA muszą mieścić się w 0–8.", nameof(state));
    }

    /// <summary>Przywraca stan zapisany przez <see cref="CaptureState"/> bez odpalania zdarzeń.</summary>
    /// <remarks>
    /// Zdarzenia linii przerwania i pinów nie są wywoływane: wołający odtwarza okablowanie (linie przerwań, bank VIC, IEC)
    /// z własnych stanów, a nie z reakcji na restore.
    /// </remarks>
    /// <exception cref="ArgumentException">Stan nie przechodzi <see cref="ValidateState"/>; układ pozostaje bez zmian.</exception>
    public void RestoreState(Cia6526State state)
    {
        ValidateState(state);
        _portA = state.PortA;
        _portB = state.PortB;
        _dataDirectionA = state.DataDirectionA;
        _dataDirectionB = state.DataDirectionB;
        _timerACounter = state.TimerACounter;
        _timerALatch = state.TimerALatch;
        _timerBCounter = state.TimerBCounter;
        _timerBLatch = state.TimerBLatch;
        (_tod[0], _tod[1], _tod[2], _tod[3]) = (state.TimeOfDayTenths, state.TimeOfDaySeconds, state.TimeOfDayMinutes, state.TimeOfDayHours);
        (_alarm[0], _alarm[1], _alarm[2], _alarm[3]) = (state.TimeOfDayAlarmTenths, state.TimeOfDayAlarmSeconds, state.TimeOfDayAlarmMinutes, state.TimeOfDayAlarmHours);
        _serialData = state.SerialData;
        _interruptLatch = state.InterruptLatch;
        _interruptMask = state.InterruptMask;
        _controlA = state.ControlA;
        _controlB = state.ControlB;
        _portAInput = state.PortAInput;
        _portBInput = state.PortBInput;
        _cntPinHigh = state.CntPinHigh;
        _flagPinHigh = state.FlagPinHigh;
        _timeOfDayPulses = state.TimeOfDayPulses;
        _todLatched = state.TimeOfDayLatched;
        (_todReadLatch[0], _todReadLatch[1], _todReadLatch[2], _todReadLatch[3]) = (state.TimeOfDayLatchTenths, state.TimeOfDayLatchSeconds, state.TimeOfDayLatchMinutes, state.TimeOfDayLatchHours);
        _todStopped = state.TimeOfDayStopped;
        _todExternallyClocked = state.TimeOfDayExternallyClocked;
        _cntOutputLevel = state.CntOutputLevel;
        _irqVisible = _irqPrev = (state.InterruptLatch & state.InterruptMask & 0x1F) != 0;
        _interruptHeld = state.InterruptHeld;
        _taState = state.TimerAPipeline >= 0 ? state.TimerAPipeline : PipelineFromControl(_controlA, isTimerB: false);
        _tbState = state.TimerBPipeline >= 0 ? state.TimerBPipeline : PipelineFromControl(_controlB, isTimerB: true);
        _pcPulseRemaining = state.PcPulseRemaining;
        _spPinHigh = state.SpPinHigh;
        _spOutputLevel = state.SpOutputLevel;
        _serialShift = state.SerialShift;
        _serialBitsIn = state.SerialBitsIn;
        _serialBitsLeft = state.SerialBitsLeft;
        _serialHalfPhase = state.SerialHalfPhase;
        _serialActive = state.SerialActive;
        _serialBuffered = state.SerialBuffered;
        _serialBuffer = state.SerialBuffer;
        _toggleA = state.TimerAOutput;
        _toggleB = state.TimerBOutput;
        _timerAPulseRemaining = state.TimerAPulseRemaining;
        _timerBPulseRemaining = state.TimerBPulseRemaining;
        _timeOfDayCounter = state.TimeOfDayCounter;
        _tick = state.Tick;
    }

    /// <summary>Przywraca układ do stanu po resecie.</summary>
    public void Reset()
    {
        bool before = IrqAsserted;
        byte pinsA = PortAPins;
        byte pinsB = PortBPins;
        _portA = _portB = _dataDirectionA = _dataDirectionB = 0;
        _timerACounter = _timerALatch = 0xFFFF;
        _timerBCounter = _timerBLatch = 0xFFFF;
        Array.Clear(_tod); Array.Clear(_alarm); Array.Clear(_todReadLatch);
        _todStopped = _todExternallyClocked = false;
        _serialData = 0;
        _interruptLatch = 0;
        _interruptMask = 0;
        _controlA = 0;
        _controlB = 0;
        _portAInput = _portBInput = 0xFF;
        _cntPinHigh = _flagPinHigh = true;
        _timeOfDayPulses = 0;
        _todLatched = false;
        _timerAOutput = _timerBOutput = _toggleA = _toggleB = false;
        _timerAPulseRemaining = _timerBPulseRemaining = 0;
        _taState = _tbState = PipelinePhi2In;
        _irqVisible = _irqPrev = _interruptHeld = false;
        _pcPulseRemaining = 0;
        _spPinHigh = true;
        bool serialOutputWasHigh = _spOutputLevel, cntOutputWasHigh = _cntOutputLevel;
        _spOutputLevel = false;
        _cntOutputLevel = false;
        _serialShift = 0;
        _serialBitsIn = 0;
        _serialBitsLeft = 0;
        _serialHalfPhase = false;
        _serialActive = false;
        _serialBuffered = false;
        _serialBuffer = 0;
        _timeOfDayCounter = 0;
        _tick = 0;
        if (serialOutputWasHigh) SerialOutputChanged?.Invoke(false);
        if (cntOutputWasHigh) CntOutputChanged?.Invoke(false);
        NotifyIrqLineChanged(before);
        NotifyPortPinsChanged(pinsA, pinsB);
    }

    /// <summary>Wykonuje jeden takt układu: timery i zegar TOD.</summary>
    /// <remarks>
    /// Taktowanie należy do wołającego (pętli maszyny), bo układ nie zna zegara systemowego.
    /// Po takcie układ zgłasza zmianę poziomu linii, żeby host mógł podać ją na CPU.
    /// </remarks>
    // perf-reviewed 2026-12-10: the held-interrupt flag adds one bool read per IrqAsserted; C64 250 PAL frames, Release, best of 6: 6.21 -> 5.99 ms/frame (within noise), 72.2 B/frame unchanged.
    public void Tick()
    {
        bool before = IrqAsserted;
        _irqVisible = _irqPrev;
        // PBON: wyjścia timerów zmieniają PB6/PB7, więc zmianę trzeba zgłosić. Bez PBON nic się tu nie liczy.
        bool pbOn = ((_controlA | _controlB) & 0x02) != 0;
        byte pinsB = pbOn ? PortBPins : (byte)0;
        _tick++;
        if (_pcPulseRemaining > 0)
            _pcPulseRemaining--;
        UpdateTimers();
        UpdateTimeOfDay();
        _irqPrev = (_interruptLatch & _interruptMask & 0x1F) != 0;
        NotifyIrqLineChanged(before);
        if (pbOn)
        {
            byte afterB = PortBPins;
            if (afterB != pinsB)
                PortBPinsChanged?.Invoke(afterB);
        }
    }

    /// <summary>Potwierdza przerwanie: kasuje zatrzask, gdy linia była opuszczona.</summary>
    /// <returns><see langword="true"/>, gdy było co potwierdzić.</returns>
    public bool AcknowledgeInterrupt()
    {
        if (!IrqAsserted)
            return false;

        _interruptLatch = 0;
        _interruptHeld = false;
        NotifyIrqLineChanged(true);
        return true;
    }

    /// <summary>Zgłasza zmianę poziomu linii, gdy różni się od zapamiętanego.</summary>
    /// <param name="before">Poziom sprzed operacji.</param>
    private void NotifyIrqLineChanged(bool before)
    {
        bool after = IrqAsserted;
        if (after != before)
            IrqLineChanged?.Invoke(after);
    }

    /// <summary>Zgłasza zmianę poziomów pinów portów, gdy różnią się od stanu sprzed operacji.</summary>
    /// <param name="beforeA">Poziomy pinów portu A sprzed operacji.</param>
    /// <param name="beforeB">Poziomy pinów portu B sprzed operacji.</param>
    private void NotifyPortPinsChanged(byte beforeA, byte beforeB)
    {
        byte afterA = PortAPins;
        if (afterA != beforeA)
            PortAPinsChanged?.Invoke(afterA);

        byte afterB = PortBPins;
        if (afterB != beforeB)
            PortBPinsChanged?.Invoke(afterB);
    }

    /// <summary>Odczyt rejestru danych portu A widziany przez CPU.</summary>
    /// <remarks>
    /// Poziom pinu to <see cref="PortAPins"/> AND efektywne wejście zewnętrzne. Dla bitów wejściowych
    /// (DDR=0) daje to wejście, dla bitów wyjściowych (DDR=1) wyjście, ale zewnętrzne zwarcie do masy
    /// wygrywa z wyjściem: bit ustawiony na 1 przez CPU odczytuje się jako 0, jeśli pin jest ściągnięty.
    /// </remarks>
    private byte ReadPortA()
    {
        ResolveInputs(out byte portAInput, out _);
        // 8520: the Amiga passes only what the outside world drives, so output bits read back from the register.
        if (Is8520)
            return (byte)((_portA & _dataDirectionA) | (portAInput & ~_dataDirectionA));
        return (byte)(PortAPins & portAInput);
    }

    /// <summary>Odczyt rejestru danych portu B widziany przez CPU.</summary>
    /// <remarks>
    /// Poziom pinu to <see cref="PortBPins"/> AND efektywne wejście zewnętrzne, tak jak dla portu A:
    /// zwarcie pinu wyjściowego do masy przez źródło lub <see cref="PortBInput"/> wygrywa z wyjściem.
    /// Wyjścia timerów na PB6/PB7 napędzają piny niezależnie od DDR i także ustępują zewnętrznemu zwarciu do masy.
    /// </remarks>
    private byte ReadPortB()
    {
        BeforeReadPortB?.Invoke();
        byte value = PeekPortB();
        PulsePcOutput();
        return value;
    }

    /// <summary>Poziomy pinów portu B tak, jak widzi je CPU, bez synchronizacji klawiatury i bez impulsu /PC.</summary>
    /// <remarks>
    /// <see cref="PortBPins"/> zawiera już wyjścia timerów na PB6/PB7 (napędzają pin niezależnie od DDR). W 6526
    /// zewnętrzne ściągnięcie linii wygrywa także z nimi; w 8520 wyjścia czytają się z rejestru.
    /// </remarks>
    private byte PeekPortB()
    {
        ResolveInputs(out _, out byte portBInput);
        byte pins = PortBPins;
        if (Is8520)
        {
            byte outMask = (byte)(_dataDirectionB | PortBTimerMask);
            return (byte)((pins & outMask) | (portBInput & ~outMask));
        }

        return (byte)(pins & portBInput);
    }

    private byte PortBTimerMask => (byte)((TimerAOutputOnPortB ? 0x40 : 0) | (TimerBOutputOnPortB ? 0x80 : 0));

    /// <summary>Wylicza efektywne wejścia portów: ręczne wejście bazowe AND wyniki wszystkich źródeł.</summary>
    /// <param name="portAInput">Efektywne wejścia portu A.</param>
    /// <param name="portBInput">Efektywne wejścia portu B.</param>
    /// <remarks>
    /// Bez źródeł zwraca same wejścia bazowe bez alokacji. Źródła dostają aktualne piny obu portów.
    /// </remarks>
    private void ResolveInputs(out byte portAInput, out byte portBInput)
    {
        portAInput = _portAInput;
        portBInput = _portBInput;
        ICiaPortInputSource[] sources = _inputSources;
        if (sources.Length == 0)
            return;

        byte pinsA = PortAPins;
        byte pinsB = PortBPins;
        for (int i = 0; i < sources.Length; i++)
        {
            sources[i].Sample(pinsA, pinsB, out byte sourceA, out byte sourceB);
            portAInput &= sourceA;
            portBInput &= sourceB;
        }
    }

    /// <summary>Opuszcza /PC na jeden takt po dostępie do portu B.</summary>
    /// <remarks>
    /// Datasheet: /PC will go low for one cycle following a read or write of PORT B.
    /// Licznik gaszony w <c>Tick</c>, więc impuls trwa dokładnie jeden takt układu.
    /// </remarks>
    private void PulsePcOutput()
    {
        _pcPulseRemaining = 1;
        PcPulsed?.Invoke();
    }

    /// <summary>Wsuwa bit z SP; po 8 bitach bajt wpada do SDR ze zgłoszeniem.</summary>
    /// <remarks>
    /// Datasheet: After 8 CNT pulses, the data in the shift register is dumped into
    /// the Serial Data Register and an interrupt is generated. MSB first.
    /// </remarks>
    private void ShiftSerialIn()
    {
        _serialShift = (byte)((_serialShift << 1) | (_spPinHigh ? 1 : 0));
        if (++_serialBitsIn >= 8)
        {
            _serialBitsIn = 0;
            _serialData = _serialShift;
            _serialShift = 0;
            _interruptLatch |= (byte)Cia6526IrqFlags.SerialData;
        }
    }

    /// <summary>Zapisuje SDR; w trybie wyjścia startuje transmisję z timera A.</summary>
    /// <remarks>
    /// Datasheet: Transmission will start following a write to the Serial Data Register
    /// (provided TIMER A is running and in continuous mode). Dane wychodzą w połowie
    /// tempa underflow A; po 8 impulsach flaga woła o kolejny bajt, a buforowany bajt
    /// ładuje się automatycznie dla transmisji ciągłej.
    /// </remarks>
    private void WriteSerialData(byte value)
    {
        if (!SerialPortOutput || !TimerAEnabled || TimerAOneShot)
        {
            _serialData = value;
            return;
        }

        if (_serialActive)
        {
            _serialBuffer = value;
            _serialBuffered = true;
            _serialData = value;
            return;
        }

        _serialData = value;
        _serialShift = value;
        _serialBitsLeft = 8;
        _serialHalfPhase = false;
        _serialActive = true;
        SetSerialOutput((_serialShift & 0x80) != 0);
    }

    /// <summary>Wysuwa bity w połowie tempa underflow timera A.</summary>
    /// <remarks>
    /// Datasheet: Data is shifted out on the SP pin at half the underflow rate of TIMER A.
    /// Pierwsze wywołanie po underflow przygotowuje fazę, drugie wysuwa bit — razem pełny
    /// okres CNT na bit. Po 8 bitach flaga woła o dane; buforowany bajt startuje od razu.
    /// </remarks>
    private void ClockSerialOut()
    {
        if (!_serialActive)
            return;

        if (!_serialHalfPhase)
        {
            _serialHalfPhase = true;
            _cntOutputLevel = true;
            CntOutputChanged?.Invoke(true);
            return;
        }

        _serialHalfPhase = false;
        _cntOutputLevel = false;
        CntOutputChanged?.Invoke(false);
        _serialShift = (byte)(_serialShift << 1);
        if (--_serialBitsLeft > 0)
        {
            SetSerialOutput((_serialShift & 0x80) != 0);
            return;
        }

        _interruptLatch |= (byte)Cia6526IrqFlags.SerialData;
        if (_serialBuffered)
        {
            _serialBuffered = false;
            _serialShift = _serialBuffer;
            _serialBitsLeft = 8;
            SetSerialOutput((_serialShift & 0x80) != 0);
        }
        else
        {
            _serialActive = false;
        }
    }

    private void SetSerialOutput(bool high)
    {
        if (_spOutputLevel == high)
            return;
        _spOutputLevel = high;
        SerialOutputChanged?.Invoke(high);
    }

    private byte ReadInterruptControl()
    {
        bool before = IrqAsserted;
        byte value = _interruptLatch;
        if (before)
            value |= 0x80;

        _interruptLatch = 0;
        _interruptHeld = false;
        NotifyIrqLineChanged(before);
        return value;
    }

    private void WriteInterruptControl(byte value)
    {
        bool before = IrqAsserted;
        if ((value & 0x80) != 0)
            _interruptMask |= (byte)(value & 0x1F);
        else
            _interruptMask &= (byte)(~value & 0x1F);
        if (before)
            _interruptHeld = true;
        NotifyIrqLineChanged(before);
    }

    private void WriteControlA(byte value)
    {
        bool wasEnabled = TimerAEnabled;
        // Odwrócenie kierunku SDR zaczyna liczenie bitów od nowa: tak Amiga synchronizuje się z klawiaturą (tylko 8520).
        if (Is8520 && ((value ^ _controlA) & 0x40) != 0) { _serialBitsIn = 0; _serialShift = 0; }
        _controlA = (byte)(value & ~0x10); // bit 4 to strobe ładowania, nie jest przechowywany
        // Start, one-shot i force-load wchodzą do potoku; ładowanie i start działają z opóźnieniem taktów (AdvancePipeline).
        _taState = (_taState & ~(PipelineStart | PipelineOneShot | PipelineForceLoad | PipelinePhi2In))
            | (value & (PipelineStart | PipelineOneShot | PipelineForceLoad))
            | ((value & 0x20) == 0 ? PipelinePhi2In : 0);
        // Lorenz cia1pb6: starting the timer sets the toggle flip-flop high; writing the register otherwise leaves it alone.
        if (!wasEnabled && TimerAEnabled)
            _toggleA = true;
        RefreshTimerOutputs();
    }

    private void WriteControlB(byte value)
    {
        bool wasEnabled = TimerBEnabled;
        _controlB = (byte)(value & ~0x10);
        _tbState = (_tbState & ~(PipelineStart | PipelineOneShot | PipelineForceLoad | PipelinePhi2In))
            | (value & (PipelineStart | PipelineOneShot | PipelineForceLoad))
            | (((value >> 5) & 0x03) == 0 ? PipelinePhi2In : 0);
        if (!wasEnabled && TimerBEnabled)
            _toggleB = true;
        RefreshTimerOutputs();
    }

    /// <summary>Stan potoku timera odtworzony z rejestru sterującego (stare zapisy stanu bez potoku).</summary>
    private static int PipelineFromControl(byte control, bool isTimerB)
    {
        int state = control & (PipelineStart | PipelineOneShot);
        bool phi2 = isTimerB ? ((control >> 5) & 0x03) == 0 : (control & 0x20) == 0;
        if (phi2)
            state |= PipelinePhi2In;
        if (phi2 && (control & PipelineStart) != 0)
            state |= PipelineCount2 | PipelineCount3;
        if ((control & PipelineOneShot) != 0)
            state |= PipelineOneShot0 | PipelineOneShotDelayed;
        return state;
    }

    // perf-reviewed 2026-12-10: per cycle two branch-light integer pipelines, no allocation; measured with the C64 frame benchmark (see commit).
    private void UpdateTimers()
    {
        ExpirePulses();
        // B before A: the STEP set by an underflow of A is seen by B one cycle later, which gives the cascade its two-cycle latency.
        ClockTimerB();
        ClockTimerA();
    }

    /// <summary>Przesuwa potok jednego timera o takt.</summary>
    /// <remarks>
    /// Start: zapis CR (START) -> COUNT2 -> COUNT3 -> pierwsze odliczenie, czyli dwa takty zwłoki. Force-load: FLOAD -> LOAD1 -> LOAD
    /// (ładowanie po dwóch taktach). STEP (kaskada z timera A) omija COUNT2 i liczy w następnym takcie. One-shot ma dwa opóźnione
    /// odbicia bitu, więc zmiana trybu działa z lekkim poślizgiem. Model za Nuotio/VICE i libsidplayfp, bez pomiaru na sprzęcie.
    /// </remarks>
    private static int AdvancePipeline(int state)
    {
        int next = state & (PipelineStart | PipelineOneShot | PipelinePhi2In);
        if ((state & (PipelineStart | PipelinePhi2In)) == (PipelineStart | PipelinePhi2In))
            next |= PipelineCount2;
        if ((state & PipelineCount2) != 0 || (state & (PipelineStep | PipelineStart)) == (PipelineStep | PipelineStart))
            next |= PipelineCount3;
        next |= (state & (PipelineForceLoad | PipelineOneShot | PipelineLoad1 | PipelineOneShot0)) << 8;
        return next;
    }

    // Model zgodny z programami Lorenza (cia1ta, cia1tab, cia1tb123): zero nie jest widoczne, bo licznik dostaje zatrzask w takcie,
    // w którym dochodzi do 0 przy aktywnym COUNT3; w następnym takcie ładuje się ponownie (łapie zatrzask zmieniony w międzyczasie)
    // kosztem odliczenia tego taktu. Force-load ładuje od razu w takcie LOAD i zdejmuje COUNT3. Okres to latch+1.
    private void ClockTimerA()
    {
        int state = _taState;
        if ((state & PipelineReload) != 0)
            _timerACounter = _timerALatch;
        else if ((state & PipelineCount3) != 0 && _timerACounter != 0)
            _timerACounter--;

        state = AdvancePipeline(state);
        bool underflow = _timerACounter == 0 && (state & PipelineCount3) != 0;
        if (underflow)
        {
            state |= PipelineReload;
            _timerACounter = _timerALatch;
        }

        // A force-load in the same cycle as an underflow does not hide the underflow (Lorenz cia1ta test $0D).
        if ((state & PipelineLoad) != 0)
        {
            _timerACounter = _timerALatch;
            state &= ~PipelineCount3;
        }

        _taState = state;
        if (underflow)
            UnderflowTimerA();
    }

    private void ClockTimerB()
    {
        int state = _tbState;
        if ((state & PipelineReload) != 0)
            _timerBCounter = _timerBLatch;
        else if ((state & PipelineCount3) != 0 && _timerBCounter != 0)
            _timerBCounter--;

        state = AdvancePipeline(state);
        bool underflow = _timerBCounter == 0 && (state & PipelineCount3) != 0;
        if (underflow)
        {
            state |= PipelineReload;
            _timerBCounter = _timerBLatch;
        }

        // A force-load in the same cycle as an underflow does not hide the underflow (Lorenz cia1ta test $0D).
        if ((state & PipelineLoad) != 0)
        {
            _timerBCounter = _timerBLatch;
            state &= ~PipelineCount3;
        }

        _tbState = state;
        if (underflow)
            UnderflowTimerB();
    }

    /// <summary>Jedno odliczenie z zewnętrznego zbocza CNT (bez potoku taktu).</summary>
    private void CountTimerA()
    {
        if (_timerACounter == 0)
        {
            UnderflowTimerA();
            _timerACounter = _timerALatch;
        }
        else
        {
            _timerACounter--;
        }
    }

    private void CountTimerB()
    {
        if (_timerBCounter == 0)
        {
            UnderflowTimerB();
            _timerBCounter = _timerBLatch;
        }
        else
        {
            _timerBCounter--;
        }
    }

    private void ExpirePulses()
    {
        bool changed = false;
        if (_timerAPulseRemaining > 0 && --_timerAPulseRemaining == 0)
            changed = true;
        if (_timerBPulseRemaining > 0 && --_timerBPulseRemaining == 0)
            changed = true;
        if (changed)
            RefreshTimerOutputs();
    }

    private void RefreshTimerOutputs()
    {
        _timerAOutput = TimerATogglesOutput ? _toggleA : _timerAPulseRemaining > 0;
        _timerBOutput = TimerBTogglesOutput ? _toggleB : _timerBPulseRemaining > 0;
    }

    private void UnderflowTimerA()
    {
        _interruptLatch |= (byte)Cia6526IrqFlags.TimerA;
        DriveTimerAOutput();
        if (SerialPortOutput)
            ClockSerialOut();
        if ((_taState & (PipelineOneShot | PipelineOneShot0 | PipelineOneShotDelayed)) != 0)
        {
            _taState &= ~(PipelineStart | PipelineCount2 | PipelineCount3);
            _controlA &= 0xFE;
        }

        // Kaskada: B zlicza underflow A w następnym takcie (STEP omija COUNT2).
        if (TimerBInputMode == 0x02 || (TimerBInputMode == 0x03 && _cntPinHigh))
            _tbState |= PipelineStep;
    }

    private void UnderflowTimerB()
    {
        _interruptLatch |= (byte)Cia6526IrqFlags.TimerB;
        DriveTimerBOutput();
        if ((_tbState & (PipelineOneShot | PipelineOneShot0 | PipelineOneShotDelayed)) != 0)
        {
            _tbState &= ~(PipelineStart | PipelineCount2 | PipelineCount3);
            _controlB &= 0xFE;
        }
    }

    private void DriveTimerAOutput()
    {
        _toggleA = !_toggleA;
        _timerAPulseRemaining = 1;
        RefreshTimerOutputs();
    }

    private void DriveTimerBOutput()
    {
        _toggleB = !_toggleB;
        _timerBPulseRemaining = 1;
        RefreshTimerOutputs();
    }

    /// <summary>Podaje poziom pinu TOD; zbocze narastające to jeden impuls zegara. Od tej chwili układ nie liczy czasu sam.</summary>
    /// <remarks>
    /// Datasheet: the clock requires an external 60 Hz or 50 Hz TTL input on the TOD pin. Bit CRA7 wybiera dzielnik:
    /// 5 impulsów na dziesiątą sekundy przy 50 Hz, 6 przy 60 Hz. Bez wywołania tej metody ani <see cref="AdvanceTodPulses"/>
    /// impulsy wytwarza <see cref="Tick"/> z częstotliwości sieci regionu (jak w C64).
    /// </remarks>
    public void SetTod(bool high)
    {
        bool rising = high && !_todPinHigh;
        _todPinHigh = high;
        if (rising)
            AdvanceTodPulses(1);
        else
            _todExternallyClocked = true;
    }

    /// <summary>Podaje <paramref name="pulses"/> impulsów na pin TOD naraz (np. impuls synchronizacji ekranu Amigi).</summary>
    public void AdvanceTodPulses(long pulses)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(pulses);
        bool before = IrqAsserted;
        _todExternallyClocked = true;
        ApplyTodPulses(pulses);
        NotifyIrqLineChanged(before);
    }

    private bool _todPinHigh;

    private void ApplyTodPulses(long pulses)
    {
        if (_todStopped || pulses == 0)
            return;
        if (Is8520)
        {
            AdvanceTodCounter(pulses);
            return;
        }

        int pulsesPerTenth = TimeOfDay50Hz ? 5 : 6;
        long tenths = pulses / pulsesPerTenth;
        int inputRemainder = _timeOfDayPulses + (int)(pulses % pulsesPerTenth);
        tenths += inputRemainder / pulsesPerTenth;
        _timeOfDayPulses = inputRemainder % pulsesPerTenth;
        AdvanceTodTicks(tenths);
    }

    // perf-reviewed 2026-12-10: one add and one compare per cycle, no division; exact (no drift) because the mains rate
    // is accumulated against the clock rate instead of a truncated clock/Hz divisor.
    private void UpdateTimeOfDay()
    {
        if (Is8520 || _todExternallyClocked)
            return;
        _timeOfDayCounter += _mainsHz;
        if (_timeOfDayCounter < _clockHz)
            return;
        _timeOfDayCounter -= _clockHz;
        ApplyTodPulses(1);
    }

    private byte ReadTod(int index)
    {
        if (Is8520 && index == 3)
            return 0xFF; // brak czwartego rejestru
        if (index == (Is8520 ? 2 : 3) && !_todLatched)
        {
            Array.Copy(_tod, _todReadLatch, 4);
            _todLatched = true;
        }

        byte value = _todLatched ? _todReadLatch[index] : _tod[index];
        if (index == 0)
            _todLatched = false;
        return value;
    }

    private void WriteTod(int index, byte value)
    {
        if (Is8520 && index == 3)
            return;
        byte[] target = (_controlB & 0x80) != 0 ? _alarm : _tod;
        // Błąd 6526 (opisany też w VICE): zapis godziny 12 (bity 0-4 = $12) do zegara, nie do alarmu, odwraca AM/PM.
        if (!Is8520 && index == 3 && target == _tod && (value & 0x1F) == 0x12)
            value ^= 0x80;
        if (target == _tod && (Is8520 ? index != 0 : index == 3))
            _todStopped = true;
        target[index] = value;
        if (target == _tod && index == 0)
            _todStopped = false;
    }

    private void AdvanceTodCounter(long pulses)
    {
        uint now = Pack(_tod);
        uint untilAlarm = (Pack(_alarm) - now) & 0xFFFFFF;
        if (pulses >= (untilAlarm == 0 ? 0x1000000 : untilAlarm))
            _interruptLatch |= (byte)Cia6526IrqFlags.TimeOfDayAlarm;
        Unpack((uint)(now + pulses) & 0xFFFFFF, _tod);
    }

    private static uint Pack(ReadOnlySpan<byte> bytes) => (uint)(bytes[0] | (bytes[1] << 8) | (bytes[2] << 16) | (bytes[3] << 24));

    private static void Unpack(uint value, Span<byte> bytes)
    {
        for (int i = 0; i < 4; i++)
            bytes[i] = (byte)(value >> (8 * i));
    }

    private void AdvanceTodTicks(long tenths)
    {
        if (tenths <= 10_000)
        {
            while (tenths-- > 0)
                AdvanceTodTenth();
            return;
        }

        while (tenths > 0 && !IsTodValid()) { AdvanceTodTenth(); tenths--; }
        if (tenths > 0)
            AdvanceTodTenths(tenths);
    }

    private void AdvanceTodTenth()
    {
        _tod[0] = BcdIncrement(_tod[0], 9, out bool carry);
        if (carry) _tod[1] = BcdIncrement(_tod[1], 59, out carry);
        if (carry) _tod[2] = BcdIncrement(_tod[2], 59, out carry);
        if (carry) _tod[3] = IncrementTodHour(_tod[3]);
        if (_tod.AsSpan().SequenceEqual(_alarm))
            _interruptLatch |= (byte)Cia6526IrqFlags.TimeOfDayAlarm;
    }

    private void AdvanceTodTenths(long tenths)
    {
        const long tenthsPerDay = 24 * 60 * 60 * 10;
        long current = GetTodTenths(_tod);
        long tenthsToHourChange = 36_000 - (current % 36_000);
        bool preserveUnsetHour = (_tod[3] & 0x7F) == 0 && tenths < tenthsToHourChange;
        if (TryGetTodTenths(_alarm, allowZeroHour: false, out long alarm))
        {
            long untilAlarm = (alarm - current + tenthsPerDay) % tenthsPerDay;
            if (untilAlarm == 0) untilAlarm = tenthsPerDay;
            if (tenths >= untilAlarm)
                _interruptLatch |= (byte)Cia6526IrqFlags.TimeOfDayAlarm;
        }

        long value = (current + tenths % tenthsPerDay) % tenthsPerDay;
        int hour24 = (int)(value / 36_000);
        int hour12 = hour24 % 12;
        if (hour12 == 0) hour12 = 12;
        _tod[0] = ToBcd((int)(value % 10));
        _tod[1] = ToBcd((int)(value / 10 % 60));
        _tod[2] = ToBcd((int)(value / 600 % 60));
        _tod[3] = preserveUnsetHour
            ? (byte)(_tod[3] & 0x80)
            : (byte)(ToBcd(hour12) | (hour24 >= 12 ? 0x80 : 0));
    }

    private bool IsTodValid() => TryGetTodTenths(_tod, allowZeroHour: true, out _);

    private static long GetTodTenths(ReadOnlySpan<byte> time)
    {
        TryGetTodTenths(time, allowZeroHour: true, out long tenths);
        return tenths;
    }

    private static bool TryGetTodTenths(ReadOnlySpan<byte> time, bool allowZeroHour, out long tenths)
    {
        tenths = 0;
        if (!TryGetBcd(time[0], 9, out int tenth)
            || !TryGetBcd(time[1], 59, out int second)
            || !TryGetBcd(time[2], 59, out int minute)
            || !TryGetBcd((byte)(time[3] & 0x7F), 12, out int hour)
            || (!allowZeroHour && hour == 0))
            return false;

        int hour24 = (hour % 12) + ((time[3] & 0x80) != 0 ? 12 : 0);
        tenths = (((hour24 * 60L + minute) * 60 + second) * 10) + tenth;
        return true;
    }

    private static bool TryGetBcd(byte value, int maximum, out int result)
    {
        int high = (value >> 4) & 0x0F;
        int low = value & 0x0F;
        result = high * 10 + low;
        return high <= 9 && low <= 9 && result <= maximum;
    }

    private static byte ToBcd(int value) => (byte)(((value / 10) << 4) | (value % 10));

    private static byte IncrementTodHour(byte value)
    {
        int hour = ((value & 0x70) >> 4) * 10 + (value & 0x0F);
        bool isPm = (value & 0x80) != 0;
        if (hour == 11)
        {
            hour = 12;
            isPm = !isPm;
        }
        else if (hour == 12 || hour == 0 || hour > 12)
        {
            hour = 1;
        }
        else
        {
            hour++;
        }

        return (byte)(((hour / 10) << 4) | (hour % 10) | (isPm ? 0x80 : 0));
    }

    private static byte BcdIncrement(byte value, int maximum, out bool carry)
    {
        int binary = (value >> 4) * 10 + (value & 0x0F) + 1;
        if (binary > maximum)
        {
            carry = true;
            return 0;
        }

        carry = false;
        return (byte)(((binary / 10) << 4) | (binary % 10));
    }

    /// <summary>Odczyt rejestru bez skutków ubocznych (ICR nie kasuje flag, odczyt TOD nie zatrzaskuje zegara): do podglądu w UI i dem.</summary>
    public byte Peek(ushort offset) => (offset & 0x0F) switch
    {
        PortBOffset => PeekPortB(),
        >= TimeOfDayTenthsOffset and <= TimeOfDayHoursOffset => _todLatched ? _todReadLatch[(offset & 0x0F) - TimeOfDayTenthsOffset] : _tod[(offset & 0x0F) - TimeOfDayTenthsOffset],
        InterruptControlOffset => (byte)(_interruptLatch | (IrqAsserted ? 0x80 : 0)),
        _ => Read((ushort)(offset & 0x0F)),
    };

    /// <summary>Taktuje układ o <paramref name="cycles"/> taktów (<see cref="Tick"/> po kolei, więc zdarzenia idą w tej samej kolejności).</summary>
    // perf-todo: pętla po Tick(); gdy Amiga lub odtwarzacz SID okażą się wolne, dodać szybką ścieżkę dla zatrzymanych timerów.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        for (long i = 0; i < cycles; i++)
            Tick();
    }

    byte IMemoryMapped.Read(uint offset) => Read((ushort)(offset & 0x0F));

    void IMemoryMapped.Write(uint offset, byte value) => Write((ushort)(offset & 0x0F), value);
}
