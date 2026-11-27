namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Żądanie pojedynczego odczytu VIC w fizycznym banku C64.</summary>
/// <param name="Bank">Bank VIC 0–3, już znormalizowany przez host.</param>
/// <param name="Offset">Offset wewnątrz banku, 0–$3FFF.</param>
public readonly record struct C64VicFetch(byte Bank, ushort Offset, ushort? ColorRamOffset = null);

/// <summary>Jawny slot magistrali C64 z pinami phi2 i opcjonalnymi odczytami VIC.</summary>
/// <param name="RdyHigh">Poziom wejścia RDY procesora.</param>
/// <param name="AecHigh">Poziom AEC: high przydziela phi2 CPU, low masterowi VIC/script.</param>
/// <param name="VicPhi1Fetch">Opcjonalny, niezależny fetch VIC w phi1.</param>
/// <param name="VicPhi2Fetch">Opcjonalny fetch VIC w phi2, dozwolony tylko przy AEC low.</param>
public readonly record struct C64CycleSlot(
    bool RdyHigh,
    bool AecHigh,
    C64VicFetch? VicPhi1Fetch = null,
    C64VicFetch? VicPhi2Fetch = null);

/// <summary>Wynik jednego jawnie zaplanowanego slotu cyklu C64.</summary>
/// <param name="CycleIndex">Indeks slotu hosta, liczony od zera i rosnący dla każdego wykonanego slotu.</param>
/// <param name="CpuResult">Wynik sterowanego taktu 6510.</param>
/// <param name="CpuTransfer">Transfer, którego CPU próbował w phi2; <see langword="null"/>, gdy takt nie dotknął magistrali.</param>
/// <param name="VicPhi1Value">Wartość odczytana przez VIC w phi1, jeśli zażądana.</param>
/// <param name="VicPhi2Value">Wartość odczytana przez VIC w phi2, jeśli AEC jest low.</param>
/// <param name="VicPhi2ColorValue">Nibble Color RAM próbkowany razem z fetch’em phi2.</param>
public readonly record struct C64CycleResult(
    ulong CycleIndex,
    Mos6502TickResult CpuResult,
    Mos6502BusTransfer? CpuTransfer,
    byte? VicPhi1Value,
    byte? VicPhi2Value,
    byte? VicPhi2ColorValue = null);

/// <summary>Określa, czy zagregowane wejścia IRQ/NMI hosta są dostarczane do CPU.</summary>
public enum C64CpuInterruptDelivery
{
    /// <summary>Standardowe okablowanie C64: źródła IRQ/NMI sterują pinami CPU.</summary>
    Hardware,

    /// <summary>Poziomy urządzeń są śledzone, ale zewnętrzne IRQ/NMI nie docierają do CPU.</summary>
    Suppressed
}

/// <summary>
/// Deterministyczny host slotów phi1/phi2 dla CPU 6510 i odczytów fizycznej pamięci VIC.
/// To skryptowany arbiter/test host, nie generator autonomicznego timing’u VIC-II.
/// </summary>
public sealed class C64CycleHost
{
    private readonly IC64HostCpu _cpu;
    private readonly IC64HostMemory _memory;
    private readonly C64CpuInterruptDelivery _interruptDelivery;
    private ulong _cycleIndex;

