using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed record Apple2BusState(byte[] Ram, byte Keyboard, bool KeyboardStrobe, bool TextMode,
    bool MixedMode, bool Page2, bool HiRes, Apple2LanguageCardState? LanguageCard,
    byte[]? Paddles = null, bool[]? Annunciators = null, bool[]? Buttons = null,
    long PaddleCycles = 0, long ElapsedCycles = 0, byte[]? LatchedPaddles = null, bool PaddleTriggered = false,
    long[]? PaddleTriggerCycles = null, bool[]? PaddleTimerTriggered = null);

/// <summary>48 KiB Apple II memory, motherboard I/O, video switches and expansion slots.</summary>
public sealed class Apple2Bus : IBus
{
    public const int RamLength = 48 * 1024;
    public const int RomLength = 8 * 1024;
    private readonly byte[] _ram = new byte[RamLength];
    private readonly byte[] _rom;
    private readonly Action? _speakerClick;
    private readonly Apple2CassetteInterface _cassette;
    private byte _keyboard;
    private bool _keyboardStrobe;
    private bool _textMode = true;
    private bool _mixedMode;
    private bool _page2;
    private bool _hiRes;
    private readonly byte[] _paddles = [128, 128, 128, 128];
    private readonly bool[] _buttons = new bool[3];
    private readonly bool[] _annunciators = new bool[4];
    private readonly byte[] _latchedPaddles = new byte[4];
    private readonly long[] _paddleTriggerCycles = new long[4];
    private readonly bool[] _paddleTimerTriggered = new bool[4];
    private long _elapsedCycles;
    private Func<long>? _cycleSource;

    public Apple2Bus(byte[] rom, Apple2ExpansionBus? expansions = null, Action? speakerClick = null,
        Apple2CassetteInterface? cassette = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != RomLength) throw new ArgumentException("Apple II firmware must be 8 KiB.", nameof(rom));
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
    public bool KeyboardStrobe => _keyboardStrobe;
    public ReadOnlySpan<bool> Annunciators => _annunciators;

    public void SetCycleSource(Func<long> cycleSource) => _cycleSource = cycleSource;

    public void SetPaddle(int index, byte value) => _paddles[index] = value;
    public void SetButton(int index, bool pressed) => _buttons[index] = pressed;
    public void AdvanceCycles(long cycles) => _elapsedCycles += cycles;

    public byte[] CopyRam() => _ram.ToArray();

    public Apple2BusState CaptureState() => new(_ram.ToArray(), _keyboard, _keyboardStrobe, _textMode,
        _mixedMode, _page2, _hiRes, GetLanguageCard()?.CaptureState(), _paddles.ToArray(), _annunciators.ToArray(),
        _buttons.ToArray(), 0, CurrentCycles, _latchedPaddles.ToArray(), false,
        _paddleTriggerCycles.ToArray(), _paddleTimerTriggered.ToArray());

