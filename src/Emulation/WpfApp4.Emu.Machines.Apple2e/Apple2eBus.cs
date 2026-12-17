using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Machines.Apple2;

namespace WpfApp4.Emu.Machines.Apple2e;

/// <summary>128 KiB Apple IIe MMU, soft switches, built-in Language Card, internal Cx/C8 ROM and slots 1-7.</summary>
public sealed class Apple2eBus : IBus
{
    public const int RamLength = 64 * 1024;
    public const int RomLength = 16 * 1024; // $C000-$FFFF
    private const long CyclesPerFrame = 17_030;
    private const long VblStartCycle = 12_480;

    private readonly byte[] _mainRam = new byte[RamLength];
    private readonly byte[] _auxRam = new byte[RamLength];
    private readonly byte[] _mainLcBank1 = new byte[0x1000];
    private readonly byte[] _auxLcBank1 = new byte[0x1000];
    private readonly byte[] _rom;
    private readonly Action<long>? _speakerClick;
    private readonly Apple2CassetteInterface _cassette;
    private readonly byte[] _paddles = [128, 128, 128, 128];
    private readonly bool[] _buttons = new bool[3];
    private readonly bool[] _annunciators = new bool[4];
    private readonly byte[] _latchedPaddles = new byte[4];
    private readonly long[] _paddleTriggerCycles = new long[4];
    private readonly bool[] _paddleTimerTriggered = new bool[4];

    private byte _keyboard;
    private bool _keyboardStrobe;
    private bool _textMode = true;
    private bool _mixedMode;
    private bool _page2;
    private bool _hiRes;

    // Apple IIe MMU state
    private bool _eightyStore;
    private bool _ramReadAux;
    private bool _ramWriteAux;
    private bool _intCxRom;
    private bool _altZp;
    private bool _slotC3Rom;
    private bool _intC8Rom;
    private bool _eightyCol;
    private bool _altCharSet;
    private bool _doubleHiRes;
    private bool _lcBank1Selected;
    private bool _lcReadRam;
    private bool _lcWriteEnabled;
    private bool _lcPrewrite;

    private long _elapsedCycles;
    private Func<long>? _cycleSource;