    /// <summary>Łączy adapter CPU i dokładnie tę samą bazową mapę C64, z której korzysta port 6510.</summary>
    /// <param name="cpu">Procesor 6510 używający mapy <paramref name="memory"/>.</param>
    /// <param name="memory">Pamięć C64 z fizycznym widokiem VIC.</param>
    /// <exception cref="ArgumentException">CPU i host nie współdzielą pamięci/portu.</exception>
    public C64CycleHost(
        IC64HostCpu cpu,
        IC64HostMemory memory,
        C64CpuInterruptDelivery interruptDelivery = C64CpuInterruptDelivery.Hardware)
    {
        ArgumentNullException.ThrowIfNull(cpu);
        ArgumentNullException.ThrowIfNull(memory);
        if (!Enum.IsDefined(interruptDelivery))
            throw new ArgumentOutOfRangeException(nameof(interruptDelivery));

        _cpu = cpu;
        _memory = memory;
        _interruptDelivery = interruptDelivery;
        // Rdzeń śledzi poprzedni poziom pinu NMI, żeby wykryć zbocze opadające, i startuje
        // z wartością niską. Bez wypublikowania poziomu początkowego (wysokiego) pierwsze
        // ściągnięcie pinu nie zostałoby rozpoznane jako zbocze i przerwanie NMI by nie doszło.
        _cpu.SetNmiPinHigh(interruptDelivery == C64CpuInterruptDelivery.Hardware || Interrupts.NmiPinHigh);
        _cpu.SetIrq(interruptDelivery == C64CpuInterruptDelivery.Hardware && Interrupts.IrqAsserted);
    }

    /// <summary>Liczba zaakceptowanych slotów od utworzenia hosta.</summary>
    public ulong CycleCount => _cycleIndex;

    /// <summary>Licznik programu procesora, czyli adres następnego bajtu do pobrania.</summary>
    /// <remarks>
    /// Potrzebny, aby odtworzyć wartość, którą procesor wystawia na magistralę danych, gdy VIC
    /// nie jest jeszcze masterem. Scheduler używa go dla próbki nieważnej w c-access.
    /// </remarks>
    public ushort CpuProgramCounter => _cpu.ProgramCounter;

    /// <summary>Odczytuje bajt z bazowej pamięci RAM, z pominięciem widoku CPU i okien ROM.</summary>
    /// <param name="address">16-bitowy adres w bazowej RAM.</param>
    /// <returns>Bajt zapisany w bazowej RAM pod wskazanym adresem.</returns>
    /// <remarks>
    /// Używane dla wartości, którą procesor wystawia na magistralę danych. Odczyt celowo omija
    /// podmiany ROM, bo chodzi o bajt kodu, który procesor ma wykonać, a nie o widok pamięci CPU.
    /// </remarks>
    public byte ReadBaseRam(ushort address) => _memory.ReadRam(address);

    /// <summary>Suma poziomów przerwań ze wszystkich źródeł, podawana procesorowi raz na cykl.</summary>
    public C64InterruptLines Interrupts { get; } = new();

    /// <summary>Polityka dostarczania linii zewnętrznych do CPU.</summary>
    public C64CpuInterruptDelivery InterruptDelivery => _interruptDelivery;

    /// <summary>Ustawia poziom jednego źródła linii IRQ i natychmiast podaje agregat procesorowi.</summary>
    /// <param name="source">Źródło, którego poziom się zmienia.</param>
    /// <param name="active"><see langword="true"/>, gdy źródło ściąga linię.</param>
    /// <remarks>
    /// Linia jest wspólną szyną open-drain, więc poziom widziany przez CPU to suma wszystkich
    /// źródeł — pojedyncze urządzenie nie może zgasić żądania innego. Agregat jest podawany od razu,
    /// żeby zmiana stanu była widoczna jeszcze przed następnym taktem, oraz ponownie na starcie
    /// każdego cyklu w <see cref="Tick"/>, co jest jedynym miejscem przeliczania poziomu.
    /// </remarks>
    /// <exception cref="ArgumentOutOfRangeException">Źródło nie należy do znanych układów C64.</exception>
    public void SetIrqSource(C64InterruptSource source, bool active)
    {
        Interrupts.SetIrq(source, active);
        _cpu.SetIrq(_interruptDelivery == C64CpuInterruptDelivery.Hardware && Interrupts.IrqAsserted);
    }

