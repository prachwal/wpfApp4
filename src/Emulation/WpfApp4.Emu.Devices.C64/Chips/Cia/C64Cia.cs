using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Chips.C64.Contracts;

namespace WpfApp4.Emu.Chips.C64.Cia;

/// <summary>Flagi przerwań układu CIA 6526, rejestr <c>$D019</c>-podobny ICR.</summary>
/// <remarks>
/// Bity 0–4 to źródła, bit 7 to master. Układ jest w linii MOS-a następcą 6522 VIA,
/// więc semantyka maski i zatrzasku jest ta sama: źródło ustawia bit, maska decyduje
/// o linii, a odczyt kasuje zatrzask.
/// </remarks>
[Flags]
[SuppressMessage("Naming", "CA1711", Justification = "Nazwa zgodna z nazwą rejestru flag układu CIA 6526; zmiana zerwałaby czytelność API.")]

public enum C64CiaIrqFlags : byte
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
public enum C64SystemClock
{
    /// <summary>Zegar PAL 985 248 Hz.</summary>
    Pal = 0,

    /// <summary>Zegar NTSC 1 022 727 Hz.</summary>
    Ntsc = 1,
}

/// <summary>Układ CIA 6526: dwa porty 8-bitowe, dwa timery 16-bitowe, zegar TOD i rejestr przesuwny.</summary>
/// <remarks>
/// Port z implementacji `Cia6526Chip` z repozytorium `prachwal/personal-002`
/// (`lib/Chips/MosTechnology/Cia6526/Cia6526Chip.cs`), przeniesiony na konwencje tego repozytorium:
/// namespace maszyny C64, polskie komentarze XML, strażniki argumentów, brak zależności od
/// zewnętrznych interfejsów urządzeń. Zachowanie jest to samo, co w źródle, włącznie z jego
/// ograniczeniami — patrz <see cref="C64CiaLimitations"/> w dokumentacji kroku.
/// Układ nie zna magistrali ani procesora: wejścia portów podaje wołający, a poziom przerwania
/// odczytuje przez <see cref="IrqAsserted"/> i podaje dalej sam.
/// </remarks>
public sealed class C64Cia
{
    /// <summary>Częstotliwość zegara PAL w Hz.</summary>
    public const int PalClockHz = 985248;

    /// <summary>Częstotliwość zegara NTSC w Hz.</summary>
    public const int NtscClockHz = 1022727;

    private C64SystemClock _systemClock;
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
    private byte _timeOfDayTenths;
    private byte _timeOfDaySeconds;
    private byte _timeOfDayMinutes;
    private byte _timeOfDayHours;
    private byte _timeOfDayAlarmTenths;
    private byte _timeOfDayAlarmSeconds;
    private byte _timeOfDayAlarmMinutes;
    private byte _timeOfDayAlarmHours;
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
    private byte _todLatchTenths;
    private byte _todLatchSeconds;
    private byte _todLatchMinutes;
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
    private bool _timerAOutput;
    private bool _timerBOutput;
    private int _timerAPulseRemaining;
    private int _timerBPulseRemaining;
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
    /// pływają i są podciągnięte do 1. Wyjścia timera na PB6/PB7 nie są tu modelowane.
    /// </remarks>
    public byte PortAPins => (byte)((_portA & _dataDirectionA) | (byte)~_dataDirectionA);

    /// <summary>Poziomy pinów portu B widoczne na złączu.</summary>
    /// <remarks>
    /// Bity wyjściowe (DDR=1) niosą wartość rejestru wyjściowego, bity wejściowe (DDR=0)
    /// pływają i są podciągnięte do 1. Wyjścia timera na PB6/PB7 (<see cref="TimerAOutputOnPortB"/>,
    /// <see cref="TimerBOutputOnPortB"/>) nie są tu modelowane.
    /// </remarks>
    public byte PortBPins => (byte)((_portB & _dataDirectionB) | (byte)~_dataDirectionB);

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
    public byte TimeOfDayTenths => _timeOfDayTenths;

    /// <summary>Dziesiąte sekundy zegara TOD (alias zgodny z upstream).</summary>
    public byte TOD10 => _timeOfDayTenths;

    /// <summary>Sekundy zegara TOD.</summary>
    public byte TimeOfDaySeconds => _timeOfDaySeconds;

    /// <summary>Sekundy zegara TOD (alias zgodny z upstream).</summary>
    public byte TODSec => _timeOfDaySeconds;

