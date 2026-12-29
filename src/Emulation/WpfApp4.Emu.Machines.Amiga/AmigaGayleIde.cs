using System.Text;

namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaGayleIdeSnapshot(
    byte Error, byte Features, byte SectorCount, byte SectorNumber,
    byte CylinderLow, byte CylinderHigh, byte DriveHead, byte Status,
    byte DeviceControl, byte GayleIntReq, byte GayleIntEna, byte GayleConfig,
    byte GayleIdShift, ushort WordIndex, ushort WordsRemaining, byte SectorsRemaining,
    bool Writing, byte[] SectorBuffer);

/// <summary>
/// Amiga Gayle IDE controller ($DA0000-$DAFFFF and ID register at $DE1000) backed by <see cref="AmigaHardDisk"/>.
/// Allows Kickstart 2.05 (37.350+) / 3.1 scsi.device to detect the controller, identify the HDF drive, and
/// read/write 512-byte sectors using CHS or LBA28 addressing.
/// </summary>
public sealed class AmigaGayleIde
{
    public const uint IdeStart = 0xDA0000;
    public const uint IdeEnd = 0xDB0000;
    public const uint GayleIdAddress = 0xDE1000;

    private const byte GayleIdValue = 0xD0; // Standard A600/A1200 Gayle ID
    private const byte StatusReady = 0x40;
    private const byte StatusSeekComplete = 0x10;
    private const byte StatusDataRequest = 0x08;
    private const byte StatusError = 0x01;
    private const byte IntIdeBit = 0x80;

    private readonly byte[] _sectorBuffer = new byte[AmigaHardDisk.SectorBytes];
    private byte _error, _features, _sectorCount = 1, _sectorNumber = 1;
    private byte _cylinderLow, _cylinderHigh, _driveHead = 0xA0;
    private byte _status = StatusReady | StatusSeekComplete;
    private byte _deviceControl, _gayleIntReq, _gayleIntEna, _gayleConfig, _gayleIdShift;
    private ushort _wordIndex, _wordsRemaining;
    private byte _sectorsRemaining;
    private bool _writing;

    public AmigaHardDisk Disk { get; } = new();
    public Action<bool>? IrqChanged { get; set; }
    public bool IrqAsserted => (_gayleIntReq & _gayleIntEna & IntIdeBit) != 0;
    public bool IdeIrqPending => (_gayleIntReq & IntIdeBit) != 0;
    public byte GayleIntReq => _gayleIntReq;
    public byte GayleIntEna => _gayleIntEna;

    public byte ReadGayleId()
    {
        byte bit = (byte)(((GayleIdValue << _gayleIdShift) & 0x80));
        _gayleIdShift = (byte)((_gayleIdShift + 1) & 7);
        return bit;
    }

    public void WriteGayleId() => _gayleIdShift = 0;

    public byte ReadByte(uint address)
    {
        uint offset = address & 0xFFFF;
        if (offset < 0x4000) offset &= 0x1FFF;
        uint reg = offset < 0x2000 ? offset & ~3u : offset;
        return offset switch
        {
            0x0000 => (byte)(ReadDataWord() >> 8),
            0x0001 => (byte)ReadDataWord(),
            _ => reg switch
            {
                0x0004 => _error,
                0x0008 => _sectorCount,
                0x000C => _sectorNumber,
                0x0010 => _cylinderLow,
                0x0014 => _cylinderHigh,
                0x0018 => _driveHead,
                0x001C => ReadStatus(clearIrq: true),
                0x1018 => ReadStatus(clearIrq: false),
                0x8000 => (byte)(_gayleIntReq & IntIdeBit),
                0x9000 => _gayleIntReq,
                0xA000 => _gayleIntEna,
                0xB000 => _gayleConfig,
                _ => 0xFF
            }
        };
    }

