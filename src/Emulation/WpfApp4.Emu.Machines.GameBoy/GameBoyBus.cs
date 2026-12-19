using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Machines.GameBoy;

public sealed record GameBoyBusSnapshot(byte[] WorkRam, byte[] HighRam, byte[] Ppu, byte[] Apu, byte[]? Cartridge,
    GameBoyInterruptState Interrupts, GameBoyTimerState Timer, GameBoyJoypadState Joypad, GameBoySerialState Serial,
    int TCyclePhase, int DmaStartup, int DmaIndex, byte DmaPage, bool DmaActive, long FrameNumber, long TotalTCycles,
    bool IsCgb = false, byte WramBank = 0, byte Key1 = 0x7E,
    byte Hdma1 = 0, byte Hdma2 = 0, byte Hdma3 = 0, byte Hdma4 = 0,
    byte HdmaLastStatus = 0xFF, bool HdmaActive = false, int HdmaBlocksRemaining = 0,
    ushort HdmaSource = 0, ushort HdmaDest = 0x8000, int HdmaCpuStall = 0, byte? DmaPendingPage = null);

/// <summary>DMG/CGB memory map and shared peripheral clock.</summary>
public sealed class GameBoyBus : IBus
{
    private readonly bool _isCgb;
    private readonly byte[] _workRam;
    private readonly byte[] _highRam = new byte[0x7F];
    private int _tCyclePhase;
    private int _dmaStartup;
    private int _dmaIndex;
    private byte _dmaPage;
    private byte _dmaPendingPage;
    private bool _dmaActive;
    private long _totalTCycles;
    private byte _wramBankReg;
    private int _wramBankEffective = 1;
    private bool _doubleSpeed;
    private bool _prepareSpeedSwitch;
    private byte _hdma1;
    private byte _hdma2;
    private byte _hdma3;
    private byte _hdma4;
    private byte _hdmaLastStatus = 0xFF;
    private ushort _hdmaSource;
    private ushort _hdmaDest = 0x8000;
    private int _hdmaBlocksRemaining;
    private int _hdmaCpuStall;
    private bool _hdmaActive;

    public GameBoyBus(GameBoyCartridge? cartridge = null, int sampleRate = 44_100, bool isCgb = false, bool dmgCompatibility = false, bool cgbRevisionC = false)
    {
        _isCgb = isCgb;
        _workRam = new byte[isCgb ? 0x8000 : 0x2000];
        Cartridge = cartridge;
        Interrupts = new GameBoyInterruptController();
        Timer = new GameBoyTimer(Interrupts);
        Joypad = new GameBoyJoypad(Interrupts);
        Serial = new GameBoySerial(Interrupts);
        Ppu = new GameBoyPpu(isCgb, dmgCompatibility, cgbRevisionC);
        Apu = new GameBoyApu(sampleRate);
    }

    public bool IsCgb => _isCgb;
    public bool DoubleSpeed => _doubleSpeed;
    public bool SpeedSwitchArmed => _prepareSpeedSwitch;
    public int WramBank => _wramBankEffective;
    public bool HdmaActive => _hdmaActive;
    internal Func<bool>? CpuHalted { get; set; }

    public GameBoyCartridge? Cartridge { get; }
    public GameBoyInterruptController Interrupts { get; }
    public GameBoyTimer Timer { get; }
    public GameBoyJoypad Joypad { get; }
    public GameBoySerial Serial { get; }
    public GameBoyPpu Ppu { get; }
    public GameBoyApu Apu { get; }
    public long FrameNumber { get; private set; }
    public long TotalTCycles => _totalTCycles;
    public bool DmaActive => _dmaActive || _dmaStartup != 0;
    internal byte[] WorkRam => _workRam;
    internal byte[] HighRam => _highRam;
    internal void RestoreClock(long frameNumber) => FrameNumber = frameNumber;

    public byte Read(uint address) => address <= ushort.MaxValue ? Read((ushort)address) : (byte)0xFF;