    public void RestoreState(Apple2BusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Ram.Length != _ram.Length) throw new ArgumentException("Apple II RAM image must be 48 KiB.", nameof(state));
        if (state.Paddles is { Length: not 4 } || state.Annunciators is { Length: not 4 }
            || state.Buttons is { Length: not 3 } || state.LatchedPaddles is { Length: not 4 }
            || state.PaddleTriggerCycles is { Length: not 4 } || state.PaddleTimerTriggered is { Length: not 4 }
            || (state.PaddleTriggerCycles is null) != (state.PaddleTimerTriggered is null))
            throw new ArgumentException("Apple II Game I/O state has the wrong length.", nameof(state));
        if ((state.LanguageCard is null) != (GetLanguageCard() is null))
            throw new ArgumentException("Language Card configuration does not match the saved state.", nameof(state));
        if (state.LanguageCard is { } savedCard && (savedCard.Bank0.Length != 0x1000 || savedCard.Bank1.Length != 0x1000 || savedCard.Common.Length != 0x2000))
            throw new ArgumentException("Language Card memory image has the wrong length.", nameof(state));
        RestoreRam(state.Ram);
        if (state.LanguageCard is { } cardState) GetLanguageCard()!.RestoreState(cardState);
        _keyboard = state.Keyboard;
        _keyboardStrobe = state.KeyboardStrobe;
        _textMode = state.TextMode;
        _mixedMode = state.MixedMode;
        _page2 = state.Page2;
        _hiRes = state.HiRes;
        Array.Fill(_paddles, (byte)128);
        state.Paddles?.CopyTo(_paddles, 0);
        Array.Clear(_annunciators);
        state.Annunciators?.CopyTo(_annunciators, 0);
        Array.Clear(_buttons);
        state.Buttons?.CopyTo(_buttons, 0);
        Array.Clear(_latchedPaddles);
        state.LatchedPaddles?.CopyTo(_latchedPaddles, 0);
        _elapsedCycles = state.ElapsedCycles;
        Array.Clear(_paddleTriggerCycles);
        Array.Clear(_paddleTimerTriggered);
        if (state.PaddleTriggerCycles is { } triggerCycles && state.PaddleTimerTriggered is { } timerTriggered)
        {
            triggerCycles.CopyTo(_paddleTriggerCycles, 0);
            timerTriggered.CopyTo(_paddleTimerTriggered, 0);
        }
        else if (state.PaddleTriggered)
        {
            Array.Fill(_paddleTriggerCycles, state.PaddleCycles);
            Array.Fill(_paddleTimerTriggered, true);
        }
    }

    public void RestoreRam(byte[] ram)
    {
        ArgumentNullException.ThrowIfNull(ram);
        if (ram.Length != _ram.Length) throw new ArgumentException("Apple II RAM image must be 48 KiB.", nameof(ram));
        ram.CopyTo(_ram, 0);
    }

    public void SendKey(byte value)
    {
        _keyboard = (byte)(value & 0x7F);
        _keyboardStrobe = true;
    }

    public byte Read(uint address)
    {
        address &= 0xFFFF;
        if (address < RamLength) return _ram[address];
        if (address >= 0xE000) return ReadRom(address);
        if (address is >= 0xC080 and <= 0xC0FF || address is >= 0xC100 and <= 0xCFFF)
            return Expansions.Read(address);
        if (address is >= 0xC000 and <= 0xC00F) return (byte)(_keyboard | (_keyboardStrobe ? 0x80 : 0));
        if (address is >= 0xC010 and <= 0xC01F)
        {
            _keyboardStrobe = false;
            return _keyboard;
        }
        if (address is >= 0xC020 and <= 0xC02F) { _cassette.ToggleOutput(); return 0xFF; }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(); return 0xFF; }
        if (address is >= 0xC050 and <= 0xC07F) return ReadGameIo(address);
        if (address >= 0xD000 && address < 0xE000) return ReadLanguageCard(address);
        return 0xFF;
    }

    public byte Peek(ushort address)
    {
        if (address < RamLength) return _ram[address];
        if (address >= 0xE000) return ReadRom(address);
        if (address is >= 0xC080 and <= 0xCFFF) return 0xFF;
        if (address is >= 0xC000 and <= 0xC00F) return (byte)(_keyboard | (_keyboardStrobe ? 0x80 : 0));
        if (address is >= 0xC050 and <= 0xC07F) return PeekGameIo(address);
        if (address is >= 0xC010 and <= 0xC01F) return (byte)(_keyboard & 0x7F);
        if (address >= 0xD000 && address < 0xE000) return ReadLanguageCard(address);
        return 0xFF;
    }

    public void Write(uint address, byte value)
    {
        address &= 0xFFFF;
        if (address < RamLength) { _ram[address] = value; return; }
        if (address is >= 0xC080 and <= 0xC0FF || address is >= 0xC100 and <= 0xCFFF) { Expansions.Write(address, value); return; }
        if (address is >= 0xC020 and <= 0xC02F) { _cassette.ToggleOutput(); return; }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(); return; }
        if (address is >= 0xC050 and <= 0xC07F) { WriteGameIo(address); return; }
        if (address >= 0xD000 && GetLanguageCard() is { } card) card.WriteMemory(address, value);
    }

    public void Reset()
    {
        _keyboardStrobe = false;
        _textMode = true;
        _mixedMode = false;
        _page2 = false;
        _hiRes = false;
        Array.Clear(_annunciators);
        _elapsedCycles = 0;
        Array.Clear(_paddleTriggerCycles);
        Array.Clear(_paddleTimerTriggered);
        Expansions.Reset();
    }

    private byte ReadLanguageCard(uint address) => GetLanguageCard() is { ReadsMemory: true } card ? card.ReadMemory(address) : (byte)0xFF;

    private byte ReadRom(uint address)
    {
        Apple2LanguageCard? card = GetLanguageCard();
        return card is { ReadsMemory: true } ? card.ReadMemory(address) : _rom[address - 0xE000];
    }

    private Apple2LanguageCard? GetLanguageCard() => Expansions.GetCard(0) as Apple2LanguageCard;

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

    private byte PaddleRead(int index) => _paddleTimerTriggered[index]
        && CurrentCycles - _paddleTriggerCycles[index] < _latchedPaddles[index] * 11L
        ? (byte)0x80 : (byte)0x00;

    private void SetAnnunciator(int index) => _annunciators[index >> 1] = (index & 1) != 0;

    private byte ReadGameIo(uint address)
    {
        if (address <= 0xC05F)
        {
            if (address <= 0xC057) SetVideoSwitch((int)(address & 7));
            else SetAnnunciator((int)(address & 7));
            return 0xFF;
        }
        if (address is 0xC060 or 0xC068) return _cassette.ReadInput();
        uint mirrored = address is >= 0xC069 and <= 0xC06F ? address - 8 : address;
        if (mirrored is >= 0xC061 and <= 0xC063) return (byte)(_buttons[(int)(mirrored - 0xC061)] ? 0x80 : 0);
        if (mirrored is >= 0xC064 and <= 0xC067) return PaddleRead((int)(mirrored - 0xC064));
        if (address >= 0xC070) TriggerPaddles();
        return 0xFF;
    }

    private byte PeekGameIo(uint address)
    {
        if (address is 0xC060 or 0xC068) return _cassette.ReadInput();
        uint mirrored = address is >= 0xC069 and <= 0xC06F ? address - 8 : address;
        return mirrored is >= 0xC061 and <= 0xC063 ? (byte)(_buttons[(int)(mirrored - 0xC061)] ? 0x80 : 0)
            : mirrored is >= 0xC064 and <= 0xC067 ? PaddleRead((int)(mirrored - 0xC064)) : (byte)0xFF;
    }

    private void WriteGameIo(uint address)
    {
        if (address <= 0xC05F)
        {
            if (address <= 0xC057) SetVideoSwitch((int)(address & 7));
            else SetAnnunciator((int)(address & 7));
        }
        else if (address >= 0xC070) TriggerPaddles();
    }

    private long CurrentCycles => _cycleSource?.Invoke() ?? _elapsedCycles;

    private void TriggerPaddles()
    {
        long cycles = CurrentCycles;
        for (int index = 0; index < _paddles.Length; index++)
        {
            if (_paddleTimerTriggered[index] && cycles - _paddleTriggerCycles[index] < _latchedPaddles[index] * 11L) continue;
            _latchedPaddles[index] = _paddles[index];
            _paddleTriggerCycles[index] = cycles;
            _paddleTimerTriggered[index] = true;
        }
    }
}
