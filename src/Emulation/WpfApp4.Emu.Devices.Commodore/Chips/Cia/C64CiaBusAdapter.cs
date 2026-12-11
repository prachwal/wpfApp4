using WpfApp4.Emu.Chips.C64.Contracts;
using WpfApp4.Emu.Devices.Cia;

namespace WpfApp4.Emu.Chips.C64.Cia;

/// <summary>Adapter magistrali na rejestry układu CIA 6526.</summary>
/// <remarks>
/// Mapa pamięci usuwa mirrory adresów i podaje znormalizowany offset okna <c>0</c>–<c>$0F</c>,
/// więc adapter przekazuje go wprost do <see cref="Cia6526"/>. Jedna instancja adaptera opakowuje
/// jeden układ: CIA1 i CIA2 to dwa osobne egzemplarze <see cref="Cia6526"/> z własnym stanem,
/// dlatego okno jest wstrzykiwane przez <see cref="ForCia1"/> albo <see cref="ForCia2"/>,
/// a nie wyprowadzane z samego układu.
/// </remarks>
public sealed class C64CiaBusAdapter : IMemoryMappedDevice
{
    private readonly Cia6526 _cia;

    /// <summary>Tworzy adapter dla układu CIA w podanym oknie adresowym.</summary>
    /// <param name="cia">Układ obsługujący okno rejestrów.</param>
    /// <param name="name">Nazwa urządzenia używana w diagnostyce mapy pamięci.</param>
    /// <param name="range">Okno adresowe układu w obszarze I/O.</param>
    /// <exception cref="ArgumentNullException">Układ albo nazwa mają wartość <see langword="null"/>.</exception>
    public C64CiaBusAdapter(Cia6526 cia, string name, AddressRange range)
    {
        ArgumentNullException.ThrowIfNull(cia);
        ArgumentNullException.ThrowIfNull(name);
        _cia = cia;
        Name = name;
        Range = range;
    }

    /// <inheritdoc />
    public string Name { get; }

    /// <inheritdoc />
    public AddressRange Range { get; }

    /// <inheritdoc />
    public int Priority => C64IoWindows.DevicePriority;

    /// <inheritdoc />
    public bool CanRead => true;

    /// <inheritdoc />
    public bool CanWrite => true;

    /// <summary>Opakowany układ CIA.</summary>
    public Cia6526 Cia => _cia;

    /// <summary>Tworzy adapter pierwszego układu CIA w jego oknie <c>$DC00</c>–<c>$DCFF</c>.</summary>
    /// <param name="cia">Układ CIA1.</param>
    /// <returns>Adapter gotowy do wstrzyknięcia w okno CIA1.</returns>
    public static C64CiaBusAdapter ForCia1(Cia6526 cia) => new(cia, "CIA1", C64IoWindows.Cia1);

    /// <summary>Tworzy adapter drugiego układu CIA w jego oknie <c>$DD00</c>–<c>$DDFF</c>.</summary>
    /// <param name="cia">Układ CIA2.</param>
    /// <returns>Adapter gotowy do wstrzyknięcia w okno CIA2.</returns>
    public static C64CiaBusAdapter ForCia2(Cia6526 cia) => new(cia, "CIA2", C64IoWindows.Cia2);

    /// <summary>Odczytuje rejestr CIA pod znormalizowanym offsetem.</summary>
    /// <param name="address">Offset okna <c>0</c>–<c>$0F</c>.</param>
    /// <returns>Bajt rejestru.</returns>
    public byte Read(ushort address) => _cia.Read(address);

    /// <summary>Zapisuje rejestr CIA pod znormalizowanym offsetem.</summary>
    /// <param name="address">Offset okna <c>0</c>–<c>$0F</c>.</param>
    /// <param name="value">Bajt do zapisania.</param>
    public void Write(ushort address, byte value) => _cia.Write(address, value);
}