    public void Write(uint address, byte value)
    {
        if (address <= ushort.MaxValue) Write((ushort)address, value);
    }

    public byte Read(ushort address)
    {
        if (Ppu.DmgCompatibility && IsColorRegister(address)) return 0xFF;
        if (DmaBlocks(address)) return 0xFF;
        return ReadMapped(address);
    }

    // OAM DMA takes OAM and the bus its source sits on (VRAM, or the external ROM/RAM bus); the other bus and FF00-FFFF
    // stay usable (Pan Docs, "OAM DMA Transfer").
    // ponytail: a conflicting read returns $FF; hardware returns the byte DMA is moving.
    private bool DmaBlocks(ushort address) => _dmaActive && address < 0xFF00
        && (address >= 0xFE00 || address is >= 0x8000 and <= 0x9FFF == _dmaPage is >= 0x80 and <= 0x9F);

    public void Write(ushort address, byte value)
    {
        if (Ppu.DmgCompatibility && IsColorRegister(address)) return;
        if (DmaBlocks(address)) return;
        switch (address)
        {
            case < 0x8000:
            case >= 0xA000 and <= 0xBFFF:
                Cartridge?.Write(address, value);
                break;
            case >= 0x8000 and <= 0x9FFF:
                Ppu.WriteVram(address, value);
                break;
            case >= 0xC000 and <= 0xDFFF:
                _workRam[WorkRamIndex(address - 0xC000)] = value;
                break;
            case >= 0xE000 and <= 0xFDFF:
                _workRam[WorkRamIndex(address - 0xE000)] = value;
                break;
            case >= 0xFE00 and <= 0xFE9F:
                Ppu.WriteOam(address, value);
                break;
            case >= 0xFEA0 and <= 0xFEFF:
                break;
            case 0xFF00:
                Joypad.Write(value);
                break;
            case 0xFF01:
                Serial.WriteData(value);
                break;
            case 0xFF02:
                Serial.WriteControl(value);
                break;
            case >= 0xFF04 and <= 0xFF07:
                Timer.Write(address, value);
                break;
            case 0xFF0F:
                Interrupts.WriteRequest(value);
                break;
            case >= 0xFF10 and <= 0xFF3F:
                Apu.WriteRegister(address, value);
                break;
            case >= 0xFF40 and <= 0xFF4B:
                if (address == 0xFF46)
                {
                    // The CPU writes FF46 during its M-cycle. At the next boundary
                    // the new transfer takes over; the old transfer runs until then.
                    // https://github.com/Gekkio/mooneye-test-suite/blob/main/acceptance/oam_dma_start.s
                    _dmaPendingPage = value;
                    _dmaStartup = 1;
                }
                else Ppu.WriteRegister((byte)address, value, _doubleSpeed);
                break;
            case 0xFF4D:
                if (_isCgb) _prepareSpeedSwitch = (value & 1) != 0;
                break;
            case 0xFF4F:
                Ppu.WriteRegister(0x4F, value);
                break;
            case 0xFF51:
                if (_isCgb) _hdma1 = value;
                break;
            case 0xFF52:
                if (_isCgb) _hdma2 = (byte)(value & 0xF0);
                break;
            case 0xFF53:
                if (_isCgb) _hdma3 = (byte)(value & 0x1F);
                break;
            case 0xFF54:
                if (_isCgb) _hdma4 = (byte)(value & 0xF0);
                break;
            case 0xFF55:
                if (_isCgb) WriteHdma5(value);
                break;
            case >= 0xFF68 and <= 0xFF6C:
                Ppu.WriteRegister((byte)address, value);
                break;
            case 0xFF70:
                if (_isCgb)
                {
                    _wramBankReg = (byte)(value & 7);
                    _wramBankEffective = _wramBankReg == 0 ? 1 : _wramBankReg;
                }
                break;
            case >= 0xFF80 and <= 0xFFFE:
                _highRam[address - 0xFF80] = value;
                break;
            case 0xFFFF:
                Interrupts.WriteEnable(value);
                break;
        }
    }