    public Apple2eBus(byte[] rom, Apple2ExpansionBus? expansions = null, Action<long>? speakerClick = null,
        Apple2CassetteInterface? cassette = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != RomLength) throw new ArgumentException("Apple IIe firmware must be 16 KiB.", nameof(rom));
        _rom = rom.ToArray();
        Expansions = expansions ?? new Apple2ExpansionBus();
        _speakerClick = speakerClick;
        _cassette = cassette ?? new Apple2CassetteInterface();
    }

    public Apple2ExpansionBus Expansions { get; }
    public bool TextMode => _textMode;
    public bool MixedMode => _mixedMode;
    public bool Page2 => _page2;
    public bool HiRes => _hiRes;
    public bool EightyStore => _eightyStore;
    public bool EightyColumns => _eightyCol;
    public bool AltCharSet => _altCharSet;
    public bool DoubleHiRes => _doubleHiRes && _eightyCol;
    public bool KeyboardStrobe => _keyboardStrobe;

    public void SetCycleSource(Func<long> cycleSource) => _cycleSource = cycleSource;
    public void SetPaddle(int index, byte value) => _paddles[index] = value;
    public void SetButton(int index, bool pressed) => _buttons[index] = pressed;
    public void AdvanceCycles(long cycles) => _elapsedCycles += cycles;
    public void SendKey(byte value) { _keyboard = (byte)(value & 0x7F); _keyboardStrobe = true; }

    public byte PeekMain(ushort address) => _mainRam[address];
    public byte PeekAux(ushort address) => _auxRam[address];

    public byte Read(uint address)
    {
        address &= 0xFFFF;
        if (address < 0xC000) return ReadRam((ushort)address);
        if (address >= 0xD000) return _lcReadRam ? ReadLcRam((ushort)address) : _rom[address - 0xC000];
        if (address >= 0xC100) return ReadSlotOrInternalRom((ushort)address);
        return ReadSoftSwitch((ushort)address);
    }

    public byte Peek(ushort address)
    {
        if (address < 0xC000) return ReadRam(address);
        if (address >= 0xD000) return _lcReadRam ? ReadLcRam(address) : _rom[address - 0xC000];
        if (address >= 0xC100) return _intCxRom ? _rom[address - 0xC000] : (byte)0xFF;
        return address is >= 0xC000 and <= 0xC00F ? (byte)(_keyboard | (_keyboardStrobe ? 0x80 : 0)) : (byte)0xFF;
    }

    public void Write(uint address, byte value)
    {
        address &= 0xFFFF;
        if (address < 0xC000) { WriteRam((ushort)address, value); return; }
        if (address >= 0xD000) { if (_lcWriteEnabled) WriteLcRam((ushort)address, value); return; }
        if (address >= 0xC100)
        {
            if (address == 0xCFFF) _intC8Rom = false;
            if (!_intCxRom && !(address is >= 0xC300 and <= 0xC3FF && !_slotC3Rom) && !_intC8Rom)
                Expansions.Write(address, value);
            return;
        }
        WriteSoftSwitch((ushort)address, value);
    }

    public void Reset()
    {
        _keyboardStrobe = false;
        _textMode = true;
        _mixedMode = false;
        _page2 = false;
        _hiRes = false;
        _eightyStore = false;
        _ramReadAux = false;
        _ramWriteAux = false;
        _intCxRom = false;
        _altZp = false;
        _slotC3Rom = false;
        _intC8Rom = false;
        _eightyCol = false;
        _altCharSet = false;
        _doubleHiRes = false;
        _lcBank1Selected = false;
        _lcReadRam = false;
        _lcWriteEnabled = false;
        _lcPrewrite = false;
        Array.Clear(_annunciators);
        _elapsedCycles = 0;
        Array.Clear(_paddleTriggerCycles);
        Array.Clear(_paddleTimerTriggered);
        Expansions.Reset();
    }

    private byte ReadRam(ushort address)
    {
        if (address < 0x0200) return (_altZp ? _auxRam : _mainRam)[address];
        if (_eightyStore)
        {
            if (address is >= 0x0400 and <= 0x07FF) return (_page2 ? _auxRam : _mainRam)[address];
            if (_hiRes && address is >= 0x2000 and <= 0x3FFF) return (_page2 ? _auxRam : _mainRam)[address];
        }
        return (_ramReadAux ? _auxRam : _mainRam)[address];
    }

    private void WriteRam(ushort address, byte value)
    {
        if (address < 0x0200) { (_altZp ? _auxRam : _mainRam)[address] = value; return; }
        if (_eightyStore)
        {
            if (address is >= 0x0400 and <= 0x07FF) { (_page2 ? _auxRam : _mainRam)[address] = value; return; }
            if (_hiRes && address is >= 0x2000 and <= 0x3FFF) { (_page2 ? _auxRam : _mainRam)[address] = value; return; }
        }
        (_ramWriteAux ? _auxRam : _mainRam)[address] = value;
    }

    private byte ReadLcRam(ushort address)
    {
        if (address < 0xE000 && _lcBank1Selected)
            return (_altZp ? _auxLcBank1 : _mainLcBank1)[address & 0x0FFF];
        return (_altZp ? _auxRam : _mainRam)[address];
    }

    private void WriteLcRam(ushort address, byte value)
    {
        if (address < 0xE000 && _lcBank1Selected)
        {
            (_altZp ? _auxLcBank1 : _mainLcBank1)[address & 0x0FFF] = value;
            return;
        }
        (_altZp ? _auxRam : _mainRam)[address] = value;
    }

    private byte ReadSlotOrInternalRom(ushort address)
    {
        if (_intCxRom) return _rom[address - 0xC000];
        if (address is >= 0xC300 and <= 0xC3FF && !_slotC3Rom)
        {
            _intC8Rom = true;
            return _rom[address - 0xC000];
        }
        if (address >= 0xC800 && _intC8Rom)
        {
            byte val = _rom[address - 0xC000];
            if (address == 0xCFFF) _intC8Rom = false;
            return val;
        }
        if (address == 0xCFFF) _intC8Rom = false;
        return Expansions.Read(address);
    }

    private byte ReadSoftSwitch(ushort address)
    {
        if (address <= 0xC00F) return (byte)(_keyboard | (_keyboardStrobe ? 0x80 : 0));
        if (address == 0xC010) { _keyboardStrobe = false; return _keyboard; }
        if (address is >= 0xC011 and <= 0xC01F) return ReadStatusSwitch(address);
        if (address is >= 0xC020 and <= 0xC02F) { _cassette.ToggleOutput(); return 0xFF; }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(CurrentCycles); return 0xFF; }
        if (address is >= 0xC050 and <= 0xC07F) return ReadGameIo(address);
        if (address is >= 0xC080 and <= 0xC08F) { SetLanguageCardMode(address & 0x0F); return 0xFF; }
        return Expansions.Read(address);
    }

    private void WriteSoftSwitch(ushort address, byte value)
    {
        if (address <= 0xC00F) { WriteMmuSwitch(address); return; }
        if (address is >= 0xC010 and <= 0xC01F) { _keyboardStrobe = false; return; }
        if (address is >= 0xC020 and <= 0xC02F) { _cassette.ToggleOutput(); return; }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(CurrentCycles); return; }
        if (address is >= 0xC050 and <= 0xC07F) { WriteGameIo(address); return; }
        if (address is >= 0xC080 and <= 0xC08F) { SetLanguageCardMode(address & 0x0F); return; }
        Expansions.Write(address, value);
    }

    private void WriteMmuSwitch(ushort address)
    {
        bool on = (address & 1) != 0;
        switch (address & 0x0E)
        {
            case 0x00: _eightyStore = on; break;
            case 0x02: _ramReadAux = on; break;
            case 0x04: _ramWriteAux = on; break;
            case 0x06: _intCxRom = on; break;
            case 0x08: _altZp = on; break;
            case 0x0A: _slotC3Rom = on; break;
            case 0x0C: _eightyCol = on; break;
            case 0x0E: _altCharSet = on; break;
        }
    }

    private byte ReadStatusSwitch(ushort address) => address switch
    {
        0xC011 => (byte)(!_lcBank1Selected ? 0x80 : 0),
        0xC012 => (byte)(_lcReadRam ? 0x80 : 0),
        0xC013 => (byte)(_ramReadAux ? 0x80 : 0),
        0xC014 => (byte)(_ramWriteAux ? 0x80 : 0),
        0xC015 => (byte)(_intCxRom ? 0x80 : 0),
        0xC016 => (byte)(_altZp ? 0x80 : 0),
        0xC017 => (byte)(_slotC3Rom ? 0x80 : 0),
        0xC018 => (byte)(_eightyStore ? 0x80 : 0),
        0xC019 => (byte)((CurrentCycles % CyclesPerFrame) >= VblStartCycle ? 0x80 : 0),
        0xC01A => (byte)(_textMode ? 0x80 : 0),
        0xC01B => (byte)(_mixedMode ? 0x80 : 0),
        0xC01C => (byte)(_page2 ? 0x80 : 0),
        0xC01D => (byte)(_hiRes ? 0x80 : 0),
        0xC01E => (byte)(_altCharSet ? 0x80 : 0),
        0xC01F => (byte)(_eightyCol ? 0x80 : 0),
        _ => 0x00,
    };

    private void SetLanguageCardMode(int sw)
    {
        _lcBank1Selected = (sw & 0x08) != 0;
        bool writeSwitch = (sw & 0x01) != 0;
        _lcReadRam = ((sw & 0x02) != 0) == writeSwitch;
        _lcWriteEnabled = writeSwitch && _lcPrewrite;
        _lcPrewrite = writeSwitch;
    }

    private void SetVideoSwitch(int index)
    {
        switch (index)
        {
            case 0: _textMode = false; break;
            case 1: _textMode = true; break;
            case 2: _mixedMode = false; break;
            case 3: _mixedMode = true; break;
            case 4: _page2 = false; break;
            case 5: _page2 = true; break;
            case 6: _hiRes = false; break;
            case 7: _hiRes = true; break;
        }
    }

    private void SetAnnunciator(int index)
    {
        int num = index >> 1;
        bool on = (index & 1) != 0;
        _annunciators[num] = on;
        if (num == 3) _doubleHiRes = !on;
    }

    private byte ReadGameIo(ushort address)
    {
        if (address <= 0xC05F)
        {
            if (address <= 0xC057) SetVideoSwitch(address & 7);
            else SetAnnunciator(address & 7);
            return 0xFF;
        }
        if (address is 0xC060 or 0xC068) return _cassette.ReadInput();
        uint mirrored = address is >= 0xC069 and <= 0xC06F ? (uint)address - 8 : address;
        if (mirrored is >= 0xC061 and <= 0xC063) return (byte)(_buttons[(int)(mirrored - 0xC061)] ? 0x80 : 0);
        if (mirrored is >= 0xC064 and <= 0xC067) return PaddleRead((int)(mirrored - 0xC064));
        if (address >= 0xC070) TriggerPaddles();
        return 0xFF;
    }

    private void WriteGameIo(ushort address)
    {
        if (address <= 0xC05F)
        {
            if (address <= 0xC057) SetVideoSwitch(address & 7);
            else SetAnnunciator(address & 7);
        }
        else if (address >= 0xC070) TriggerPaddles();
    }

    private byte PaddleRead(int index) => _paddleTimerTriggered[index]
        && CurrentCycles - _paddleTriggerCycles[index] < _latchedPaddles[index] * 11L
        ? (byte)0x80 : (byte)0x00;

    private long CurrentCycles => _cycleSource?.Invoke() ?? _elapsedCycles;

    private void TriggerPaddles()
    {
        long cycles = CurrentCycles;
        for (int i = 0; i < _paddles.Length; i++)
        {
            if (_paddleTimerTriggered[i] && cycles - _paddleTriggerCycles[i] < _latchedPaddles[i] * 11L) continue;
            _latchedPaddles[i] = _paddles[i];
            _paddleTriggerCycles[i] = cycles;
            _paddleTimerTriggered[i] = true;
        }
    }
}
