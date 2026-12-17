namespace WpfApp4.Emu.Machines.Apple2;

public sealed record Apple2LanguageCardState(byte[] Bank0, byte[] Bank1, byte[] Common, bool Bank1Selected,
    bool WriteEnabled, bool Prewrite, bool ReadsMemory);

/// <summary>16 KiB Language Card RAM without the optional Apple Autostart ROM.</summary>
public sealed class Apple2LanguageCard : IApple2BankedRamCard
{
    private readonly byte[] _bank0 = new byte[0x1000];
    private readonly byte[] _bank1 = new byte[0x1000];
    private readonly byte[] _common = new byte[0x2000];
    private bool _bank1Selected;
    private bool _writeEnabled;
    private bool _prewrite;

    public string Name => "16 KiB Language Card (RAM)";
    public bool HasSlotRom => false;
    public Apple2LanguageCardState CaptureState() => new(_bank0.ToArray(), _bank1.ToArray(), _common.ToArray(),
        _bank1Selected, _writeEnabled, _prewrite, ReadsMemory);

    public void RestoreState(Apple2LanguageCardState state)
    {
        ValidateState(state);
        state.Bank0.CopyTo(_bank0, 0);
        state.Bank1.CopyTo(_bank1, 0);
        state.Common.CopyTo(_common, 0);
        _bank1Selected = state.Bank1Selected;
        _writeEnabled = state.WriteEnabled;
        _prewrite = state.Prewrite;
        ReadsMemory = state.ReadsMemory;
    }

    public static void ValidateState(Apple2LanguageCardState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.Bank0 is not { Length: 0x1000 } || state.Bank1 is not { Length: 0x1000 } || state.Common is not { Length: 0x2000 })
            throw new ArgumentException("Language Card memory image has the wrong length.", nameof(state));
    }
    public bool HasExpansionRom => false;
    public byte ReadIo(uint offset) { SetMode((int)(offset & 0x0F)); return 0xFF; }
    public void WriteIo(uint offset, byte value) => SetMode((int)(offset & 0x0F));
    public byte ReadRom(uint offset) => 0xFF;
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }
    public bool ReadsMemory { get; private set; }
    public byte ReadMemory(uint address) => address < 0xE000
        ? (address >= 0xD000 ? (_bank1Selected ? _bank1 : _bank0)[address & 0x0FFF] : (byte)0xFF)
        : _common[address & 0x1FFF];

    public bool HandlesMemory(uint address) => address >= 0xD000 && ReadsMemory;

    public void WriteMemory(uint address, byte value)
    {
        if (!_writeEnabled || address < 0xD000) return;
        if (address < 0xE000) (_bank1Selected ? _bank1 : _bank0)[address & 0x0FFF] = value;
        else _common[address & 0x1FFF] = value;
    }

    public void Reset() { _bank1Selected = false; _writeEnabled = false; _prewrite = false; ReadsMemory = false; }
    public void Advance(long cycles) { }

    private void SetMode(int switchAddress)
    {
        _bank1Selected = (switchAddress & 0x08) == 0;
        bool writeSwitch = (switchAddress & 0x01) != 0;
        ReadsMemory = ((switchAddress & 0x02) != 0) == writeSwitch;
        _writeEnabled = writeSwitch && _prewrite;
        _prewrite = writeSwitch;
    }
}