    /// <summary>Ustawia niezależne źródło wspólnego pinu NMI i podaje zmianę poziomu procesorowi.</summary>
    /// <param name="source">Źródło NMI, np. CIA2 albo przycisk RESTORE.</param>
    /// <param name="active"><see langword="true"/>, gdy źródło ściąga linię do masy.</param>
    /// <remarks>
    /// W przeciwieństwie do IRQ pin NMI jest aktywny zboczem opadającym, więc procesor interesuje
    /// się tylko zmianą poziomu. Detekcja zbocza należy do <see cref="C64InterruptLines"
    /// />, żeby żadne urządzenie nie musiało prowadzić własnego stanu pinu.
    /// </remarks>
    public void SetNmiSource(C64NmiSource source, bool active)
    {
        if (_interruptDelivery == C64CpuInterruptDelivery.Hardware)
        {
            if (Interrupts.SetNmiSource(source, active))
                _cpu.SetNmiPinHigh(Interrupts.NmiPinHigh);
        }
        else
        {
            Interrupts.SetNmiSource(source, active);
            _cpu.SetNmiPinHigh(true);
        }
    }

    /// <summary>Ustawia stan przycisku RESTORE; wciśnięcie generuje zbocze NMI.</summary>
    /// <param name="pressed"><see langword="true"/>, gdy przycisk RESTORE jest wciśnięty.</param>
    public void SetRestoreKeyPressed(bool pressed) => SetNmiSource(C64NmiSource.Restore, pressed);

    /// <summary>Ustawia poziom źródła CIA2; zachowane dla dotychczasowych integracji.</summary>
    /// <param name="active"><see langword="true"/>, gdy CIA2 zgłasza przerwanie.</param>
    public void SetNmiSource(bool active) => SetNmiSource(C64NmiSource.Cia2, active);

    /// <summary>Wykonuje phi1 VIC, jeden kontrolowany takt CPU phi2, a następnie opcjonalny phi2 VIC.</summary>
    /// <param name="slot">Jawne poziomy RDY/AEC i żądane fetch’e VIC.</param>
    /// <param name="vicPhi2FetchFactory">Opcjonalny resolver, który planuje fetch phi2 na podstawie bajtu odczytanego w phi1.</param>
    /// <returns>Wyniki CPU i odczytów VIC dla tego slotu.</returns>
    /// <remarks>
    /// Gdy AEC jest low, VIC jest właścicielem phi2 niezależnie od tego, czego próbował CPU.
    /// Odmowa transferu CPU nie anuluje fetch’u VIC — oba zdarzenia opisuje ten sam slot.
    /// </remarks>
    /// <exception cref="ArgumentException">Skrypt żąda nieobsługiwanej kombinacji pinów lub nieprawidłowego fetchu.</exception>
    public C64CycleResult Tick(C64CycleSlot slot, Func<byte?, C64VicFetch?>? vicPhi2FetchFactory = null)
    {
        if (vicPhi2FetchFactory is not null && slot.VicPhi2Fetch.HasValue)
            throw new ArgumentException("Specify either a fixed VIC phi2 fetch or a phi1-dependent fetch factory, not both.", nameof(slot));
        if (vicPhi2FetchFactory is not null && slot.AecHigh)
            throw new ArgumentException("A phi1-dependent VIC phi2 fetch requires AEC low.", nameof(vicPhi2FetchFactory));
        if (!slot.AecHigh && slot.RdyHigh)
            throw new ArgumentException("Ten skryptowany profil wymaga RDY low podczas takeover AEC.", nameof(slot));
        if (slot.AecHigh && slot.VicPhi2Fetch.HasValue)
            throw new ArgumentException("VIC nie może dostać fetch phi2, gdy AEC przydziela magistralę CPU.", nameof(slot));

        ValidateFetch(slot.VicPhi1Fetch, nameof(slot.VicPhi1Fetch));
        ValidateFetch(slot.VicPhi2Fetch, nameof(slot.VicPhi2Fetch));
        if (slot.VicPhi1Fetch?.ColorRamOffset is not null)
            throw new ArgumentException("Color RAM is sampled with a VIC phi2 matrix fetch, not a phi1 fetch.", nameof(slot));

        byte? phi1Value = slot.VicPhi1Fetch is { } phi1
            ? _memory.ReadVic(phi1.Bank, phi1.Offset)
            : null;
        C64VicFetch? phi2Fetch = vicPhi2FetchFactory?.Invoke(phi1Value) ?? slot.VicPhi2Fetch;
        ValidateFetch(phi2Fetch, nameof(vicPhi2FetchFactory));
        if (phi2Fetch?.ColorRamOffset is not null && slot.AecHigh)
            throw new ArgumentException("VIC cannot sample Color RAM during a CPU-owned phi2 phase.", nameof(vicPhi2FetchFactory));
        _cpu.SetIrq(_interruptDelivery == C64CpuInterruptDelivery.Hardware && Interrupts.IrqAsserted);
        Mos6502TickResult cpuResult = _cpu.Tick(slot.RdyHigh, slot.AecHigh);
        if (cpuResult == Mos6502TickResult.UnsupportedPinCombination)
            throw new InvalidOperationException("Adapter 6510 odrzucił kombinację pinów po walidacji hosta.");

        Mos6502BusTransfer? cpuTransfer = _cpu.LastBusTransfer;
        byte? phi2Value = !slot.AecHigh && phi2Fetch is { } phi2
            ? _memory.ReadVic(phi2.Bank, phi2.Offset)
            : null;
        byte? phi2Color = !slot.AecHigh && phi2Fetch?.ColorRamOffset is { } colorOffset
            ? _memory.ReadVicColorRam(colorOffset)
            : null;
        var result = new C64CycleResult(_cycleIndex, cpuResult, cpuTransfer, phi1Value, phi2Value, phi2Color);
        _cycleIndex++;
        return result;
    }

