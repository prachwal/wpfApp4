namespace WpfApp4.Emu.Machines.Vic20;

/// <summary>Mapper Final Expansion v3.2: 512 KB Flash, 512 KB RAM i rejestry IO3.</summary>
public sealed class Vic20FinalExpansionCartridge : IVic20Cartridge
{
    private const int MemorySize = 0x80000;
    private const byte StartMode = 0x00, FlashMode = 0x20, SuperRomMode = 0x40, RomRamMode = 0x60,
        Ram1Mode = 0x80, SuperRamMode = 0xA0, Ram2Mode = 0xC0;
    private readonly byte[] _flash = Enumerable.Repeat((byte)0xFF, MemorySize).ToArray();
    private readonly byte[] _ram = new byte[MemorySize];
    private byte _registerA, _registerB, _flashState, _flashBaseState, _flashProgramByte;
    private bool _locked = true;

    public Vic20FinalExpansionCartridge(IEnumerable<(int Bank, byte[] Data)> chips)
    {
        var loaded = new bool[64];
        foreach (var (bank, data) in chips)
        {
            if (bank is < 0 or >= 64 || data.Length != 0x2000 || loaded[bank])
                throw new InvalidDataException("Final Expansion wymaga 64 pakietow Flash CHIP po 8 KB.");
            data.CopyTo(_flash, bank * 0x2000);
            loaded[bank] = true;
        }
        if (loaded.Contains(false)) throw new InvalidDataException("Final Expansion wymaga 64 pakietow Flash CHIP po 8 KB.");
    }

    public string Name => "Final Expansion";
    public string Description => "512 KB Flash + 512 KB RAM";

    public bool TryRead(ushort address, out byte value)
    {
        if (address is >= 0x9C00 and < 0xA000)
        {
            if (!IsLocked() && (address & 3) >= 2)
            {
                value = (address & 3) == 2 ? _registerA : _registerB;
                return true;
            }
            value = (byte)(address >> 8);
            return true;
        }

        if (!TryGetBlock(address, out var block, out var offset) || (IsBlockDisabled(block)))
        {
            value = 0;
            return false;
        }
        if (block == 5) _locked = true;
        value = ReadBlock(address, block, offset);
        return true;
    }

    public bool TryWrite(ushort address, byte value)
    {
        if (address is >= 0x9C00 and < 0xA000)
        {
            if (!IsLocked())
            {
                if ((address & 3) == 2) _registerA = value;
                if ((address & 3) == 3) _registerB = value;
            }
            return true;
        }
        if (!TryGetBlock(address, out var block, out var offset) || IsBlockDisabled(block)) return false;
        if (block == 5) _locked = false;
        WriteBlock(address, block, offset, value);
        return true;
    }

    public void Reset()
    {
        _registerA = 0;
        _registerB = 0;
        _locked = true;
        _flashState = _flashBaseState = 0;
        _flashProgramByte = 0;
    }

    private bool IsLocked() => (_registerB & 0x80) != 0 || ((_registerA & 0xE0) == StartMode && _locked);
    private bool IsBlockDisabled(int block) => (_registerB & (1 << (block == 5 ? 4 : block))) != 0;

    private static bool TryGetBlock(ushort address, out int block, out int offset)
    {
        if (address is >= 0x0400 and < 0x1000) { block = 0; offset = address; return true; }
        if (address is >= 0x2000 and < 0x4000) { block = 1; offset = address & 0x1FFF; return true; }
        if (address is >= 0x4000 and < 0x6000) { block = 2; offset = 0x2000 | (address & 0x1FFF); return true; }
        if (address is >= 0x6000 and < 0x8000) { block = 3; offset = 0x4000 | (address & 0x1FFF); return true; }
        if (address is >= 0xA000 and < 0xC000) { block = 5; offset = 0x6000 | (address & 0x1FFF); return true; }
        block = offset = 0;
        return false;
    }

    private int CalculateAddress(int offset, int bank)
    {
        var result = (offset & 0x1FFF) | (bank * 0x8000) | (offset & 0x6000);
        if ((_registerB & 0x20) != 0) result ^= 0x2000;
        if ((_registerB & 0x40) != 0) result ^= 0x4000;
        return result;
    }

