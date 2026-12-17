using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

public sealed record ZxInterface1State(bool RomPaged, bool CommsClock, bool NetSelected, bool NetDriving,
    bool WaitingForNet, ZxMicrodriveState[] Drives);

/// <summary>
/// ZX Interface 1: 8 KB shadow ROM, the Microdrive chain and its ports. Follows Fuse 1.6.0
/// (peripherals/if1.c, z80/z80_ops.c); see docs/emulation/zx-interface1-microdrive.md.
/// The ZX Net follows the network routines of the Interface 1 ROM; see docs/emulation/zx-net.md. RS-232 is not emulated. The instance can be unplugged and plugged back with its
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
    private bool _netSelected = true;
    private bool _netDriving;
    private IZxNetLine? _netLine;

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

    public ZxInterface1State CaptureState() => new(IsRomPaged, _commsClock, _netSelected, _netDriving,
        IsWaitingForNet, [.. _drives.Select(drive => drive.CaptureState())]);

    public void RestoreState(ZxInterface1State state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Drives.Length != DriveCount) throw new InvalidDataException("Invalid Interface 1 drive count.");
        // Validate every drive before replacing any live cartridge.
        ZxMicrodrive[] restored = [.. state.Drives.Select(s => { ZxMicrodrive drive = new(); drive.RestoreState(s); return drive; })];
        restored.CopyTo(_drives, 0);
        _commsClock = state.CommsClock;
        _netSelected = state.NetSelected;
        IsWaitingForNet = state.WaitingForNet;
        DriveNet(state.NetDriving);
        Page(state.RomPaged);
    }

    /// <summary>Drive numbers (1–8) whose motors are running.</summary>
    public IEnumerable<int> RunningDrives => Enumerable.Range(1, DriveCount).Where(n => _drives[n - 1].MotorOn);

    /// <summary>
    /// The cable in the network socket, or null. Without one the station hears only itself.
    /// </summary>
    public IZxNetLine? NetLine
    {
        get => _netLine;
        set
        {
            _netLine = value;
            IsWaitingForNet = false;
            _netLine?.Drive(_netDriving);
        }
    }

    /// <summary>
    /// True after a write to $EF with WAIT (bit 5) low while the line was active: the processor must be held until the
    /// line is released. Whoever runs the machine on a cable honours it.
    /// </summary>
    public bool IsWaitingForNet { get; private set; }

    public void EndNetWait() => IsWaitingForNet = false;

    private bool IsNetActive => _netLine?.IsActive ?? _netDriving;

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
        _netSelected = true;
        IsWaitingForNet = false;
        DriveNet(false);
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
                // Bit 0 is the line: 1 while any station drives it. Bit 7 (RS-232 in) reads as with nothing plugged in.
                value = IsNetActive ? (byte)0xFF : (byte)0xFE;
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
                // While COMMS DATA is low the bit goes to the network, inverted: 0 drives the line, 1 releases it.
                if (_netSelected)
                {
                    DriveNet((value & 0x01) == 0);
                }

                return true;
            default:
                return false;
        }
    }

    private void DriveNet(bool active)
    {
        _netDriving = active;
        _netLine?.Drive(active);
    }

    // Bit 0 COMMS DATA, bit 1 COMMS CLK: the falling clock edge shifts the motor-select chain.
    // COMMS DATA also routes $F7 (0: network, 1: RS-232); bit 5 low is the network WAIT.
    private void WriteControl(byte value)
    {
        _netSelected = (value & 0x01) == 0;
        // Held once, at the write: the ROM never raises the bit again and goes on to read the line while it is active.
        IsWaitingForNet = (value & 0x20) == 0 && _netLine is { IsActive: true };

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