    /// <summary>Minuty zegara TOD.</summary>
    public byte TimeOfDayMinutes => _timeOfDayMinutes;

    /// <summary>Minuty zegara TOD (alias zgodny z upstream).</summary>
    public byte TODMin => _timeOfDayMinutes;

    /// <summary>Godziny zegara TOD.</summary>
    public byte TimeOfDayHours => _timeOfDayHours;

    /// <summary>Godziny zegara TOD (alias zgodny z upstream).</summary>
    public byte TODHr => _timeOfDayHours;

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

    /// <summary>Tworzy układ z zegarem PAL.</summary>
    public C64Cia()
        : this(C64SystemClock.Pal)
    {
    }

    /// <summary>Tworzy układ z wybranym zegarem systemowym.</summary>
    /// <param name="systemClock">Wariant zegara dla dzielnika TOD.</param>
    public C64Cia(C64SystemClock systemClock)
    {
        _systemClock = systemClock;
    }

    /// <summary>Wariant zegara systemowego użyty do dzielnika TOD.</summary>
    public C64SystemClock SystemClock => _systemClock;

    /// <summary>Liczba taktów układu na jeden impuls TOD.</summary>
    /// <remarks>
    /// Dzielnik wynika z zegara i wyboru 50/60 Hz: PAL 985 248 Hz daje 19 705
    /// przy 50 Hz i 16 421 przy 60 Hz; NTSC 1 022 727 Hz daje 20 455 i 17 045.
    /// Wołający (pętla maszyny, C64-M02) taktuje układ raz na cykl phi2.
    /// </remarks>
    public int TimeOfDayTicksPerPulse => (int)((_systemClock == C64SystemClock.Pal ? PalClockHz : NtscClockHz) / (TimeOfDay50Hz ? 50 : 60));

    /// <summary>Czy linia przerwania jest opuszczona: co najmniej jedno odmaskowane źródło.</summary>
    public bool IrqAsserted => (_interruptLatch & _interruptMask & 0x1F) != 0;

