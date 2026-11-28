using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// ZX Interface 1: 8 KB shadow ROM, the Microdrive chain and its ports. Follows Fuse 1.6.0
/// (peripherals/if1.c, z80/z80_ops.c); see docs/emulation/zx-interface1-microdrive.md.
/// RS-232 and the ZX Net are not emulated. The instance can be unplugged and plugged back with its
/// cartridges still in the drives.
/// </summary>
public sealed class ZxInterface1 : IZ80OpcodeFetchObserver
{
    public const int RomLength = 8192;
    public const int DriveCount = 8;

    // Only A3 and A4 select the port: $E7 microdrive data, $EF control, $F7 RS-232 and network.
    private const int PortMask = 0x18;
    private const int DataPort = 0x00;
    private const int ControlPort = 0x08;
    private const int NetworkPort = 0x10;

    /// <summary>Control read with nothing on RS-232 or the network: DTR and BUSY are low.</summary>
    private const byte IdleStatus = 0xE7;

    private readonly byte[] _shadowRom = new byte[2 * RomLength];
    private readonly ZxMicrodrive[] _drives = [.. Enumerable.Range(0, DriveCount).Select(_ => new ZxMicrodrive())];
    private ZxMemory? _memory;
    private bool _commsClock;

    public ZxInterface1(ReadOnlySpan<byte> rom)
    {
        if (rom.Length != RomLength)
        {
            throw new ArgumentException($"The Interface 1 ROM must be {RomLength} bytes, got {rom.Length}.", nameof(rom));
        }

        // The 8 KB ROM appears twice in the 16 KB ROM area.
        rom.CopyTo(_shadowRom);
        rom.CopyTo(_shadowRom.AsSpan(RomLength));
    }

    public bool IsRomPaged { get; private set; }

    /// <summary>Drive numbers (1–8) whose motors are running.</summary>
    public IEnumerable<int> RunningDrives => Enumerable.Range(1, DriveCount).Where(n => _drives[n - 1].MotorOn);

    public ZxMdrCartridge? GetCartridge(int index) => _drives[index].Cartridge;

    public bool IsMotorOn(int index) => _drives[index].MotorOn;

    public void Insert(int index, ZxMdrCartridge cartridge)
    {
        ArgumentNullException.ThrowIfNull(cartridge);
        _drives[index].Insert(cartridge);
    }

    public void Eject(int index) => _drives[index].Insert(null);

    internal void Connect(ZxMemory? memory)
    {
        _memory?.SetShadowRom(null);
        _memory = memory;
        Reset();
    }

    public void Reset()
    {
        Page(false);
        _commsClock = false;
        foreach (ZxMicrodrive drive in _drives)
        {
            drive.Reset();
        }
    }

    public void BeforeOpcodeFetch(ushort address)
    {
        if (address is 0x0008 or 0x1708)
        {
            Page(true);
        }
    }

    public void AfterOpcodeFetch(ushort address)
    {
        if (address == 0x0700)
        {
            Page(false);
        }
    }

    public bool TryRead(ushort port, out byte value)
    {
        switch (port & PortMask)
        {
            case DataPort:
                value = 0xFF;
                foreach (ZxMicrodrive drive in _drives)
                {
                    value &= drive.ReadData();
                }

                return true;
            case ControlPort:
                value = IdleStatus;
                foreach (ZxMicrodrive drive in _drives)
                {
                    value &= drive.ReadStatus();
                    drive.AlignToBlock();
                }

                return true;
            case NetworkPort:
                value = 0xFF;
                return true;
            default:
                value = 0xFF;
                return false;
        }
    }

    public bool TryWrite(ushort port, byte value)
    {
        switch (port & PortMask)
        {
            case ControlPort:
                WriteControl(value);
                return true;
            case DataPort:
                foreach (ZxMicrodrive drive in _drives)
                {
                    drive.WriteData(value);
                }

                return true;
            case NetworkPort:
                return true;
            default:
                return false;
        }
    }

    // Bit 0 COMMS DATA, bit 1 COMMS CLK: the falling clock edge shifts the motor-select chain.
    private void WriteControl(byte value)
    {
        bool clock = (value & 0x02) != 0;
        if (_commsClock && !clock)
        {
            for (int i = DriveCount - 1; i > 0; i--)
            {
                _drives[i].MotorOn = _drives[i - 1].MotorOn;
            }

            _drives[0].MotorOn = (value & 0x01) == 0;
        }

        _commsClock = clock;
        foreach (ZxMicrodrive drive in _drives)
        {
            drive.AlignToBlock();
        }
    }

    private void Page(bool paged)
    {
        if (IsRomPaged == paged)
        {
            return;
        }

        IsRomPaged = paged;
        _memory?.SetShadowRom(paged ? _shadowRom : null);
    }
}