    private static bool IsColorRegister(ushort address) =>
        address is 0xFF4D or 0xFF4F or >= 0xFF51 and <= 0xFF55 or >= 0xFF68 and <= 0xFF6C or 0xFF70;

    public bool TryPerformSpeedSwitch()
    {
        if (!_isCgb || !_prepareSpeedSwitch) return false;
        _doubleSpeed = !_doubleSpeed;
        _prepareSpeedSwitch = false;
        return true;
    }

    public void TickTCycle()
    {
        if (_hdmaCpuStall > 0) _hdmaCpuStall--;
        _totalTCycles++;
        Timer.Tick();
        Serial.Tick();
        if (!_doubleSpeed || (_totalTCycles & 1) == 0)
        {
            Apu.Tick();
            Cartridge?.TickRtc();
            var oldLine = Ppu.Line;
            var oldMode = Ppu.Mode;
            Ppu.TickDot();
            if (oldLine == 153 && Ppu.Line == 0) FrameNumber++;
            // HBlank DMA waits while the CPU is halted. An enabled interrupt wakes it.
            // https://github.com/alloncm/MagenTests#vram-dma-hblank-mode
            if (_hdmaActive && oldMode != 0 && Ppu.Mode == 0 && Ppu.Line < GameBoyPpu.ScreenHeight
                && (CpuHalted?.Invoke() != true || (Interrupts.ReadEnable() & Interrupts.ReadRequest() & 0x1F) != 0))
                TransferHdmaBlock();
            if (Ppu.VBlankInterrupt)
            {
                Interrupts.Request(GameBoyInterrupt.VBlank);
                Ppu.ClearVBlankInterrupt();
            }
            if (Ppu.StatInterrupt)
            {
                Interrupts.Request(GameBoyInterrupt.LcdStat);
                Ppu.ClearStatInterrupt();
            }
        }
        if (++_tCyclePhase < 4) return;
        _tCyclePhase = 0;
        TickDmaMachineCycle();
    }

    public void AdvanceTCycles(int cycles)
    {
        for (var i = 0; i < cycles; i++) TickTCycle();
    }

    // HDMA stops the CPU for 8 normal M-cycles per block. The other
    // peripherals continue at their usual speed during this interval.
    // perf-reviewed 2026-12-19: Release 1M JP, 246.0 -> 241.4 ms after
    // bypassing the stall loop when HDMA is inactive, 0 B; runs vary.
    // https://gbdev.io/pandocs/CGB_Registers.html#transfer-timings
    internal void AdvanceCpuTCycles(int cycles)
    {
        if (!_hdmaActive && _hdmaCpuStall == 0)
        {
            AdvanceTCycles(cycles);
            return;
        }
        for (int i = 0; i < cycles; i++)
        {
            while (_hdmaCpuStall > 0) TickTCycle();
            TickTCycle();
        }
        while (_hdmaCpuStall > 0) TickTCycle();
    }

    public void Reset()
    {
        Array.Clear(_workRam);
        Array.Clear(_highRam);
        Interrupts.Reset();
        Timer.Reset();
        Joypad.Reset();
        Serial.Reset();
        Ppu.Reset();
        Apu.Reset();
        _tCyclePhase = _dmaStartup = _dmaIndex = 0;
        _dmaPage = _dmaPendingPage = 0;
        _dmaActive = false;
        _wramBankReg = 0;
        _wramBankEffective = 1;
        _doubleSpeed = false;
        _prepareSpeedSwitch = false;
        _hdma1 = _hdma2 = _hdma3 = _hdma4 = 0;
        _hdmaLastStatus = 0xFF;
        _hdmaSource = 0;
        _hdmaDest = 0x8000;
        _hdmaBlocksRemaining = 0;
        _hdmaCpuStall = 0;
        _hdmaActive = false;
        FrameNumber = _totalTCycles = 0;
        ApplyBootRomHandover();
    }

