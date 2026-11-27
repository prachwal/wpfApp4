using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.Msx;

/// <summary>
/// National CF-3300: WD2793 (repo <see cref="Wd1793"/>) mapowany w 3-1 pod 0x7F80–0x7F87 (+ lustra 0x7F80–0x7FBF).
/// Offset 0–3: rejestry WD; 4–7: odczyt = bit 7 INTRQ, bit 6 = 0 przy DRQ (reszta 1), zapis = bity 0–1 wybór napędu (01 → A:, 10 → B:), bit 2 strona, bit 3 silnik.
/// INTRQ nie idzie do CPU (Disk BASIC odpytuje). Wzór zachowania: personal-003 <c>Retro.Fdc/MsxWd2793Controller.cs</c>.
/// </summary>
public sealed class MsxDiskInterface
{
    public static readonly FloppyFormat Msx360 = new("msx-360", "MSX 360 KB (1DD)", new(80, 1, 9, 512), "*.dsk;*.img");
    public static readonly FloppyFormat Msx720 = FloppyFormats.Ibm720 with { Id = "msx-720", Name = "MSX 720 KB (2DD)", Extensions = "*.dsk;*.img" };
    public static IReadOnlyList<FloppyFormat> Formats { get; } = [Msx720, Msx360];

    private const int NoDrive = 2;
    private bool _motor;

    /// <summary>32 µs/bajt MFM 250 kb/s = 114 T przy 3,58 MHz.</summary>
    public Wd1793 Controller { get; } = new(byteCycles: 114, cpuClockHz: MsxModel.ClockHz, doubleDensity: true);

    /// <summary>Bit 3 rejestru sterującego.</summary>
    public bool MotorOn => _motor;

    public byte Read(ushort offset)
    {
        if (offset < 4) return Controller.In(offset);
        var value = (byte)(0x7F | (Controller.InterruptRequest ? 0x80 : 0));
        return Controller.Drq ? (byte)(value & ~0x40) : value;
    }

    public void Write(ushort offset, byte value)
    {
        if (offset < 4) { Controller.Out(offset, value); return; }
        // Bity 0–1 to linie wyboru napędów (jak zatrzask 003: najniższy ustawiony bit): 01/11 → A:, 10 → B:, 00 → żaden
        // (napęd 2 kontrolera jest zawsze pusty, więc „brak wyboru” = NOT READY).
        Controller.SelectedDrive = (value & 3) switch { 0 => NoDrive, 2 => 1, _ => 0 };
        Controller.SelectedSide = (value >> 2) & 1;
        _motor = (value & 8) != 0;
        Controller.MotorOn = _motor;
    }

    public void Advance(long cycles) => Controller.Advance(cycles);

    /// <summary>Polecenie 0xD0, napęd 0, strona 0, silnik wył.</summary>
    public void Reset()
    {
        Controller.Reset();
        Controller.Out(0, 0xD0);
        _motor = false;
        Controller.MotorOn = false;
    }
}
