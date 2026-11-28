using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// Beta 128 disk interface (TR-DOS) as built into the Pentagon, following Fuse 1.6.0.
/// Its ROM replaces 48 BASIC when the CPU fetches an instruction from $3Dxx and leaves on the first fetch
/// from RAM (z80/z80_ops.c). The WD1793 ports $1F/$3F/$5F/$7F and the system port $FF are decoded on the
/// low address byte and exist only while that ROM is paged (peripherals/disk/beta.c, machines_periph.c).
/// </summary>
public sealed class ZxBetaDisk : IZ80OpcodeFetchObserver
{
    public const int RomLength = 16_384;
    public const int DriveCount = 4;

    private readonly byte[] _rom;
    private readonly Wd1793 _fdc;
    private ZxMemory? _memory;

    public ZxBetaDisk(byte[] trdosRom, long cpuClockHz)
    {
        ArgumentNullException.ThrowIfNull(trdosRom);
        if (trdosRom.Length != RomLength)
        {
            throw new ArgumentException($"The TR-DOS ROM must be {RomLength} bytes, got {trdosRom.Length}.", nameof(trdosRom));
        }

        _rom = (byte[])trdosRom.Clone();
        // Double density at 250 kbit/s (32 us per byte), 300 rpm, 4 ms index pulse.
        _fdc = new Wd1793(
            byteCycles: (int)(cpuClockHz * 32 / 1_000_000),
            cpuClockHz: cpuClockHz,
            indexCyclesPerRevolution: cpuClockHz / 5,
            indexPulseCycles: cpuClockHz / 250,
            doubleDensity: true);
    }

    public bool IsPaged { get; private set; }

    internal void Connect(ZxMemory? memory)
    {
        _memory?.SetShadowRom(null);
        _memory = memory;
        SetPaged(IsPaged);
    }

    /// <summary>Queued so that it is safe to call from the UI thread; applied on the next tick.</summary>
    public void Insert(int drive, IDiskImage? image) => _fdc.QueueMedia(drive, image);

    /// <summary>
    /// Reset leaves the machine in its own ROM, so it shows the 128 menu with the TR-DOS entry. Fuse instead
    /// starts with the Beta ROM paged (machines/pentagon.c); with the 5.03 ROM used here that path ends in
    /// 48 BASIC with a blank screen.
    /// </summary>
    public void Reset()
    {
        _fdc.Reset();
        SetPaged(false);
    }

    public void Unpage() => SetPaged(false);

    public void Tick(long cycles) => _fdc.Advance(cycles);

    public void BeforeOpcodeFetch(ushort address)
    {
        // Both traps work only while 48 BASIC is the selected ROM.
        if (_memory is null || _memory.RomBank != 1 || _memory.SpecialMode)
        {
            return;
        }

        if (IsPaged)
        {
            if (address >= 0x4000)
            {
                SetPaged(false);
            }
        }
        else if ((address & 0xFF00) == 0x3D00)
        {
            SetPaged(true);
        }
    }

    public void AfterOpcodeFetch(ushort address)
    {
    }

    public bool TryRead(ushort port, out byte value)
    {
        int low = port & 0xFF;
        if (IsPaged && low == 0xFF)
        {
            // Reading the status register clears INTRQ, so the line is sampled without touching it.
            value = (byte)((_fdc.InterruptRequest ? 0x80 : 0) | (_fdc.Drq ? 0x40 : 0));
            return true;
        }

        if (IsPaged && (low & 0x9F) == 0x1F)
        {
            value = _fdc.In((ushort)(low >> 5));
            return true;
        }

        value = 0xFF;
        return false;
    }

    public bool TryWrite(ushort port, byte value)
    {
        int low = port & 0xFF;
        if (IsPaged && low == 0xFF)
        {
            // Bit 2 low resets the controller; bits 0-1 select the drive; bit 4 low selects side 1.
            if ((value & 0x04) == 0)
            {
                _fdc.Reset();
            }

            _fdc.SelectedDrive = value & 3;
            _fdc.SelectedSide = (value & 0x10) != 0 ? 0 : 1;
            return true;
        }

        if (IsPaged && (low & 0x9F) == 0x1F)
        {
            _fdc.Out((ushort)(low >> 5), value);
            return true;
        }

        return false;
    }

    private void SetPaged(bool paged)
    {
        IsPaged = paged;
        _memory?.SetShadowRom(paged ? _rom : null);
    }
}