    // No boot ROM is run, so set what the DMG one leaves behind (Pan Docs, "Power Up Sequence"); the CPU registers are
    // set by Lr35902Cpu.Reset. The PPU restarts at line 0 rather than at the exact handover dot.
    private void ApplyBootRomHandover()
    {
        // DIV phase: $ABC8 in this core's convention (usually quoted as $ABCC). Mooneye boot_div-dmgABCmgb and
        // gbmicrotest poweron_div_* / timer_tima_phase_* agree only on this value.
        Timer.RestoreState(new GameBoyTimerState(0xABC8, 0, 0, 0, 0));
        Interrupts.WriteRequest((byte)GameBoyInterrupt.VBlank);
        Apu.WriteRegister(0xFF26, 0x80);
        Apu.WriteRegister(0xFF25, 0xF3);
        Apu.WriteRegister(0xFF24, 0x77);
        if (Cartridge is not null) InitializeBootVideoMemory(Cartridge);
        Ppu.WriteRegister(0x47, 0xFC);
        Ppu.WriteRegister(0x40, 0x91);
    }

    // The boot ROM expands the cartridge logo into VRAM and leaves the trademark tile there.
    // https://github.com/knightsc/ab5ebda52045b87fa1772f5824717ddf
    private void InitializeBootVideoMemory(GameBoyCartridge cartridge)
    {
        int destination = 0x8010;
        for (int address = 0x0104; address < 0x0134; address++)
        {
            byte logo = cartridge.Read((ushort)address);
            for (int shift = 4; shift >= 0; shift -= 4)
            {
                int nibble = (logo >> shift) & 15;
                byte expanded = 0;
                for (int bit = 0; bit < 4; bit++)
                    if ((nibble & (8 >> bit)) != 0) expanded |= (byte)(3 << (6 - bit * 2));
                Ppu.WriteVram((ushort)destination, expanded);
                Ppu.WriteVram((ushort)(destination + 2), expanded);
                destination += 4;
            }
        }

        ReadOnlySpan<byte> trademark = [0x3C, 0x42, 0xB9, 0xA5, 0xB9, 0xA5, 0x42, 0x3C];
        for (int row = 0; row < trademark.Length; row++)
            Ppu.WriteVram((ushort)(0x8190 + row * 2), trademark[row]);

        if (!_isCgb)
        {
            for (int tile = 1; tile <= 12; tile++)
            {
                Ppu.WriteVram((ushort)(0x9903 + tile), (byte)tile);
                Ppu.WriteVram((ushort)(0x9923 + tile), (byte)(tile + 12));
            }
            Ppu.WriteVram(0x9910, 0x19);
        }
    }

    public GameBoyBusSnapshot CaptureState() => new((byte[])_workRam.Clone(), (byte[])_highRam.Clone(), Ppu.CaptureState(),
        Apu.CaptureState(), Cartridge?.CaptureState(), Interrupts.CaptureState(), Timer.CaptureState(), Joypad.CaptureState(),
        Serial.CaptureState(), _tCyclePhase, _dmaStartup, _dmaIndex, _dmaPage, _dmaActive, FrameNumber, _totalTCycles,
        _isCgb, _wramBankReg, (byte)((_doubleSpeed ? 0x80 : 0) | 0x7E | (_prepareSpeedSwitch ? 1 : 0)),
        _hdma1, _hdma2, _hdma3, _hdma4, _hdmaLastStatus, _hdmaActive, _hdmaBlocksRemaining, _hdmaSource, _hdmaDest, _hdmaCpuStall,
        _dmaStartup != 0 ? _dmaPendingPage : null);

    public void RestoreState(GameBoyBusSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.IsCgb != _isCgb || state.WorkRam.Length != _workRam.Length || state.HighRam.Length != _highRam.Length
            || (state.Cartridge is null) != (Cartridge is null) || state.TCyclePhase is < 0 or > 3
            || state.DmaStartup is < 0 or > 4 || state.DmaIndex is < 0 or > 0xA0
            || state.FrameNumber < 0 || state.TotalTCycles < 0
            || state.WramBank > 7 || state.HdmaBlocksRemaining is < 0 or > 128
            || state.HdmaCpuStall is < 0 or > 64)
            throw new ArgumentException("Invalid Game Boy bus state.", nameof(state));

