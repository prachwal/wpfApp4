using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed record Apple2BusState(byte[] Ram, byte Keyboard, bool KeyboardStrobe, bool TextMode,
    bool MixedMode, bool Page2, bool HiRes, Apple2LanguageCardState? LanguageCard,
    byte[]? Paddles = null, bool[]? Annunciators = null, bool[]? Buttons = null,
    long PaddleCycles = 0, long ElapsedCycles = 0, byte[]? LatchedPaddles = null, bool PaddleTriggered = false,
    long[]? PaddleTriggerCycles = null, bool[]? PaddleTimerTriggered = null, Apple2Disk2CardState? Disk2 = null,
    Apple2SilentypeState? Silentype = null, Apple2VideoScannerState? VideoScanner = null);

/// <summary>48 KiB Apple II memory, motherboard I/O, video switches and expansion slots.</summary>
public sealed class Apple2Bus : IBus
{
    public const int RamLength = 48 * 1024;
    public const int RomLength = 8 * 1024;
    public const int ExtendedRomLength = 4 * 1024;
    public const int ProgrammerAidRomLength = 2 * 1024;
    private readonly byte[] _ram = new byte[RamLength];
    private readonly byte[] _rom;
    private readonly Action<long>? _speakerClick;
    private readonly Apple2CassetteInterface _cassette;
    private readonly byte[]? _programmerAidRom;
    private readonly byte[]? _extendedRom;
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
    private Apple2VideoScanner? _videoScanner;

    public Apple2Bus(byte[] rom, Apple2ExpansionBus? expansions = null, Action<long>? speakerClick = null,
        Apple2CassetteInterface? cassette = null, byte[]? programmerAidRom = null, byte[]? extendedRom = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != RomLength) throw new ArgumentException("Apple II firmware must be 8 KiB.", nameof(rom));
        _rom = rom.ToArray();
        Expansions = expansions ?? new Apple2ExpansionBus();
        _speakerClick = speakerClick;
        _cassette = cassette ?? new Apple2CassetteInterface();
        if (programmerAidRom is not null && programmerAidRom.Length != ProgrammerAidRomLength)
            throw new ArgumentException("Apple Programmer's Aid firmware must be 2 KiB.", nameof(programmerAidRom));
        _programmerAidRom = programmerAidRom?.ToArray();
        if (extendedRom is not null && extendedRom.Length != ExtendedRomLength)
            throw new ArgumentException("Apple II Plus extended firmware must be 4 KiB.", nameof(extendedRom));
        _extendedRom = extendedRom?.ToArray();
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

    public Apple2BusState CaptureState()
    {
        SynchronizeVideo();
        return new(_ram.ToArray(), _keyboard, _keyboardStrobe, _textMode,
        _mixedMode, _page2, _hiRes, GetLanguageCard()?.CaptureState(), _paddles.ToArray(), _annunciators.ToArray(),
        _buttons.ToArray(), 0, CurrentCycles, _latchedPaddles.ToArray(), false,
        _paddleTriggerCycles.ToArray(), _paddleTimerTriggered.ToArray(), GetDisk2Card()?.CaptureState(),
        Expansions.FindCard<Apple2SilentypeCard>()?.CaptureState(), _videoScanner?.Capture());
    }

    public bool TryCopyScannedHiRes(Span<byte> destination)
    {
        return TryCopyScannedHiRes(destination, out bool mixed) && !mixed;
    }

    public bool TryCopyScannedHiRes(Span<byte> destination, out bool mixed)
    {
        SynchronizeVideo();
        mixed = false;
        return _videoScanner?.CopyCompleted(destination, out mixed) == true;
    }

    public bool TryCopyScannedHiRes(Span<byte> destination, Span<byte> textMask)
    {
        SynchronizeVideo();
        return _videoScanner?.CopyCompleted(destination, textMask) == true;
    }

    public bool TryCopyScannedHiRes(Span<byte> destination, Span<byte> textMask, Span<byte> previousBits)
    {
        SynchronizeVideo();
        return _videoScanner?.CopyCompleted(destination, textMask, previousBits) == true;
    }

