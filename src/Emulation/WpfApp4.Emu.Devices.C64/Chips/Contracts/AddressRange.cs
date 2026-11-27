namespace WpfApp4.Emu.Chips.C64.Contracts;

/// <summary>Opisuje okno adresowe urządzenia memory-mapped: które adresy wybierają urządzenie i jak zwijane są mirrory.</summary>
/// <remarks>
/// Dwa niezależne fakty sprzętowe opisuje się osobnymi maskami. <see cref="RangeMask"/> wybiera
/// zakres adresów należących do urządzenia (to decyduje o sygnale wyboru układu), a
/// <see cref="OffsetMask"/> opisuje, które bity adresu trafiają do układu — dzięki temu
/// niepełne dekodowanie adresu daje mirrory, tak jak w prawdziwym sprzęcie.
/// Przykład: VIC-II ma 6 linii adresowych i zajmuje 1 KiB, więc <c>($D000, $03FF, $003F)</c>
/// oznacza zakres <c>$D000</c>–<c>$D3FF</c> z rejestrami powtórzonymi co <c>$40</c>.
/// <see cref="MemoryBinding"/> używa tego typu do wiązania okna z urządzeniem.
/// </remarks>
public readonly record struct AddressRange
{
    /// <summary>Tworzy okno adresowe o podanym zakresie i sposobie zwijania mirrorów.</summary>
    /// <param name="baseAddress">Pierwszy adres okna; musi być wyrównany do <paramref name="rangeMask"/>.</param>
    /// <param name="rangeMask">Maska zakresu jako ciąg jedynek w młodszych bitach (rozmiar okna to maska plus jeden).</param>
    /// <param name="offsetMask">Maska bitów adresu przekazywanych do urządzenia; domyślnie równa <paramref name="rangeMask"/>.</param>
    /// <exception cref="ArgumentOutOfRangeException">Maska zakresu nie jest ciągiem jedynek.</exception>
    /// <exception cref="ArgumentException">Adres bazowy nie jest wyrównany do maski zakresu.</exception>
    public AddressRange(ushort baseAddress, ushort rangeMask, ushort? offsetMask = null)
    {
        if ((rangeMask & (rangeMask + 1)) != 0)
        {
            throw new ArgumentOutOfRangeException(nameof(rangeMask), rangeMask, "Range mask must be a contiguous run of low bits (2^n - 1).");
        }

        if ((baseAddress & rangeMask) != 0)
        {
            throw new ArgumentException("Base address must be aligned to the range mask.", nameof(baseAddress));
        }

        Base = baseAddress;
        RangeMask = rangeMask;
        OffsetMask = offsetMask ?? rangeMask;
    }

    /// <summary>Pierwszy adres okna.</summary>
    public ushort Base { get; }

    /// <summary>Maska wyboru zakresu; bit ustawiony oznacza, że adres nie należy do wyboru układu.</summary>
    public ushort RangeMask { get; }

    /// <summary>Maska bitów adresu przekazywanych do urządzenia.</summary>
    /// <remarks>
    /// Maska równa <see cref="RangeMask"/> zwija mirrory wewnątrz okna. Maska zawierająca bity
    /// spoza zakresu przekazuje urządzeniu część adresu widoku CPU, co jest potrzebne, gdy celem
    /// okna jest kolejny dekoder adresów, a nie pojedynczy układ.
    /// </remarks>
    public ushort OffsetMask { get; }

    /// <summary>Maska bitów adresu rozstrzygających o wyborze tego okna.</summary>
    public ushort SelectMask => (ushort)~RangeMask;

    /// <summary>Liczba adresów należących do okna, od 1 do 65536.</summary>
    public int Size => RangeMask + 1;

    /// <summary>Sprawdza, czy adres należy do tego okna.</summary>
    /// <param name="address">Adres widoku CPU.</param>
    /// <returns><see langword="true"/>, gdy adres wybiera to okno.</returns>
    public bool Contains(ushort address) => (address & SelectMask) == (Base & SelectMask);

    /// <summary>Zwraca offset wewnątrz okna po zwinięciu mirrorów.</summary>
    /// <param name="address">Adres należący do okna.</param>
    /// <returns>Offset przekazywany do urządzenia.</returns>
    public ushort OffsetOf(ushort address) => (ushort)(address & OffsetMask);

    /// <summary>Sprawdza, czy dwa okna mają co najmniej jeden wspólny adres.</summary>
    /// <param name="other">Drugie okno.</param>
    /// <returns><see langword="true"/>, gdy okna się nakładają.</returns>
    /// <remarks>
    /// Dwa okna rozstrzygane tymi samymi bitami adresu nakładają się wtedy, gdy ich adresy
    /// bazowe są zgodne na tych bitach.
    /// </remarks>
    public bool Overlaps(in AddressRange other) => ((Base ^ other.Base) & SelectMask & other.SelectMask) == 0;
}
