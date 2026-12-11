using System.Collections.ObjectModel;
using WpfApp4.Emu.Cpu.Framework;

namespace WpfApp4.Emu.Cpu.I8085;

/// <summary>Stały kształt Intela 8080: nazwa, 256 opkodów, tabela cykli i maski flag.</summary>
public record Intel8080Config : CpuConfig
{
    public const byte Sign = 0x80, Zero = 0x40, AuxiliaryCarry = 0x10, Parity = 0x04, Carry = 0x01;

    /// <summary>Bit 1 rejestru flag jest zawsze ustawiony, bity 3 i 5 zawsze zerowe.</summary>
    public const byte FixedFlags = 0x02;

    /// <summary>
    /// Liczba cykli (stanów T) na opkod; zajęty warunkowy CALL/RET dodaje jeszcze 6.
    /// Tabela i aliasy nieudokumentowanych opkodów pochodzą z: https://github.com/superzazu/8080
    /// (i8080.c, commit 274ffd7, MIT, (c) 2018 Nicolas Allemand), zweryfikowane tam na TST8080, 8080PRE, CPUTEST i 8080EXM.
    /// </summary>
    protected static readonly byte[] Cycles8080 =
    [
        4, 10, 7, 5, 5, 5, 7, 4, 4, 10, 7, 5, 5, 5, 7, 4,
        4, 10, 7, 5, 5, 5, 7, 4, 4, 10, 7, 5, 5, 5, 7, 4,
        4, 10, 16, 5, 5, 5, 7, 4, 4, 10, 16, 5, 5, 5, 7, 4,
        4, 10, 13, 5, 10, 10, 10, 4, 4, 10, 13, 5, 5, 5, 7, 4,
        5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
        5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
        5, 5, 5, 5, 5, 5, 7, 5, 5, 5, 5, 5, 5, 5, 7, 5,
        7, 7, 7, 7, 7, 7, 7, 7, 5, 5, 5, 5, 5, 5, 7, 5,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        4, 4, 4, 4, 4, 4, 7, 4, 4, 4, 4, 4, 4, 4, 7, 4,
        5, 10, 10, 10, 11, 11, 7, 11, 5, 10, 10, 10, 11, 17, 7, 11,
        5, 10, 10, 10, 11, 11, 7, 11, 5, 10, 10, 10, 11, 17, 7, 11,
        5, 10, 10, 18, 11, 11, 7, 11, 5, 5, 10, 4, 11, 17, 7, 11,
        5, 10, 10, 4, 11, 11, 7, 11, 5, 5, 10, 4, 11, 17, 7, 11,
    ];

    /// <summary>Wspólna instancja używana przez <see cref="Intel8080Cpu"/>; tabela opkodów jest budowana z konfiguracji pierwszej instancji typu.</summary>
    public static Intel8080Config Default { get; } = new();

    public Intel8080Config() : this("Intel 8080", Cycles8080)
    {
    }

    /// <summary>Konstruktor wariantów: nazwa (w migawkach) i własna tablica 256 cykli; kopiowana i tylko do odczytu.</summary>
    protected Intel8080Config(string name, byte[] cycles) : base(name, 256)
    {
        if (cycles.Length != 256) throw new ArgumentException("Tablica cykli musi mieć 256 wpisów.", nameof(cycles));
        OpcodeCycles = Array.AsReadOnly((byte[])cycles.Clone());
    }

    /// <summary>Liczba cykli na opkod; tylko do odczytu, bo tabela opkodów CPU jest budowana raz z tej konfiguracji.</summary>
    public ReadOnlyCollection<byte> OpcodeCycles { get; }
}