    /// <summary>Zapisuje licznik slotów i poziomy przerwań; wołać wyłącznie na granicy ticka.</summary>
    public C64CycleHostState CaptureState() =>
        new(C64CycleHostState.CurrentVersion, _cycleIndex, _interruptDelivery, Interrupts.CaptureState());

    /// <summary>Waliduje stan bez mutowania hosta.</summary>
    /// <exception cref="ArgumentException">Nieznana wersja albo inna polityka dostarczania przerwań.</exception>
    public void ValidateState(C64CycleHostState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != C64CycleHostState.CurrentVersion)
            throw new ArgumentException($"Nieobsługiwana wersja stanu hosta cykli: {state.Version}.", nameof(state));
        if (state.InterruptDelivery != _interruptDelivery)
            throw new ArgumentException("Stan hosta cykli pochodzi z innej polityki dostarczania przerwań.", nameof(state));
        ArgumentNullException.ThrowIfNull(state.Interrupts);
        C64InterruptLines.ValidateState(state.Interrupts);
    }

    /// <summary>Przywraca licznik i poziomy przerwań; poziomy pinów CPU wracają ze stanem CPU, więc nie powstaje fałszywe zbocze NMI.</summary>
    public void RestoreState(C64CycleHostState state)
    {
        ValidateState(state);
        _cycleIndex = state.CycleIndex;
        Interrupts.RestoreState(state.Interrupts);
    }

    private static void ValidateFetch(C64VicFetch? fetch, string parameterName)
    {
        if (fetch is not { } request)
            return;
        if (request.Bank > 3)
            throw new ArgumentOutOfRangeException(parameterName, request.Bank, "VIC bank must be between 0 and 3.");
        if (request.Offset >= 0x4000)
            throw new ArgumentOutOfRangeException(parameterName, request.Offset, "VIC bank offset must be below $4000.");
        if (request.ColorRamOffset is >= 0x0400)
            throw new ArgumentOutOfRangeException(parameterName, request.ColorRamOffset, "VIC color RAM offset must be below $0400.");
    }
}
