namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>Saturn / Titan 128 KiB banked RAM card for Apple II slot 0 (8 banks of 16 KiB).</summary>
public sealed class Apple2Saturn128kCard : IApple2BankedRamCard
{
    public const int Slot = 0;
    public const int BankCount = 8;
    public const int BankSize = 16 * 1024;
    private readonly byte[][] _banks = new byte[BankCount][];
    private int _selectedBank;
    private bool _bank1Selected;
    private bool _writeEnabled;
    private bool _prewrite;

    public Apple2Saturn128kCard()
    {
        for (int i = 0; i < BankCount; i++) _banks[i] = new byte[BankSize];
    }

    public string Name => "Saturn 128K RAM Card (slot 0)";
    public bool HasSlotRom => false;
    public bool HasExpansionRom => false;
    public int SelectedBank => _selectedBank;
    public bool Bank1Selected => _bank1Selected;
    public bool WriteEnabled => _writeEnabled;
    public bool ReadsMemory { get; private set; }

    public byte ReadIo(uint offset) { SetMode((int)(offset & 0x0F)); return 0xFF; }
    public void WriteIo(uint offset, byte value) => SetMode((int)(offset & 0x0F));
    public byte ReadRom(uint offset) => 0xFF;
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }

    public byte ReadMemory(uint address)
    {
        if (address < 0xD000) return 0xFF;
        byte[] bank = _banks[_selectedBank];
        if (address < 0xE000)
        {
            int offset = (int)(address & 0x0FFF) + (_bank1Selected ? 0x1000 : 0x0000);
            return bank[offset];
        }
        return bank[0x2000 + (address & 0x1FFF)];
    }

    public void WriteMemory(uint address, byte value)
    {
        if (!_writeEnabled || address < 0xD000) return;
        byte[] bank = _banks[_selectedBank];
        if (address < 0xE000)
        {
            int offset = (int)(address & 0x0FFF) + (_bank1Selected ? 0x1000 : 0x0000);
            bank[offset] = value;
        }
        else
        {
            bank[0x2000 + (address & 0x1FFF)] = value;
        }
    }

    public void Reset()
    {
        _selectedBank = 0;
        _bank1Selected = false;
        _writeEnabled = false;
        _prewrite = false;
        ReadsMemory = false;
    }

    public void Advance(long cycles) { }

    private void SetMode(int switchAddress)
    {
        if ((switchAddress & 0x04) != 0)
        {
            // Saturn 128K bank select ($C084-$C087, $C08C-$C08F): A3 selects upper 4 banks, A1..A0 select 0..3.
            _selectedBank = ((switchAddress & 0x08) >> 1) | (switchAddress & 0x03);
            return;
        }

        _bank1Selected = (switchAddress & 0x08) == 0;
        bool writeSwitch = (switchAddress & 0x01) != 0;
        ReadsMemory = ((switchAddress & 0x02) != 0) == writeSwitch;
        _writeEnabled = writeSwitch && _prewrite;
        _prewrite = writeSwitch;
    }
}
