namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>Dostep magistrali C64 potrzebny napedowi dyskow do zaladowania pliku wprost do RAM.</summary>
public interface IC64LoaderBus
{
    byte Read(uint address);
    void LoadRam(int start, ReadOnlySpan<byte> data);
}
