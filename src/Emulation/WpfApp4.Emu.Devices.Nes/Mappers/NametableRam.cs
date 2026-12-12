namespace WpfApp4.Emu.Devices.Nes;

/// <summary>
/// Nametable RAM and the table-to-page map (nesdev wiki "Mirroring"). Four KiB, so a four-screen header works; the other
/// modes point the four tables at the two 1 KiB pages. Mappers with switchable mirroring (AxROM) call <see cref="SetMirroring"/>.
/// </summary>
internal sealed class NametableRam
{
    private readonly byte[] _ram = new byte[4 * 1024];
    private readonly int[] _base = new int[4];

    internal NametableRam(NesMirroring mirroring) => SetMirroring(mirroring);

    internal void SetMirroring(NesMirroring mirroring)
    {
        for (int table = 0; table < 4; table++)
        {
            int page = mirroring switch
            {
                NesMirroring.Horizontal => table >> 1,
                NesMirroring.Vertical => table & 1,
                NesMirroring.SingleScreenLow => 0,
                NesMirroring.SingleScreenHigh => 1,
                _ => table
            };
            _base[table] = page << 10;
        }
    }

    /// <summary>Access to one 1 KiB page, for boards that pick the source of each table themselves (VRC6, Namco 163, MMC5).</summary>
    internal byte ReadPage(int page, ushort address) => _ram[(page << 10) | (address & 0x3FF)];

    internal void WritePage(int page, ushort address, byte value) => _ram[(page << 10) | (address & 0x3FF)] = value;

    internal byte Read(ushort address) => _ram[Index(address)];

    internal void Write(ushort address, byte value) => _ram[Index(address)] = value;

    internal void CopyTo(Span<byte> destination) => _ram.AsSpan().CopyTo(destination);

    internal void CopyFrom(ReadOnlySpan<byte> source) => source.CopyTo(_ram);

    internal static int Size => 4 * 1024;

    // Address $2000-$3FFF; mirrors above $3000 fold onto the same tables.
    private int Index(ushort address) => _base[(address >> 10) & 3] | (address & 0x3FF);
}