    private byte ReadBlock(ushort address, int block, int offset)
    {
        var mode = (byte)(_registerA & 0xE0);
        if (block == 0)
        {
            if (mode is not (RomRamMode or Ram1Mode or Ram2Mode or SuperRomMode or SuperRamMode)) return (byte)(address >> 8);
            return _ram[CalculateAddress(offset, 0)];
        }

        var selected = (_registerA & (1 << block)) != 0;
        var bank = mode switch
        {
            FlashMode or SuperRomMode or SuperRamMode => _registerA & 0x0F,
            RomRamMode => selected ? 0 : 1,
            Ram1Mode => 1,
            Ram2Mode => selected ? 2 : 1,
            _ => 0
        };
        var memoryAddress = CalculateAddress(offset, bank);
        return mode switch
        {
            StartMode when block == 5 => ReadFlash(memoryAddress),
            FlashMode or SuperRomMode => ReadFlash(memoryAddress),
            RomRamMode when selected => ReadFlash(memoryAddress),
            RomRamMode or Ram1Mode or SuperRamMode or Ram2Mode => _ram[memoryAddress],
            _ => (byte)(address >> 8)
        };
    }

    private void WriteBlock(ushort address, int block, int offset, byte value)
    {
        var mode = (byte)(_registerA & 0xE0);
        if (block == 0)
        {
            if ((mode is RomRamMode or Ram1Mode or Ram2Mode) && (_registerA & 1) != 0) return;
            if (mode is RomRamMode or Ram1Mode or Ram2Mode or SuperRomMode or SuperRamMode)
                _ram[CalculateAddress(offset, 0)] = value;
            return;
        }

        var selected = (_registerA & (1 << block)) != 0;
        var bank = mode switch
        {
            FlashMode or SuperRamMode => _registerA & 0x0F,
            SuperRomMode or StartMode or Ram2Mode => 1,
            RomRamMode or Ram1Mode => selected ? 2 : 1,
            _ => 0
        };
        var memoryAddress = CalculateAddress(offset, bank);
        switch (mode)
        {
            case FlashMode: WriteFlash(memoryAddress, value); break;
            case StartMode:
            case SuperRomMode:
            case RomRamMode:
            case Ram1Mode:
            case SuperRamMode:
            case Ram2Mode: _ram[memoryAddress] = value; break;
        }
    }

    private byte ReadFlash(int address)
    {
        if (_flashState == 4) return (address & 0xFF) switch { 0 => 0x01, 1 => 0xA4, 2 => 0, _ => _flash[address] };
        if (_flashState == 5) return (byte)((_flashProgramByte ^ 0x80) | 0x20);
        return _flash[address];
    }

    private void WriteFlash(int address, byte value)
    {
        var magic1 = (address & 0x7FFF) == 0x5555;
        var magic2 = (address & 0x7FFF) == 0x2AAA;
        switch (_flashState)
        {
            case 0: if (magic1 && value == 0xAA) _flashState = 1; break;
            case 1: _flashState = magic2 && value == 0x55 ? (byte)2 : _flashBaseState; break;
            case 2 when magic1:
                if (value == 0x90) _flashState = _flashBaseState = 4;
                else if (value == 0xF0) _flashState = _flashBaseState = 0;
                else if (value == 0xA0) _flashState = 3;
                else if (value == 0x80) _flashState = 6;
                else _flashState = _flashBaseState;
                break;
            case 2: _flashState = _flashBaseState; break;
            case 3:
                var programmed = (byte)(_flash[address] & value);
                _flash[address] = programmed;
                _flashProgramByte = value;
                _flashState = programmed == value ? _flashBaseState : (byte)5;
                break;
            case 6: _flashState = magic1 && value == 0xAA ? (byte)7 : _flashBaseState; break;
            case 7: _flashState = magic2 && value == 0x55 ? (byte)8 : _flashBaseState; break;
            case 8:
                if (magic1 && value == 0x10) Array.Fill(_flash, (byte)0xFF);
                else if (value == 0x30) Array.Fill(_flash, (byte)0xFF, address & ~0xFFFF, 0x10000);
                _flashState = _flashBaseState;
                break;
            case 4 or 5:
                if (value == 0xF0) _flashState = _flashBaseState = 0;
                else if (magic1 && value == 0xAA) _flashState = 1;
                break;
        }
    }
}