    public void WriteByte(uint address, byte value)
    {
        uint offset = address & 0xFFFF;
        if (offset < 0x4000) offset &= 0x1FFF;
        uint reg = offset < 0x2000 ? offset & ~3u : offset;
        switch (reg)
        {
            case 0x0004: _features = value; break;
            case 0x0008: _sectorCount = value; break;
            case 0x000C: _sectorNumber = value; break;
            case 0x0010: _cylinderLow = value; break;
            case 0x0014: _cylinderHigh = value; break;
            case 0x0018: _driveHead = value; break;
            case 0x001C: ExecuteCommand(value); break;
            case 0x1018:
                if ((_deviceControl & 0x04) != 0 && (value & 0x04) == 0) ResetTaskFile();
                _deviceControl = value;
                break;
            case 0x8000:
                break;
            case 0x9000:
                _gayleIntReq = (byte)(_gayleIntReq & value);
                NotifyIrq();
                break;
            case 0xA000:
                _gayleIntEna = value;
                NotifyIrq();
                break;
            case 0xB000:
                _gayleConfig = value;
                break;
        }
    }

    public ushort ReadDataWord()
    {
        if (!Disk.HasImage || (_status & StatusDataRequest) == 0 || _writing || _wordIndex >= 256)
            return 0xFFFF;
        int byteIdx = _wordIndex * 2;
        ushort word = (ushort)((_sectorBuffer[byteIdx] << 8) | _sectorBuffer[byteIdx + 1]);
        _wordIndex++;
        if (_wordsRemaining > 0) _wordsRemaining--;
        if (_wordIndex >= 256)
        {
            if (_sectorsRemaining > 1)
            {
                _sectorsRemaining--;
                IncrementAddress();
                if (!LoadCurrentSector()) return word;
                RaiseIrq();
            }
            else
            {
                _sectorsRemaining = 0;
                _status = StatusReady | StatusSeekComplete;
            }
        }
        return word;
    }

    public void WriteDataWord(ushort word)
    {
        if (!Disk.HasImage || (_status & StatusDataRequest) == 0 || !_writing || _wordIndex >= 256)
            return;
        int byteIdx = _wordIndex * 2;
        _sectorBuffer[byteIdx] = (byte)(word >> 8);
        _sectorBuffer[byteIdx + 1] = (byte)word;
        _wordIndex++;
        if (_wordsRemaining > 0) _wordsRemaining--;
        if (_wordIndex >= 256)
        {
            uint lba = CurrentLba();
            if (!Disk.WriteSector(lba, _sectorBuffer))
            {
                SetError(0x04);
                return;
            }
            if (_sectorsRemaining > 1)
            {
                _sectorsRemaining--;
                IncrementAddress();
                _wordIndex = 0;
                _wordsRemaining = 256;
                RaiseIrq();
            }
            else
            {
                _sectorsRemaining = 0;
                _writing = false;
                _status = StatusReady | StatusSeekComplete;
                RaiseIrq();
            }
        }
    }

    public void Reset()
    {
        _gayleIntReq = 0;
        _gayleIntEna = 0;
        _gayleConfig = 0;
        _gayleIdShift = 0;
        _deviceControl = 0;
        ResetTaskFile();
        NotifyIrq();
    }

    public AmigaGayleIdeSnapshot Capture() => new(
        _error, _features, _sectorCount, _sectorNumber,
        _cylinderLow, _cylinderHigh, _driveHead, _status,
        _deviceControl, _gayleIntReq, _gayleIntEna, _gayleConfig,
        _gayleIdShift, _wordIndex, _wordsRemaining, _sectorsRemaining,
        _writing, (byte[])_sectorBuffer.Clone());