    /// <summary>Wywoływane przy każdej zmianie poziomu linii przerwania.</summary>
    /// <remarks>
    /// Datasheet: <c>/IRQ is an open drain output</c>, aktywne nisko, dopóki flaga
    /// i maska wskazują przerwanie. Wołający (pętla maszyny) podpina tu
    /// <see cref="C64CycleHost.SetIrqSource"/>: CIA1 na IRQ, CIA2 na IRQ i NMI.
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
    /// Zdarzenie idzie wyłącznie po zmianie rejestru danych lub kierunku portu B, nie przy
    /// każdym zapisie. Wyjścia timera na PB6/PB7 nie zmieniają tego zdarzenia.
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
            if (TimerAEnabled && TimerACountsCnt)
                ClockTimerA();
            if (TimerBEnabled && TimerBInputMode == 0x01)
                ClockTimerB();
            if (!SerialPortOutput)
                ShiftSerialIn();
        }

        NotifyIrqLineChanged(before);
    }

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
            _interruptLatch |= (byte)C64CiaIrqFlags.Flag;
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
            TimeOfDayTenthsOffset => ReadTimeOfDayTenths(),
            TimeOfDaySecondsOffset => _todLatched ? _todLatchSeconds : _timeOfDaySeconds,
            TimeOfDayMinutesOffset => _todLatched ? _todLatchMinutes : _timeOfDayMinutes,
            TimeOfDayHoursOffset => ReadTimeOfDayHours(),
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
                if (!TimerAEnabled) _timerACounter = _timerALatch;
                break;
            case TimerBLowOffset: _timerBLatch = (ushort)((_timerBLatch & 0xFF00) | value); break;
            case TimerBHighOffset:
                _timerBLatch = (ushort)((_timerBLatch & 0x00FF) | (value << 8));
                if (!TimerBEnabled) _timerBCounter = _timerBLatch;
                break;
            case TimeOfDayTenthsOffset: _timeOfDayTenths = value; _timeOfDayAlarmTenths = value; break;
            case TimeOfDaySecondsOffset: _timeOfDaySeconds = value; _timeOfDayAlarmSeconds = value; break;
            case TimeOfDayMinutesOffset: _timeOfDayMinutes = value; _timeOfDayAlarmMinutes = value; break;
            case TimeOfDayHoursOffset: _timeOfDayHours = (byte)(value & 0x7F); _timeOfDayAlarmHours = value; break;
            case SerialDataOffset: WriteSerialData(value); break;
            case InterruptControlOffset: WriteInterruptControl(value); break;
            case ControlAOffset: WriteControlA(value); break;
            case ControlBOffset: WriteControlB(value); break;
        }

        NotifyPortPinsChanged(pinsA, pinsB);
    }

    /// <summary>Zapisuje pełny stan wewnętrzny układu.</summary>
    public C64CiaState CaptureState() => new(
        C64CiaState.CurrentVersion, _systemClock, _portA, _portB, _dataDirectionA, _dataDirectionB,
        _timerACounter, _timerALatch, _timerBCounter, _timerBLatch,
        _timeOfDayTenths, _timeOfDaySeconds, _timeOfDayMinutes, _timeOfDayHours,
        _timeOfDayAlarmTenths, _timeOfDayAlarmSeconds, _timeOfDayAlarmMinutes, _timeOfDayAlarmHours,
        _serialData, _interruptLatch, _interruptMask, _controlA, _controlB, _portAInput, _portBInput,
        _cntPinHigh, _flagPinHigh, _timeOfDayPulses, _todLatched, _todLatchTenths, _todLatchSeconds, _todLatchMinutes,
        _pcPulseRemaining, _spPinHigh, _spOutputLevel, _serialShift, _serialBitsIn, _serialBitsLeft,
        _serialHalfPhase, _serialActive, _serialBuffered, _serialBuffer, _timerAOutput, _timerBOutput,
        _timerAPulseRemaining, _timerBPulseRemaining, _timeOfDayCounter, _tick);

    /// <summary>Waliduje stan bez mutowania układu.</summary>
    /// <exception cref="ArgumentException">Stan ma nieznaną wersję, inny zegar systemowy albo wartości spoza zakresu.</exception>
    public void ValidateState(C64CiaState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != C64CiaState.CurrentVersion)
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
    public void RestoreState(C64CiaState state)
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
        _timeOfDayTenths = state.TimeOfDayTenths;
        _timeOfDaySeconds = state.TimeOfDaySeconds;
        _timeOfDayMinutes = state.TimeOfDayMinutes;
        _timeOfDayHours = state.TimeOfDayHours;
        _timeOfDayAlarmTenths = state.TimeOfDayAlarmTenths;
        _timeOfDayAlarmSeconds = state.TimeOfDayAlarmSeconds;
        _timeOfDayAlarmMinutes = state.TimeOfDayAlarmMinutes;
        _timeOfDayAlarmHours = state.TimeOfDayAlarmHours;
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
        _todLatchTenths = state.TimeOfDayLatchTenths;
        _todLatchSeconds = state.TimeOfDayLatchSeconds;
        _todLatchMinutes = state.TimeOfDayLatchMinutes;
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
        _timerAOutput = state.TimerAOutput;
        _timerBOutput = state.TimerBOutput;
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
        _timeOfDayTenths = _timeOfDaySeconds = _timeOfDayMinutes = _timeOfDayHours = 0;
        _timeOfDayAlarmTenths = _timeOfDayAlarmSeconds = _timeOfDayAlarmMinutes = _timeOfDayAlarmHours = 0;
        _serialData = 0;
        _interruptLatch = 0;
        _interruptMask = 0;
        _controlA = 0;
        _controlB = 0;
        _portAInput = _portBInput = 0xFF;
        _cntPinHigh = _flagPinHigh = true;
        _timeOfDayPulses = 0;
        _todLatched = false;
        _todLatchTenths = _todLatchSeconds = _todLatchMinutes = 0;
        _timerAOutput = _timerBOutput = false;
        _timerAPulseRemaining = _timerBPulseRemaining = 0;
        _pcPulseRemaining = 0;
        _spPinHigh = true;
        _spOutputLevel = false;
        _serialShift = 0;
        _serialBitsIn = 0;
        _serialBitsLeft = 0;
        _serialHalfPhase = false;
        _serialActive = false;
        _serialBuffered = false;
        _serialBuffer = 0;
        _timeOfDayCounter = 0;
        _tick = 0;
        NotifyIrqLineChanged(before);
        NotifyPortPinsChanged(pinsA, pinsB);
    }

    /// <summary>Wykonuje jeden takt układu: timery i zegar TOD.</summary>
    /// <remarks>
    /// Taktowanie należy do wołającego (pętli maszyny), bo układ nie zna zegara systemowego.
    /// Po takcie układ zgłasza zmianę poziomu linii, żeby host mógł podać ją na CPU.
    /// </remarks>
    public void Tick()
    {
        bool before = IrqAsserted;
        _tick++;
        if (_pcPulseRemaining > 0)
            _pcPulseRemaining--;
        UpdateTimers();
        UpdateTimeOfDay();
        NotifyIrqLineChanged(before);
    }

    /// <summary>Potwierdza przerwanie: kasuje zatrzask, gdy linia była opuszczona.</summary>
    /// <returns><see langword="true"/>, gdy było co potwierdzić.</returns>
    public bool AcknowledgeInterrupt()
    {
        if (!IrqAsserted)
            return false;

        _interruptLatch = 0;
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
        ResolveInputs(out _, out byte portBInput);
        // Wyjście timera na PB6/PB7 napędza pin zamiast rejestru, więc nakładamy je na piny PRZED połączeniem
        // z wejściem zewnętrznym: zewnętrzne ściągnięcie linii wygrywa także z wyjściem timera.
        byte pins = PortBPins;
        if (TimerAOutputOnPortB)
            pins = _timerAOutput ? (byte)(pins | 0x40) : (byte)(pins & ~0x40);
        if (TimerBOutputOnPortB)
            pins = _timerBOutput ? (byte)(pins | 0x80) : (byte)(pins & ~0x80);
        byte value = (byte)(pins & portBInput);
        PulsePcOutput();
        return value;
    }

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
            _interruptLatch |= (byte)C64CiaIrqFlags.SerialData;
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
        _spOutputLevel = (_serialShift & 0x80) != 0;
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
            return;
        }

        _serialHalfPhase = false;
        _serialShift = (byte)(_serialShift << 1);
        if (--_serialBitsLeft > 0)
        {
            _spOutputLevel = (_serialShift & 0x80) != 0;
            return;
        }

        _interruptLatch |= (byte)C64CiaIrqFlags.SerialData;
        if (_serialBuffered)
        {
            _serialBuffered = false;
            _serialShift = _serialBuffer;
            _serialBitsLeft = 8;
            _spOutputLevel = (_serialShift & 0x80) != 0;
        }
        else
        {
            _serialActive = false;
        }
    }

    /// <summary>Odczytuje godziny TOD i mrozi pozostałe rejestry.</summary>
    /// <remarks>
    /// Datasheet: odczyt godzin zatrzaskuje pozostałe rejestry, licznik biegnie
    /// dalej, a odczyt dziesiątych odblokowuje zatrzask.
    /// </remarks>
    private byte ReadTimeOfDayHours()
    {
        _todLatchTenths = _timeOfDayTenths;
        _todLatchSeconds = _timeOfDaySeconds;
        _todLatchMinutes = _timeOfDayMinutes;
        _todLatched = true;
        return _timeOfDayHours;
    }

    /// <summary>Odczytuje dziesiąte TOD i odblokowuje zatrzask.</summary>
    private byte ReadTimeOfDayTenths()
    {
        byte value = _todLatched ? _todLatchTenths : _timeOfDayTenths;
        _todLatched = false;
        return value;
    }

    private byte ReadInterruptControl()
    {
        bool before = IrqAsserted;
        byte value = _interruptLatch;
        if ((value & 0x1F) != 0)
            value |= 0x80;

        _interruptLatch = 0;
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
        NotifyIrqLineChanged(before);
    }

    private void WriteControlA(byte value)
    {
        bool wasEnabled = TimerAEnabled;
        _controlA = value;
        if ((value & 0x10) != 0)
            _timerACounter = _timerALatch;
        if (TimerAEnabled && !wasEnabled && TimerATogglesOutput)
            _timerAOutput = true;
    }

    private void WriteControlB(byte value)
    {
        bool wasEnabled = TimerBEnabled;
        _controlB = value;
        if ((value & 0x10) != 0)
            _timerBCounter = _timerBLatch;
        if (TimerBEnabled && !wasEnabled && TimerBTogglesOutput)
            _timerBOutput = true;
    }

    private void UpdateTimers()
    {
        ExpirePulses();
        if (TimerAEnabled && !TimerACountsCnt)
            ClockTimerA();
        if (TimerBEnabled && TimerBInputMode == 0x00)
            ClockTimerB();
    }

    private void ClockTimerA()
    {
        if (_timerACounter == 0)
            UnderflowTimerA();
        else
            _timerACounter--;
    }

    private void ClockTimerB()
    {
        if (_timerBCounter == 0)
            UnderflowTimerB();
        else
            _timerBCounter--;
    }

    private void ExpirePulses()
    {
        if (_timerAPulseRemaining > 0 && --_timerAPulseRemaining == 0)
            _timerAOutput = false;
        if (_timerBPulseRemaining > 0 && --_timerBPulseRemaining == 0)
            _timerBOutput = false;
    }

    private void UnderflowTimerA()
    {
        _interruptLatch |= (byte)C64CiaIrqFlags.TimerA;
        _timerACounter = _timerALatch;
        DriveTimerAOutput();
        if (SerialPortOutput)
            ClockSerialOut();
        if (TimerAOneShot)
            _controlA &= 0xFE;
        if (TimerBEnabled && (TimerBInputMode == 0x02 || (TimerBInputMode == 0x03 && _cntPinHigh)))
            ClockTimerB();
    }

    private void UnderflowTimerB()
    {
        _interruptLatch |= (byte)C64CiaIrqFlags.TimerB;
        _timerBCounter = _timerBLatch;
        DriveTimerBOutput();
        if (TimerBOneShot)
            _controlB &= 0xFE;
    }

    private void DriveTimerAOutput()
    {
        if (TimerATogglesOutput)
            _timerAOutput = !_timerAOutput;
        else
        {
            _timerAOutput = true;
            _timerAPulseRemaining = 1;
        }
    }

    private void DriveTimerBOutput()
    {
        if (TimerBTogglesOutput)
            _timerBOutput = !_timerBOutput;
        else
        {
            _timerBOutput = true;
            _timerBPulseRemaining = 1;
        }
    }

    /// <summary>Podaje zbocze pinu TOD; jedno zbocze to jeden impuls zegara.</summary>
    /// <remarks>
    /// Datasheet: The clock requires an external 60Hz or 50Hz TTL level input on the
    /// TOD pin for accurate time-keeping. W C64 pin jest podłączony do sieci, więc
    /// wołający generuje impulsy w tempie 50/60 Hz, a układ tylko je liczy.
    /// Dziesięć impulsów to jedna dziesiąta sekundy.
    /// </remarks>
    public void PulseTimeOfDay()
    {
        bool before = IrqAsserted;
        if (++_timeOfDayPulses >= 10)
        {
            _timeOfDayPulses = 0;
            AdvanceTimeOfDay();
        }

        NotifyIrqLineChanged(before);
    }

    private void UpdateTimeOfDay()
    {
        _timeOfDayCounter++;
        if (_timeOfDayCounter >= TimeOfDayTicksPerPulse)
        {
            _timeOfDayCounter = 0;
            PulseTimeOfDay();
        }
    }

    private void AdvanceTimeOfDay()
    {
        CheckTimeOfDayAlarm();
        _timeOfDayTenths = BcdAdd(_timeOfDayTenths, 1, 99);
        if (_timeOfDayTenths == 0)
        {
            _timeOfDaySeconds = BcdAdd(_timeOfDaySeconds, 1, 59);
            if (_timeOfDaySeconds == 0)
            {
                _timeOfDayMinutes = BcdAdd(_timeOfDayMinutes, 1, 59);
                if (_timeOfDayMinutes == 0)
                    _timeOfDayHours = BcdAdd(_timeOfDayHours, 1, 23);
            }
        }
    }

    private void CheckTimeOfDayAlarm()
    {
        if ((_timeOfDayAlarmHours & 0x80) != 0 &&
            _timeOfDayTenths == _timeOfDayAlarmTenths &&
            _timeOfDaySeconds == _timeOfDayAlarmSeconds &&
            _timeOfDayMinutes == _timeOfDayAlarmMinutes &&
            _timeOfDayHours == (_timeOfDayAlarmHours & 0x7F))
        {
            _interruptLatch |= (byte)C64CiaIrqFlags.TimeOfDayAlarm;
        }
    }

    private static byte BcdAdd(byte bcd, int add, int max)
    {
        int value = (bcd & 0x0F) + ((bcd >> 4) * 10) + add;
        if (value > max)
            value = 0;

        return (byte)(((value / 10) << 4) | (value % 10));
    }
}
