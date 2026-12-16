using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

public sealed record Apple2BusState(byte[] Ram, byte Keyboard, bool KeyboardStrobe, bool TextMode,
    bool MixedMode, bool Page2, bool HiRes, Apple2LanguageCardState? LanguageCard);

/// <summary>48 KiB Apple II memory, motherboard I/O, video switches and expansion slots.</summary>
public sealed class Apple2Bus : IBus
{
    public const int RamLength = 48 * 1024;
    public const int RomLength = 8 * 1024;
    private readonly byte[] _ram = new byte[RamLength];
    private readonly byte[] _rom;
    private readonly Action? _speakerClick;
    private byte _keyboard;
    private bool _keyboardStrobe;
    private bool _textMode = true;
    private bool _mixedMode;
    private bool _page2;
    private bool _hiRes;

    public Apple2Bus(byte[] rom, Apple2ExpansionBus? expansions = null, Action? speakerClick = null)
    {
        ArgumentNullException.ThrowIfNull(rom);
        if (rom.Length != RomLength) throw new ArgumentException("Apple II firmware must be 8 KiB.", nameof(rom));
        _rom = rom.ToArray();
        Expansions = expansions ?? new Apple2ExpansionBus();
        _speakerClick = speakerClick;
    }

    public Apple2ExpansionBus Expansions { get; }
    public bool TextMode => _textMode;
    public bool MixedMode => _mixedMode;
    public bool Page2 => _page2;
    public bool HiRes => _hiRes;
    public bool KeyboardStrobe => _keyboardStrobe;

    public byte[] CopyRam() => _ram.ToArray();

    public Apple2BusState CaptureState() => new(_ram.ToArray(), _keyboard, _keyboardStrobe, _textMode,
        _mixedMode, _page2, _hiRes, GetLanguageCard()?.CaptureState());

    public void RestoreState(Apple2BusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Ram.Length != _ram.Length) throw new ArgumentException("Apple II RAM image must be 48 KiB.", nameof(state));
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
        if (address is >= 0xC080 and <= 0xC0FF || address is >= 0xC100 and <= 0xCFFF)
            return Expansions.Read(address);
        if (address is >= 0xC000 and <= 0xC00F) return (byte)(_keyboard | (_keyboardStrobe ? 0x80 : 0));
        if (address is >= 0xC010 and <= 0xC01F)
        {
            _keyboardStrobe = false;
            return _keyboard;
        }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(); return 0xFF; }
        if (address is >= 0xC050 and <= 0xC057) { SetVideoSwitch((int)(address & 7)); return 0xFF; }
        if (address >= 0xD000 && address < 0xE000) return ReadLanguageCard(address);
        if (address >= 0xE000)
        {
            Apple2LanguageCard? card = GetLanguageCard();
            return card is { ReadsMemory: true } ? card.ReadMemory(address) : _rom[address - 0xE000];
        }
        return 0xFF;
    }

    public byte Peek(ushort address)
    {
        if (address < RamLength) return _ram[address];
        if (address is >= 0xC080 and <= 0xCFFF) return 0xFF;
        if (address is >= 0xC000 and <= 0xC00F) return (byte)(_keyboard | (_keyboardStrobe ? 0x80 : 0));
        if (address is >= 0xC010 and <= 0xC01F) return (byte)(_keyboard & 0x7F);
        if (address >= 0xD000 && address < 0xE000) return ReadLanguageCard(address);
        if (address >= 0xE000)
        {
            Apple2LanguageCard? card = GetLanguageCard();
            return card is { ReadsMemory: true } ? card.ReadMemory(address) : _rom[address - 0xE000];
        }
        return 0xFF;
    }

    public void Write(uint address, byte value)
    {
        address &= 0xFFFF;
        if (address < RamLength) { _ram[address] = value; return; }
        if (address is >= 0xC080 and <= 0xC0FF || address is >= 0xC100 and <= 0xCFFF) { Expansions.Write(address, value); return; }
        if (address is >= 0xC030 and <= 0xC03F) { _speakerClick?.Invoke(); return; }
        if (address is >= 0xC050 and <= 0xC057)
        {
            SetVideoSwitch((int)(address & 7));
            return;
        }
        if (address >= 0xD000 && GetLanguageCard() is { } card) card.WriteMemory(address, value);
    }

    public void Reset()
    {
        _keyboardStrobe = false;
        _textMode = true;
        _mixedMode = false;
        _page2 = false;
        _hiRes = false;
        Expansions.Reset();
    }

    private byte ReadLanguageCard(uint address) => GetLanguageCard() is { ReadsMemory: true } card ? card.ReadMemory(address) : (byte)0xFF;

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
}
