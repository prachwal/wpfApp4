using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices.GameBoy;

namespace WpfApp4.Emu.Machines.GameBoy;

public sealed record GameBoyBusSnapshot(byte[] WorkRam, byte[] HighRam, byte[] Ppu, byte[] Apu, byte[]? Cartridge,
    GameBoyInterruptState Interrupts, GameBoyTimerState Timer, GameBoyJoypadState Joypad, GameBoySerialState Serial,
    int TCyclePhase, int DmaStartup, int DmaIndex, byte DmaPage, bool DmaActive, long FrameNumber, long TotalTCycles);

/// <summary>DMG memory map and shared peripheral clock.</summary>
public sealed class GameBoyBus : IBus
{
    private readonly byte[] _workRam = new byte[0x2000];
    private readonly byte[] _highRam = new byte[0x7F];
    private int _tCyclePhase;
    private int _dmaStartup;
    private int _dmaCycle;
    private int _dmaIndex;
    private byte _dmaPage;
    private bool _dmaActive;
    private long _totalTCycles;

    public GameBoyBus(GameBoyCartridge? cartridge = null, int sampleRate = 44_100)
    {
        Cartridge = cartridge;
        Interrupts = new GameBoyInterruptController();
        Timer = new GameBoyTimer(Interrupts);
        Joypad = new GameBoyJoypad(Interrupts);
        Serial = new GameBoySerial(Interrupts);
        Ppu = new GameBoyPpu();
        Apu = new GameBoyApu(sampleRate);
    }

    public GameBoyCartridge? Cartridge { get; }
    public GameBoyInterruptController Interrupts { get; }
    public GameBoyTimer Timer { get; }
    public GameBoyJoypad Joypad { get; }
    public GameBoySerial Serial { get; }
    public GameBoyPpu Ppu { get; }
    public GameBoyApu Apu { get; }
    public long FrameNumber { get; private set; }
    public long TotalTCycles => _totalTCycles;
    public bool DmaActive => _dmaActive;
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
                _workRam[address - 0xC000] = value;
                break;
            case >= 0xE000 and <= 0xFDFF:
                _workRam[address - 0xE000] = value;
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
                    _dmaPage = value;
                    _dmaStartup = 4;
                    _dmaCycle = 0;
                    _dmaIndex = 0;
                    _dmaActive = true;
                }
                else Ppu.WriteRegister((byte)address, value);
                break;
            case >= 0xFF80 and <= 0xFFFE:
                _highRam[address - 0xFF80] = value;
                break;
            case 0xFFFF:
                Interrupts.WriteEnable(value);
                break;
        }
    }

    public void TickTCycle()
    {
        _totalTCycles++;
        Timer.Tick();
        Serial.Tick();
        Apu.Tick();
        Cartridge?.TickRtc();
        var oldLine = Ppu.Line;
        Ppu.TickDot();
        if (oldLine == 153 && Ppu.Line == 0) FrameNumber++;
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
        if (++_tCyclePhase < 4) return;
        _tCyclePhase = 0;
        TickDmaMachineCycle();
    }

    public void AdvanceTCycles(int cycles)
    {
        for (var i = 0; i < cycles; i++) TickTCycle();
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
        _tCyclePhase = _dmaStartup = _dmaCycle = _dmaIndex = 0;
        _dmaPage = 0;
        _dmaActive = false;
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
        Ppu.WriteRegister(0x47, 0xFC);
        Ppu.WriteRegister(0x40, 0x91);
    }

    public GameBoyBusSnapshot CaptureState() => new((byte[])_workRam.Clone(), (byte[])_highRam.Clone(), Ppu.CaptureState(),
        Apu.CaptureState(), Cartridge?.CaptureState(), Interrupts.CaptureState(), Timer.CaptureState(), Joypad.CaptureState(),
        Serial.CaptureState(), _tCyclePhase, _dmaStartup, _dmaIndex, _dmaPage, _dmaActive, FrameNumber, _totalTCycles);

    public void RestoreState(GameBoyBusSnapshot state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.WorkRam.Length != _workRam.Length || state.HighRam.Length != _highRam.Length
            || (state.Cartridge is null) != (Cartridge is null) || state.TCyclePhase is < 0 or > 3
            || state.DmaStartup is < 0 or > 4 || state.DmaIndex is < 0 or > 0xA0
            || state.FrameNumber < 0 || state.TotalTCycles < 0)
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
        FrameNumber = state.FrameNumber;
        _totalTCycles = state.TotalTCycles;
    }

    private byte ReadMapped(ushort address) => address switch
    {
        < 0x8000 => Cartridge?.Read(address) ?? 0xFF,
        >= 0x8000 and <= 0x9FFF => Ppu.ReadVram(address),
        >= 0xA000 and <= 0xBFFF => Cartridge?.Read(address) ?? 0xFF,
        >= 0xC000 and <= 0xDFFF => _workRam[address - 0xC000],
        >= 0xE000 and <= 0xFDFF => _workRam[address - 0xE000],
        >= 0xFE00 and <= 0xFE9F => Ppu.ReadOam(address),
        >= 0xFEA0 and <= 0xFEFF => 0xFF,
        0xFF00 => Joypad.Read(),
        0xFF01 => Serial.ReadData(),
        0xFF02 => Serial.ReadControl(),
        >= 0xFF04 and <= 0xFF07 => Timer.Read(address),
        0xFF0F => Interrupts.ReadRequest(),
        >= 0xFF10 and <= 0xFF3F => Apu.ReadRegister(address),
        >= 0xFF40 and <= 0xFF4B => Ppu.ReadRegister((byte)address),
        >= 0xFF80 and <= 0xFFFE => _highRam[address - 0xFF80],
        0xFFFF => Interrupts.ReadEnable(),
        _ => 0xFF
    };

    private byte ReadDma(ushort address)
    {
        var active = _dmaActive;
        _dmaActive = false;
        var value = ReadMapped(address);
        _dmaActive = active;
        return value;
    }

    private void TickDmaMachineCycle()
    {
        if (!_dmaActive) return;
        if (_dmaStartup > 0) { _dmaStartup--; return; }
        if (++_dmaCycle < 1) return;
        _dmaCycle = 0;
        var source = (ushort)((_dmaPage << 8) | _dmaIndex);
        Ppu.WriteOamDma(_dmaIndex, ReadDma(source));
        if (++_dmaIndex == 0xA0) _dmaActive = false;
    }
}
