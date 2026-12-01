using WpfApp4.Emu.Cpu.Z80;

namespace WpfApp4.Emu.Machines.ZxSpectrum;

/// <summary>
/// The Spectranet Ethernet card: its CPLD (paging and ports), 128 KB of AM29F010 flash, 128 KB of RAM and a W5100.
/// The card's own firmware does the protocols. Memory map of $0000-$3FFF while paged, in 4 KB pages:
/// flash page 0, window A, window B, RAM page $C0. Behaviour from spectrumero/spectranet (MIT sources) and
/// observed in Fuse peripherals/spectranet.c; no Fuse code is copied. See docs/emulation/spectranet.md.
/// </summary>
/// <remarks>
/// ponytail: the flash lives in memory only, so what the firmware saves there is gone when the application closes.
/// The CPLD is decoded on all 16 port bits (as in Fuse; the real mask was not established) and its jumper that
/// disables the traps is not emulated.
/// </remarks>
public sealed class ZxSpectranet : IZ80OpcodeFetchObserver, IDisposable
{
    public const int FlashLength = 128 * 1024;
    private const int PageSize = 0x1000;
    private const int SectorSize = 0x4000;
    private const int FlashPages = FlashLength / PageSize;
    private const int FirstNetworkPage = 0x40;
    private const int FirstRamPage = 0xC0;
    private const int FixedRamPage = 0xC0;
    private const byte NothingPage = 0xFF;
    private const byte CpldVersion = 0x03;
    private const int PollIntervalCycles = 3_500; // about 1 ms of Spectrum time

    private readonly byte[] _flash;
    private readonly byte[] _ram = new byte[32 * PageSize];
    private ZxMemory? _memory;
    private byte _pageA = NothingPage;
    private byte _pageB = NothingPage;
    private ushort _trap;
    private bool _trapHighByteNext;
    private bool _trapActive;
    private bool _controlBit7;
    private bool _pagedByPort;
    private bool _nmiRequested;
    private int _flashStep;
    private long _pollDelay;

    public ZxSpectranet(ReadOnlySpan<byte> flash, ZxW5100 network)
    {
        if (flash.Length != FlashLength) throw new ArgumentException($"The Spectranet flash image must be {FlashLength} bytes, got {flash.Length}.", nameof(flash));
        _flash = flash.ToArray();
        Network = network ?? throw new ArgumentNullException(nameof(network));
    }

    public ZxW5100 Network { get; }
    public bool IsPaged { get; private set; }
    public bool IsFlashModified { get; private set; }

    /// <summary>The NMI line of the Z80; the bus connects it.</summary>
    public Action? RaiseNmi { get; set; }

    /// <summary>Set by the bus: the last byte written to the ULA, which the CPLD lets the firmware read back.</summary>
    internal byte LastUlaWrite { get; set; }

    internal void Connect(ZxMemory? memory)
    {
        _memory?.SetLowOverlay(null);
        _memory = memory;
        SetPaged(IsPaged);
    }

    /// <summary>Power on: the card's memory is paged in, so its firmware starts instead of the ROM.</summary>
    public void Reset()
    {
        _pageA = _pageB = NothingPage;
        _trap = 0;
        _trapHighByteNext = _trapActive = _controlBit7 = _pagedByPort = _nmiRequested = false;
        _flashStep = 0;
        _pollDelay = 0;
        Network.Reset();
        SetPaged(true);
    }

    /// <summary>The card pages out; used when a snapshot replaced the running program.</summary>
    public void Unpage() => SetPaged(false);

    /// <summary>The button on the card.</summary>
    public void PressNmi() => RequestNmi();

    // The card pages in as the CPU accepts the NMI, so that its own handler runs at $0066 (Fuse z80_nmi calls
    // spectranet_nmi). The first fetch there stands for the acceptance; the instruction before it still sees the ROM.
    private void RequestNmi()
    {
        _nmiRequested = true;
        RaiseNmi?.Invoke();
    }

    public void Advance(long cycles)
    {
        _pollDelay -= cycles;
        if (_pollDelay > 0) return;
        _pollDelay = PollIntervalCycles;
        Network.Poll();
    }

    public void BeforeOpcodeFetch(ushort address)
    {
        if (_nmiRequested && address == 0x0066)
        {
            _nmiRequested = false;
            PageIn(byPort: false);
        }

        if (address == 0x0008 || (address & 0xFFF8) == 0x3FF8) PageIn(byPort: false);
        if (_trapActive && address == _trap) RequestNmi();
    }

    public void AfterOpcodeFetch(ushort address)
    {
        if (address == 0x007C) SetPaged(false);
    }