    public void Restore(AmigaGayleIdeSnapshot? snapshot)
    {
        if (snapshot is null) { Reset(); return; }
        if (snapshot.SectorBuffer.Length != AmigaHardDisk.SectorBytes)
            throw new ArgumentException("Invalid Gayle IDE buffer size.", nameof(snapshot));
        _error = snapshot.Error; _features = snapshot.Features; _sectorCount = snapshot.SectorCount;
        _sectorNumber = snapshot.SectorNumber; _cylinderLow = snapshot.CylinderLow; _cylinderHigh = snapshot.CylinderHigh;
        _driveHead = snapshot.DriveHead; _status = snapshot.Status; _deviceControl = snapshot.DeviceControl;
        _gayleIntReq = snapshot.GayleIntReq; _gayleIntEna = snapshot.GayleIntEna; _gayleConfig = snapshot.GayleConfig;
        _gayleIdShift = snapshot.GayleIdShift; _wordIndex = snapshot.WordIndex; _wordsRemaining = snapshot.WordsRemaining;
        _sectorsRemaining = snapshot.SectorsRemaining; _writing = snapshot.Writing;
        snapshot.SectorBuffer.CopyTo(_sectorBuffer, 0);
        NotifyIrq();
    }

    private void ResetTaskFile()
    {
        Array.Clear(_sectorBuffer);
        _error = 0x01;
        _features = 0;
        _sectorCount = 1;
        _sectorNumber = 1;
        _cylinderLow = 0;
        _cylinderHigh = 0;
        _driveHead = 0xA0;
        _wordIndex = 0;
        _wordsRemaining = 0;
        _sectorsRemaining = 0;
        _writing = false;
        _status = Disk.HasImage ? (byte)(StatusReady | StatusSeekComplete) : (byte)0;
    }

    private byte ReadStatus(bool clearIrq)
    {
        if (clearIrq && (_gayleIntReq & IntIdeBit) != 0)
        {
            _gayleIntReq = (byte)(_gayleIntReq & ~IntIdeBit);
            NotifyIrq();
        }
        if (!Disk.HasImage) return 0;
        if (_status == 0) _status = StatusReady | StatusSeekComplete;
        return _status;
    }

    private void ExecuteCommand(byte command)
    {
        // Only master drive (device 0) is populated.
        if (!Disk.HasImage || (_driveHead & 0x10) != 0)
        {
            SetError(0x04);
            return;
        }
        _error = 0;
        _wordIndex = 0;
        _writing = false;
        switch (command)
        {
            case 0xEC: // IDENTIFY DEVICE
                BuildIdentifyBuffer();
                _sectorsRemaining = 1;
                _wordsRemaining = 256;
                _status = StatusReady | StatusSeekComplete | StatusDataRequest;
                RaiseIrq();
                break;
            case 0x20 or 0x21: // READ SECTORS
                _sectorsRemaining = _sectorCount == 0 ? (byte)255 : _sectorCount;
                if (LoadCurrentSector()) RaiseIrq();
                break;
            case 0x30 or 0x31: // WRITE SECTORS
                if (Disk.IsWriteProtected) { SetError(0x04); return; }
                _sectorsRemaining = _sectorCount == 0 ? (byte)255 : _sectorCount;
                _wordsRemaining = 256;
                _writing = true;
                _status = StatusReady | StatusSeekComplete | StatusDataRequest;
                break;
            case 0x10 or 0x40 or 0x41 or 0x91 or 0xEF or >= 0xE0 and <= 0xE7:
                _status = StatusReady | StatusSeekComplete;
                RaiseIrq();
                break;
            default:
                SetError(0x04);
                break;
        }
    }

    private bool LoadCurrentSector()
    {
        uint lba = CurrentLba();
        if (!Disk.ReadSector(lba, _sectorBuffer))
        {
            SetError(0x10); // ID not found
            return false;
        }
        _wordIndex = 0;
        _wordsRemaining = 256;
        _status = StatusReady | StatusSeekComplete | StatusDataRequest;
        return true;
    }

