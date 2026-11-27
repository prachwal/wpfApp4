namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Źródło poziomu na wspólnej linii przerwań C64.</summary>
public enum C64InterruptSource
{
    /// <summary>VIC-II, wyjście IRQ z zatrzasku <c>$D019</c> i maski <c>$D01A</c>.</summary>
    Vic,

    /// <summary>CIA1, okno <c>$DC00</c>.</summary>
    Cia1,

    /// <summary>CIA2, okno <c>$DD00</c>; ten układ steruje też pinem NMI.</summary>
    Cia2,
    /// <summary>Wyjście IRQ kartridża w porcie rozszerzeń.</summary>
    Cartridge,
}

/// <summary>Źródło wspólnego, aktywnego nisko pinu NMI w C64.</summary>
public enum C64NmiSource
{
    /// <summary>Wyjście przerwania CIA2.</summary>
    Cia2,

    /// <summary>Przycisk RESTORE, podłączony bezpośrednio do NMI, poza matrycą CIA1.</summary>
    Restore,
    /// <summary>Wyjście NMI kartridża w porcie rozszerzeń.</summary>
    Cartridge,
}

/// <summary>Sumuje poziomy przerwań ze wszystkich źródeł na wspólnej linii szyny C64.</summary>
/// <remarks>
/// Na płycie C64 wyjścia <c>/IRQ</c> są typu open-drain podłączone do jednej szyny, więc linia jest
/// nisko, gdy **którykolwiek** układ ją ściąga. Modelowanie tego jako „ostatni piszący wygrywa”
/// gubi przerwanie: VIC mógłby skasować żądanie CIA i odwrotnie. Dlatego każde źródło trzyma tu
/// własny poziom, a agregat <see cref="IrqAsserted"/> jest sumą logiczną — wygaśnięcie jednego
/// źródła nie gasi żądania innego.
/// Pin NMI jest aktywny zboczem opadającym i współdzielony przez CIA2 oraz RESTORE, więc ten
/// komponent sumuje niezależne źródła i prowadzi detekcję zbocza.
/// </remarks>
public sealed class C64InterruptLines
{
    private bool _vic;
    private bool _cia1;
    private bool _cia2;
    private bool _restore;
    private bool _cartridgeIrq;
    private bool _cartridgeNmi;
    private bool _nmiPinHigh = true;

    /// <summary>Poziom wspólnej linii IRQ: <see langword="true"/>, gdy którekolwiek źródło ją ściąga.</summary>
    public bool IrqAsserted => _vic || _cia1 || _cia2 || _cartridgeIrq;

    /// <summary>Poziom napięcia pinu NMI; <see langword="true"/> oznacza wysoki, czyli brak żądania.</summary>
    public bool NmiPinHigh => _nmiPinHigh;

    /// <summary>Ustawia poziom pojedynczego źródła linii IRQ.</summary>
    /// <param name="source">Źródło, którego poziom się zmienia.</param>
    /// <param name="active"><see langword="true"/>, gdy źródło ściąga linię.</param>
    /// <exception cref="ArgumentOutOfRangeException">Źródło nie należy do znanych układów C64.</exception>
    public void SetIrq(C64InterruptSource source, bool active)
    {
        switch (source)
        {
            case C64InterruptSource.Vic:
                _vic = active;
                break;
            case C64InterruptSource.Cia1:
                _cia1 = active;
                break;
            case C64InterruptSource.Cia2:
                _cia2 = active;
                break;
            case C64InterruptSource.Cartridge:
                _cartridgeIrq = active;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown C64 interrupt source.");
        }
    }

    /// <summary>Podaje aktualny poziom wybranego źródła.</summary>
    /// <param name="source">Źródło do odczytania.</param>
    /// <returns><see langword="true"/>, gdy to źródło ściąga linię.</returns>
    /// <exception cref="ArgumentOutOfRangeException">Źródło nie należy do znanych układów C64.</exception>
    public bool IsIrqAsserted(C64InterruptSource source) => source switch
    {
        C64InterruptSource.Vic => _vic,
        C64InterruptSource.Cia1 => _cia1,
        C64InterruptSource.Cia2 => _cia2,
        C64InterruptSource.Cartridge => _cartridgeIrq,
        _ => throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown C64 interrupt source."),
    };

    /// <summary>Podaje poziom wybranego źródła na pin NMI i wykrywa zmianę poziomu.</summary>
    /// <param name="source">Źródło, którego stan się zmienia.</param>
    /// <param name="active"><see langword="true"/>, gdy źródło ściąga NMI do masy.</param>
    /// <returns><see langword="true"/>, gdy poziom pinu NMI zmienił się i trzeba go podać procesorowi.</returns>
    /// <remarks>
    /// Pin jest aktywny nisko, więc poziom wysoki odpowiada brakowi żądania. Zwracana zmiana jest
    /// warunkiem podania nowego poziomu do CPU: bez tego ta sama wartość byłaby wpisywana bez końca.
    /// </remarks>
    public bool SetNmiSource(C64NmiSource source, bool active)
    {
        switch (source)
        {
            case C64NmiSource.Cia2:
                _cia2 = active;
                break;
            case C64NmiSource.Restore:
                _restore = active;
                break;
            case C64NmiSource.Cartridge:
                _cartridgeNmi = active;
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(source), source, "Unknown C64 NMI source.");
        }

        bool pinHigh = !(_cia2 || _restore || _cartridgeNmi);
        if (pinHigh == _nmiPinHigh)
            return false;
        _nmiPinHigh = pinHigh;
        return true;
    }

    /// <summary>Ustawia poziom źródła CIA2; zachowane dla dotychczasowych integracji.</summary>
    /// <param name="active"><see langword="true"/>, gdy CIA2 zgłasza przerwanie.</param>
    public bool SetNmiSource(bool active) => SetNmiSource(C64NmiSource.Cia2, active);

    /// <summary>Zapisuje poziomy źródeł i pinu NMI.</summary>
    public C64InterruptLinesState CaptureState() =>
        new(C64InterruptLinesState.CurrentVersion, _vic, _cia1, _cia2, _restore, _nmiPinHigh, _cartridgeIrq, _cartridgeNmi);

    /// <summary>Waliduje stan bez mutowania agregatora.</summary>
    /// <exception cref="ArgumentException">Nieznana wersja albo pin NMI niezgodny z poziomami źródeł.</exception>
    public static void ValidateState(C64InterruptLinesState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Version != C64InterruptLinesState.CurrentVersion)
            throw new ArgumentException($"Nieobsługiwana wersja stanu przerwań: {state.Version}.", nameof(state));
        if (state.NmiPinHigh != !(state.Cia2 || state.Restore || state.CartridgeNmi))
            throw new ArgumentException("Pin NMI nie zgadza się z poziomami źródeł CIA2 i RESTORE.", nameof(state));
    }

    /// <summary>Przywraca poziomy bez podawania zmian procesorowi; stan pinów CPU wraca razem ze stanem CPU.</summary>
    public void RestoreState(C64InterruptLinesState state)
    {
        ValidateState(state);
        _vic = state.Vic;
        _cia1 = state.Cia1;
        _cia2 = state.Cia2;
        _restore = state.Restore;
        _cartridgeIrq = state.CartridgeIrq;
        _cartridgeNmi = state.CartridgeNmi;
        _nmiPinHigh = state.NmiPinHigh;
    }
}