        Cartridge?.RestoreState(state.Cartridge!);
        Ppu.RestoreState(state.Ppu);
        Apu.RestoreState(state.Apu);
        Interrupts.RestoreState(state.Interrupts);
        Timer.RestoreState(state.Timer);
        Joypad.RestoreState(state.Joypad);
        Serial.RestoreState(state.Serial);
        state.WorkRam.CopyTo(_workRam, 0);
        state.HighRam.CopyTo(_highRam, 0);
        _tCyclePhase = state.TCyclePhase;
        _dmaStartup = state.DmaStartup;
        _dmaIndex = state.DmaIndex;
        _dmaPage = state.DmaPage;
        _dmaActive = state.DmaActive;
        _dmaPendingPage = state.DmaPendingPage ?? state.DmaPage;
        if (state.DmaPendingPage is null && _dmaStartup > 0)
        {
            // Older snapshots stored the pending page as the active page.
            _dmaStartup = 1;
            _dmaActive = false;
        }
        _wramBankReg = state.WramBank;
        _wramBankEffective = _isCgb ? (_wramBankReg == 0 ? 1 : _wramBankReg) : 1;
        _doubleSpeed = _isCgb && (state.Key1 & 0x80) != 0;
        _prepareSpeedSwitch = _isCgb && (state.Key1 & 0x01) != 0;
        _hdma1 = state.Hdma1;
        _hdma2 = (byte)(state.Hdma2 & 0xF0);
        _hdma3 = (byte)(state.Hdma3 & 0x1F);
        _hdma4 = (byte)(state.Hdma4 & 0xF0);
        _hdmaLastStatus = state.HdmaLastStatus;
        _hdmaActive = _isCgb && state.HdmaActive;
        _hdmaBlocksRemaining = state.HdmaBlocksRemaining;
        _hdmaCpuStall = _isCgb ? state.HdmaCpuStall : 0;
        _hdmaSource = state.HdmaSource;
        _hdmaDest = (ushort)(0x8000 | (state.HdmaDest & 0x1FFF));
        FrameNumber = state.FrameNumber;
        _totalTCycles = state.TotalTCycles;
    }

    private int WorkRamIndex(int offset) => offset < 0x1000 ? offset : (_wramBankEffective << 12) | (offset & 0x0FFF);

    private byte ReadMapped(ushort address) => address switch
    {
        < 0x8000 => Cartridge?.Read(address) ?? 0xFF,
        >= 0x8000 and <= 0x9FFF => Ppu.ReadVram(address),
        >= 0xA000 and <= 0xBFFF => Cartridge?.Read(address) ?? 0xFF,
        >= 0xC000 and <= 0xDFFF => _workRam[WorkRamIndex(address - 0xC000)],
        >= 0xE000 and <= 0xFDFF => _workRam[WorkRamIndex(address - 0xE000)],
        >= 0xFE00 and <= 0xFE9F => Ppu.ReadOam(address),
        >= 0xFEA0 and <= 0xFEFF => 0xFF,
        0xFF00 => Joypad.Read(),
        0xFF01 => Serial.ReadData(),
        0xFF02 => Serial.ReadControl(),
        >= 0xFF04 and <= 0xFF07 => Timer.Read(address),
        0xFF0F => Interrupts.ReadRequest(),
        >= 0xFF10 and <= 0xFF3F => Apu.ReadRegister(address),
        >= 0xFF40 and <= 0xFF4B => Ppu.ReadRegister((byte)address),
        0xFF4D => _isCgb ? (byte)((_doubleSpeed ? 0x80 : 0) | 0x7E | (_prepareSpeedSwitch ? 1 : 0)) : (byte)0xFF,
        0xFF4F => Ppu.ReadRegister(0x4F),
        0xFF55 => _isCgb ? ReadHdma5() : (byte)0xFF,
        >= 0xFF68 and <= 0xFF6C => Ppu.ReadRegister((byte)address),
        0xFF70 => _isCgb ? (byte)(0xF8 | _wramBankReg) : (byte)0xFF,
        >= 0xFF80 and <= 0xFFFE => _highRam[address - 0xFF80],
        0xFFFF => Interrupts.ReadEnable(),
        _ => 0xFF
    };

    private byte ReadHdma5() => _hdmaActive
        ? (byte)((_hdmaBlocksRemaining - 1) & 0x7F)
        : _hdmaLastStatus;

    private void WriteHdma5(byte value)
    {
        if (_hdmaActive && (value & 0x80) == 0)
        {
            _hdmaActive = false;
            _hdmaLastStatus = (byte)(0x80 | ((_hdmaBlocksRemaining - 1) & 0x7F));
            return;
        }

        _hdmaSource = (ushort)((_hdma1 << 8) | _hdma2);
        _hdmaDest = (ushort)(0x8000 | ((_hdma3 << 8) | _hdma4));
        var blocks = (value & 0x7F) + 1;

        if ((value & 0x80) != 0)
        {
            _hdmaBlocksRemaining = blocks;
            _hdmaActive = true;
            _hdmaLastStatus = (byte)(blocks - 1);
            return;
        }

        _hdmaActive = false;
        _hdmaBlocksRemaining = 0;
        _hdmaLastStatus = 0xFF;
        for (var block = 0; block < blocks; block++)
        {
            for (var i = 0; i < 16; i++)
            {
                Ppu.WriteVramDma(_hdmaDest, ReadDma(_hdmaSource));
                _hdmaSource++;
                _hdmaDest = (ushort)(0x8000 | ((_hdmaDest + 1) & 0x1FFF));
            }
        }
        SyncHdmaAddressRegisters();
        AdvanceTCycles(blocks * (_doubleSpeed ? 64 : 32));
    }

    private void TransferHdmaBlock()
    {
        _hdmaCpuStall = _doubleSpeed ? 64 : 32;
        for (var i = 0; i < 16; i++)
        {
            Ppu.WriteVramDma(_hdmaDest, ReadDma(_hdmaSource));
            _hdmaSource++;
            _hdmaDest = (ushort)(0x8000 | ((_hdmaDest + 1) & 0x1FFF));
        }
        SyncHdmaAddressRegisters();
        if (--_hdmaBlocksRemaining == 0)
        {
            _hdmaActive = false;
            _hdmaLastStatus = 0xFF;
        }
    }

    private void SyncHdmaAddressRegisters()
    {
        _hdma1 = (byte)(_hdmaSource >> 8);
        _hdma2 = (byte)(_hdmaSource & 0xF0);
        _hdma3 = (byte)((_hdmaDest >> 8) & 0x1F);
        _hdma4 = (byte)(_hdmaDest & 0xF0);
    }

    private byte ReadDma(ushort address)
    {
        var active = _dmaActive;
        _dmaActive = false;
        var value = ReadMapped(address);
        _dmaActive = active;
        return value;
    }

    // perf-reviewed 2026-12-19: Release 1000 x 648 T, DMA off 28.30 -> 30.21 ms,
    // on 30.86 -> 31.19 ms, best of five, 0 B. One DMA-on run measured 9.56 ms.
    private void TickDmaMachineCycle()
    {
        if (_dmaActive)
        {
            var source = (ushort)((_dmaPage << 8) | _dmaIndex);
            Ppu.WriteOamDma(_dmaIndex, ReadDma(source));
            if (++_dmaIndex == 0xA0) _dmaActive = false;
        }
        if (_dmaStartup > 0 && --_dmaStartup == 0)
        {
            _dmaPage = _dmaPendingPage;
            _dmaIndex = 0;
            _dmaActive = true;
        }
    }
}