    private uint CurrentLba()
    {
        if ((_driveHead & 0x40) != 0) // LBA28
            return ((uint)(_driveHead & 0x0F) << 24) | ((uint)_cylinderHigh << 16) | ((uint)_cylinderLow << 8) | _sectorNumber;

        uint cylinder = ((uint)_cylinderHigh << 8) | _cylinderLow;
        uint head = (uint)(_driveHead & 0x0F);
        uint sector = _sectorNumber == 0 ? 0u : (uint)(_sectorNumber - 1);
        return ((cylinder * AmigaHardDisk.DefaultHeads) + head) * AmigaHardDisk.DefaultSectorsPerTrack + sector;
    }

    private void IncrementAddress()
    {
        uint lba = CurrentLba() + 1;
        if ((_driveHead & 0x40) != 0)
        {
            _sectorNumber = (byte)lba;
            _cylinderLow = (byte)(lba >> 8);
            _cylinderHigh = (byte)(lba >> 16);
            _driveHead = (byte)((uint)(_driveHead & 0xF0) | ((lba >> 24) & 0x0F));
            return;
        }
        uint spt = AmigaHardDisk.DefaultSectorsPerTrack;
        uint heads = AmigaHardDisk.DefaultHeads;
        uint sec = (lba % spt) + 1;
        uint tmp = lba / spt;
        uint head = tmp % heads;
        uint cyl = tmp / heads;
        _sectorNumber = (byte)sec;
        _cylinderLow = (byte)cyl;
        _cylinderHigh = (byte)(cyl >> 8);
        _driveHead = (byte)((uint)(_driveHead & 0xF0) | (head & 0x0F));
    }

    private void BuildIdentifyBuffer()
    {
        Array.Clear(_sectorBuffer);
        uint cyls = Math.Min(65535u, Disk.Cylinders);
        uint total = Disk.TotalSectors;
        PutWord(0, 0x0040); // fixed hard disk
        PutWord(1, (ushort)cyls);
        PutWord(3, AmigaHardDisk.DefaultHeads);
        PutWord(6, AmigaHardDisk.DefaultSectorsPerTrack);
        PutAscii(10, 20, "WPFAPP4-HDF0");
        PutAscii(23, 8, "1.0");
        PutAscii(27, 40, "WpfApp4 Amiga HDF");
        PutWord(49, 0x0200); // LBA supported
        PutWord(54, (ushort)cyls);
        PutWord(55, AmigaHardDisk.DefaultHeads);
        PutWord(56, AmigaHardDisk.DefaultSectorsPerTrack);
        PutWord(57, (ushort)total);
        PutWord(58, (ushort)(total >> 16));
        PutWord(60, (ushort)total);
        PutWord(61, (ushort)(total >> 16));
    }

    private void PutWord(int wordIndex, ushort value)
    {
        int i = wordIndex * 2;
        // Amiga scsi.device byte-swaps ATA IDENTIFY numeric words after reading via the 16-bit Gayle data port.
        _sectorBuffer[i] = (byte)value;
        _sectorBuffer[i + 1] = (byte)(value >> 8);
    }

    private void PutAscii(int wordIndex, int byteLength, string text)
    {
        byte[] padded = new byte[byteLength];
        padded.AsSpan().Fill((byte)' ');
        byte[] ascii = Encoding.ASCII.GetBytes(text);
        ascii.AsSpan(0, Math.Min(ascii.Length, byteLength)).CopyTo(padded);
        padded.CopyTo(_sectorBuffer, wordIndex * 2);
    }

    private void SetError(byte code)
    {
        _error = code;
        _writing = false;
        _wordsRemaining = 0;
        _sectorsRemaining = 0;
        _status = StatusReady | StatusSeekComplete | StatusError;
        RaiseIrq();
    }

    private void RaiseIrq()
    {
        if ((_deviceControl & 0x02) != 0) return; // nIEN disables IRQ
        _gayleIntReq |= IntIdeBit;
        NotifyIrq();
    }

    private void NotifyIrq() => IrqChanged?.Invoke(IrqAsserted);
}
