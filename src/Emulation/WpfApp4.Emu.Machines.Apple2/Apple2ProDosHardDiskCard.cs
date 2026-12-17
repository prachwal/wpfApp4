using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.Apple2;

/// <summary>ProDOS block device hard disk controller card for slot 7.</summary>
public sealed class Apple2ProDosHardDiskCard : IApple2ExpansionCard
{
    public const int Slot = 7;
    public const int BlockSize = 512;
    public const int MaxBlocks = 65_535;
    private const byte ProDosSuccess = 0x00;
    private const byte ProDosIoError = 0x27;
    private const byte ProDosNoDevice = 0x28;
    private const byte ProDosWriteProtected = 0x2B;
    private readonly IBus _bus;
    private readonly byte[] _rom = CreateDriverRom();
    private byte[]? _blocks;
    private bool _writeProtected = true;
    private bool _dirty;
    private byte _lastStatus;

    public Apple2ProDosHardDiskCard(IBus bus)
    {
        ArgumentNullException.ThrowIfNull(bus);
        _bus = bus;
    }

    public string Name => "ProDOS Hard Disk (slot 7)";
    public bool HasSlotRom => true;
    public bool HasExpansionRom => false;
    public bool HasMedia => _blocks is not null;
    public bool IsWriteProtected => _writeProtected;
    public bool HasUnsavedChanges => _dirty;
    public int BlockCount => _blocks is null ? 0 : _blocks.Length / BlockSize;

    public void LoadImage(byte[]? image, bool writeProtected = false)
    {
        if (image is null)
        {
            _blocks = null;
            _writeProtected = true;
            _dirty = false;
            return;
        }
        if (image.Length == 0 || image.Length % BlockSize != 0 || image.Length / BlockSize > MaxBlocks)
            throw new ArgumentException("ProDOS hard disk image must be a non-empty multiple of 512 bytes up to 65,535 blocks.", nameof(image));
        _blocks = image.ToArray();
        _writeProtected = writeProtected;
        _dirty = false;
    }

    public byte[]? CopyImage() => _blocks?.ToArray();
    public void MarkSaved() => _dirty = false;

    public byte ReadIo(uint offset) => (offset & 0x0F) == 1 ? _lastStatus : (byte)0xFF;

    public void WriteIo(uint offset, byte value)
    {
        if ((offset & 0x0F) == 0) ExecuteProDosCommand();
    }

    public byte ReadRom(uint offset) => _rom[offset & 0xFF];
    public byte ReadExpansionRom(uint offset) => 0xFF;
    public void WriteExpansion(uint offset, byte value) { }
    public void Reset() => _lastStatus = ProDosSuccess;
    public void Advance(long cycles) { }

    private void ExecuteProDosCommand()
    {
        if (_blocks is null)
        {
            _lastStatus = ProDosNoDevice;
            return;
        }

        byte command = _bus.Read(0x0042);
        ushort buffer = (ushort)(_bus.Read(0x0044) | (_bus.Read(0x0045) << 8));
        ushort block = (ushort)(_bus.Read(0x0046) | (_bus.Read(0x0047) << 8));
        int blockCount = BlockCount;

        switch (command)
        {
            case 0: // Status
                _lastStatus = ProDosSuccess;
                break;
            case 1: // Read
                if (block >= blockCount)
                {
                    _lastStatus = ProDosIoError;
                    return;
                }
                int readOffset = block * BlockSize;
                for (int i = 0; i < BlockSize; i++)
                    _bus.Write((uint)(buffer + i), _blocks[readOffset + i]);
                _lastStatus = ProDosSuccess;
                break;
            case 2: // Write
                if (_writeProtected)
                {
                    _lastStatus = ProDosWriteProtected;
                    return;
                }
                if (block >= blockCount)
                {
                    _lastStatus = ProDosIoError;
                    return;
                }
                int writeOffset = block * BlockSize;
                for (int i = 0; i < BlockSize; i++)
                    _blocks[writeOffset + i] = _bus.Read(unchecked((ushort)(buffer + i)));
                _dirty = true;
                _lastStatus = ProDosSuccess;
                break;
            case 3: // Format
                if (_writeProtected)
                {
                    _lastStatus = ProDosWriteProtected;
                    return;
                }
                Array.Clear(_blocks);
                _dirty = true;
                _lastStatus = ProDosSuccess;
                break;
            default:
                _lastStatus = ProDosIoError;
                break;
        }
    }

    private static byte[] CreateDriverRom()
    {
        byte[] rom = new byte[256];
        Array.Fill(rom, (byte)0xEA);
        // ProDOS block device signature at $Cn01/$Cn03/$Cn05/$Cn07 and boot routine at $C700
        byte[] boot =
        [
            0xA2, 0x20,       // $C700: LDX #$20 ($C701=$20 signature)
            0xA0, 0x00,       // $C702: LDY #$00 ($C703=$00 signature)
            0xA2, 0x03,       // $C704: LDX #$03 ($C705=$03 signature)
            0xA9, 0x00,       // $C706: LDA #$00 ($C707=$00 signature)
            0x85, 0x46,       // STA $46 (block low = 0)
            0x85, 0x47,       // STA $47 (block high = 0)
            0x85, 0x44,       // STA $44 (buffer low = 0)
            0xA9, 0x08,       // LDA #$08
            0x85, 0x45,       // STA $45 (buffer high = $08 -> $0800)
            0xA9, 0x01,       // LDA #$01 (READ)
            0x85, 0x42,       // STA $42
            0xA9, 0x70,       // LDA #$70 (Slot 7 unit 0)
            0x85, 0x43,       // STA $43
            0x20, 0x20, 0xC7, // JSR $C720
            0xB0, 0x03,       // BCS +3 (halt/return on error)
            0x4C, 0x01, 0x08, // JMP $0801
            0x60,             // RTS
        ];
        boot.CopyTo(rom, 0);

        byte[] driver =
        [
            0x8D, 0xF0, 0xC0, // $C720: STA $C0F0 (execute command)
            0xAD, 0xF1, 0xC0, // LDA $C0F1 (read ProDOS status)
            0xF0, 0x02,       // BEQ +2
            0x38,             // SEC
            0x60,             // RTS
            0x18,             // CLC
            0x60,             // RTS
        ];
        driver.CopyTo(rom, 0x20);

        rom[0xFE] = 0x37; // Status: read + write + status + format
        rom[0xFF] = 0x20; // Driver entry at $C720
        return rom;
    }
}