    /// <summary>$0000-$3FFF while paged.</summary>
    internal byte Read(ushort address)
    {
        int page = PageAt(address);
        int offset = address & (PageSize - 1);
        if (page < FlashPages) return _flash[page * PageSize + offset];
        if (page >= FirstRamPage && page < FirstRamPage + 32) return _ram[(page - FirstRamPage) * PageSize + offset];
        if (page >= FirstNetworkPage && page < FirstNetworkPage + 8) return Network.Read((page - FirstNetworkPage) * PageSize + offset);
        return 0xFF;
    }

    internal void Write(ushort address, byte value)
    {
        int page = PageAt(address);
        int offset = address & (PageSize - 1);
        if (page < FlashPages) WriteFlash(page * PageSize + offset, value);
        else if (page >= FirstRamPage && page < FirstRamPage + 32) _ram[(page - FirstRamPage) * PageSize + offset] = value;
        else if (page >= FirstNetworkPage && page < FirstNetworkPage + 8) Network.Write((page - FirstNetworkPage) * PageSize + offset, value);
    }

    public bool TryRead(ushort port, out byte value)
    {
        switch (port)
        {
            case 0x023B:
                // progtrap.asm: a read starts the two byte trap address again at the low byte (Fuse does not do this).
                _trapHighByteNext = false;
                value = CpldVersion;
                return true;
            case 0x033B:
                value = (byte)((LastUlaWrite & 0x07)
                    | (_trapActive ? 0x08 : 0)
                    | ((_memory?.Last7FFD & 0x08) != 0 ? 0x10 : 0)
                    | (_controlBit7 ? 0 : 0x80));
                return true;
            default:
                value = 0xFF;
                return false;
        }
    }

    public bool TryWrite(ushort port, byte value)
    {
        switch (port)
        {
            case 0x003B:
                _pageA = value;
                return true;
            case 0x013B:
                _pageB = value;
                return true;
            case 0x023B:
                _trap = _trapHighByteNext ? (ushort)((_trap & 0x00FF) | value << 8) : (ushort)((_trap & 0xFF00) | value);
                _trapHighByteNext = !_trapHighByteNext;
                return true;
            case 0x033B:
                _controlBit7 = (value & 0x80) != 0;
                _trapActive = (value & 0x08) != 0;
                if ((value & 0x01) != 0) PageIn(byPort: true);
                else if (_pagedByPort) SetPaged(false);
                return true;
            default:
                return false;
        }
    }

    public void Dispose() => Network.Dispose();

    private int PageAt(ushort address) => (address >> 12) switch
    {
        0 => 0,
        1 => _pageA,
        2 => _pageB,
        _ => FixedRamPage,
    };

    // AM29F010 data sheet: AA to x555, 55 to x2AA, then A0 (program one byte: bits can only go to 0) or
    // 80, AA, 55 and then 10 to x555 (erase the chip) or 30 to a sector (erase 16 KB). F0 resets. The chip
    // finishes at once here, so the firmware's polling of the written byte succeeds on the first read.
    private void WriteFlash(int address, byte value)
    {
        int command = address & 0x7FF;
        if (_flashStep == 3) // the byte to program, which may be F0
        {
            _flash[address] &= value;
            IsFlashModified = true;
            _flashStep = 0;
            return;
        }

        if (value == 0xF0)
        {
            _flashStep = 0;
            return;
        }

        _flashStep = _flashStep switch
        {
            0 when command == 0x555 && value == 0xAA => 1,
            1 when command == 0x2AA && value == 0x55 => 2,
            2 when command == 0x555 && value == 0xA0 => 3,
            2 when command == 0x555 && value == 0x80 => 4,
            4 when command == 0x555 && value == 0xAA => 5,
            5 when command == 0x2AA && value == 0x55 => 6,
            6 => Erase(address, command, value),
            _ => 0,
        };
    }

    private int Erase(int address, int command, byte value)
    {
        if (value == 0x30) Array.Fill(_flash, (byte)0xFF, address / SectorSize * SectorSize, SectorSize);
        else if (value == 0x10 && command == 0x555) Array.Fill(_flash, (byte)0xFF);
        else return 0;
        IsFlashModified = true;
        return 0;
    }

    private void PageIn(bool byPort)
    {
        if (IsPaged) return;
        _pagedByPort = byPort;
        SetPaged(true);
    }

    private void SetPaged(bool paged)
    {
        IsPaged = paged;
        if (!paged) _pagedByPort = false;
        _memory?.SetLowOverlay(paged ? this : null);
    }
}