    public void RestoreState(Apple2BusState state)
    {
        ValidateState(state);
        RestoreRam(state.Ram);
        if (state.LanguageCard is { } cardState) GetLanguageCard()!.RestoreState(cardState);
        if (state.Disk2 is { } disk2State) GetDisk2Card()!.RestoreState(disk2State);
        if (state.Silentype is { } silentypeState)
            Expansions.FindCard<Apple2SilentypeCard>()!.RestoreState(silentypeState);
        else Expansions.FindCard<Apple2SilentypeCard>()?.Reset();
        _videoScanner = null;
        if (state.VideoScanner is { } video)
        {
            _videoScanner = new();
            _videoScanner.Restore(video);
        }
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

    public void ValidateState(Apple2BusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Ram is not { Length: RamLength } || state.ElapsedCycles < 0 || state.PaddleCycles < 0
            || state.PaddleTriggerCycles?.Any(cycles => cycles < 0) == true)
            throw new ArgumentException("Apple II RAM or cycle state is invalid.", nameof(state));
        if (state.Paddles is { Length: not 4 } || state.Annunciators is { Length: not 4 }
            || state.Buttons is { Length: not 3 } || state.LatchedPaddles is { Length: not 4 }
            || state.PaddleTriggerCycles is { Length: not 4 } || state.PaddleTimerTriggered is { Length: not 4 }
            || (state.PaddleTriggerCycles is null) != (state.PaddleTimerTriggered is null))
            throw new ArgumentException("Apple II Game I/O state has the wrong length.", nameof(state));
        if ((state.LanguageCard is null) != (GetLanguageCard() is null))
            throw new ArgumentException("Language Card configuration does not match the saved state.", nameof(state));
        if ((state.Disk2 is null) != (GetDisk2Card() is null))
            throw new ArgumentException("Disk II configuration does not match the saved state.", nameof(state));
        if (state.Silentype is { } silentype)
        {
            if (Expansions.FindCard<Apple2SilentypeCard>() is null)
                throw new ArgumentException("Silentype configuration does not match the saved state.", nameof(state));
            Apple2SilentypeCard.ValidateState(silentype);
        }
        if (state.VideoScanner is { } video &&
            (video.Current is not { Length: Apple2VideoScanner.BytesPerLine * Apple2VideoScanner.Lines }
             || video.Completed is not { Length: Apple2VideoScanner.BytesPerLine * Apple2VideoScanner.Lines } || video.NextCycle < 0
             || video.CurrentPreviousBits is { Length: not Apple2VideoScanner.Lines }
             || video.CompletedPreviousBits is { Length: not Apple2VideoScanner.Lines }))
            throw new ArgumentException("Invalid Apple II video scanner state.", nameof(state));
        if (state.LanguageCard is { } savedCard) Apple2LanguageCard.ValidateState(savedCard);
        if (state.Disk2 is { } disk2State) GetDisk2Card()!.ValidateStateCompatibility(disk2State);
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
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(CurrentCycles); return 0xFF; }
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
        if (address < RamLength)
        {
            if (address is >= 0x0400 and < 0x0C00 or >= 0x2000 and < 0x6000) SynchronizeVideo();
            _ram[address] = value;
            return;
        }
        if (address is >= 0xC080 and <= 0xC0FF || address is >= 0xC100 and <= 0xCFFF) { Expansions.Write(address, value); return; }
        if (address is >= 0xC020 and <= 0xC02F) { _cassette.ToggleOutput(); return; }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(CurrentCycles); return; }
        if (address is >= 0xC050 and <= 0xC07F) { WriteGameIo(address); return; }
        if (address >= 0xD000 && GetBankedRamCard() is { } card) card.WriteMemory(address, value);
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
        _videoScanner = null;
        Array.Clear(_paddleTriggerCycles);
        Array.Clear(_paddleTimerTriggered);
        Expansions.Reset();
    }

    private byte ReadLanguageCard(uint address)
    {
        if (GetBankedRamCard() is { ReadsMemory: true } card) return card.ReadMemory(address);
        if (_extendedRom is not null) return _extendedRom[address - 0xD000];
        return address < 0xD800 && _programmerAidRom is { } rom ? rom[address - 0xD000] : (byte)0xFF;
    }

    private byte ReadRom(uint address)
    {
        IApple2BankedRamCard? card = GetBankedRamCard();
        return card is { ReadsMemory: true } ? card.ReadMemory(address) : _rom[address - 0xE000];
    }

    private IApple2BankedRamCard? GetBankedRamCard() => Expansions.GetCard(0) as IApple2BankedRamCard;

    private Apple2LanguageCard? GetLanguageCard() => Expansions.GetCard(0) as Apple2LanguageCard;

    private Apple2Disk2Card? GetDisk2Card() => Expansions.FindCard<Apple2Disk2Card>();

    private void SetVideoSwitch(int index)
    {
        SynchronizeVideo();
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
        if (!_textMode && _hiRes && _videoScanner is null)
        {
            _videoScanner = new();
            _videoScanner.Start(CurrentCycles);
        }
    }

    private void SynchronizeVideo() => _videoScanner?.Synchronize(CurrentCycles, _ram, !_textMode && _hiRes, _page2, _mixedMode);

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
