namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaHardDiskSnapshot(uint Lba, ushort DataIndex, byte Status, byte Error, byte[] Buffer);

/// <summary>
/// Hard disk image (.hdf) backing store and minimal 512-byte sector controller for Amiga IDE/SCSI expansions.
/// Provides standard HDF geometry (1 head, 32 sectors/track by default), sector read/write with dirty tracking,
/// and snapshot support. A bootable AmigaOS scsi.device / Autoconfig ROM is required for Workbench auto-mounting.
/// </summary>
public sealed class AmigaHardDisk
{
    public const int SectorBytes = 512;
    public const int DefaultSectorsPerTrack = 32;
    public const int DefaultHeads = 1;

    private const byte StatusReady = 0x40;
    private const byte StatusDataRequest = 0x08;
    private const byte StatusError = 0x01;

    public const byte CommandReadSector = 0x20;
    public const byte CommandWriteSector = 0x30;

    private readonly byte[] _buffer = new byte[SectorBytes];
    private byte[]? _image;
    private bool _writeProtected;
    private bool _dirty;
    private uint _lba;
    private ushort _dataIndex;
    private byte _status = StatusReady;
    private byte _error;

    public bool HasImage => _image is not null;
    public bool IsWriteProtected => _writeProtected;
    public bool IsDirty => _dirty;
    public uint TotalSectors => _image is null ? 0 : (uint)(_image.Length / SectorBytes);
    public uint Cylinders => TotalSectors == 0 ? 0 : TotalSectors / (DefaultHeads * DefaultSectorsPerTrack);
    public uint Lba => _lba;
    public byte Status => _status;
    public byte Error => _error;

    public void AttachImage(byte[] hdfImage, bool writeProtected = false)
    {
        ArgumentNullException.ThrowIfNull(hdfImage);
        if (hdfImage.Length == 0 || (hdfImage.Length % SectorBytes) != 0)
            throw new ArgumentException("An HDF image must be a non-empty multiple of 512 bytes.", nameof(hdfImage));
        _image = hdfImage;
        _writeProtected = writeProtected;
        _dirty = false;
        Reset();
    }

    public void EjectImage()
    {
        _image = null;
        _writeProtected = false;
        _dirty = false;
        Reset();
    }

    public byte[]? Image => _image;
    public void ClearDirty() => _dirty = false;

    public void SetLba(uint lba) => _lba = lba;

    public bool ReadSector(uint lba, Span<byte> destination)
    {
        if (destination.Length < SectorBytes) throw new ArgumentException("Destination must be at least 512 bytes.", nameof(destination));
        if (_image is null || lba >= TotalSectors) return false;
        _image.AsSpan((int)(lba * SectorBytes), SectorBytes).CopyTo(destination);
        return true;
    }

    public bool WriteSector(uint lba, ReadOnlySpan<byte> source)
    {
        if (source.Length < SectorBytes) throw new ArgumentException("Source must be at least 512 bytes.", nameof(source));
        if (_image is null || _writeProtected || lba >= TotalSectors) return false;
        source[..SectorBytes].CopyTo(_image.AsSpan((int)(lba * SectorBytes), SectorBytes));
        _dirty = true;
        return true;
    }

    public void ExecuteCommand(byte command)
    {
        _error = 0;
        _dataIndex = 0;
        switch (command)
        {
            case CommandReadSector:
                if (ReadSector(_lba, _buffer))
                    _status = (byte)(StatusReady | StatusDataRequest);
                else
                {
                    _error = 0x10; // ID not found
                    _status = (byte)(StatusReady | StatusError);
                }
                break;
            case CommandWriteSector:
                if (_image is null || _lba >= TotalSectors)
                {
                    _error = 0x10;
                    _status = (byte)(StatusReady | StatusError);
                }
                else if (_writeProtected)
                {
                    _error = 0x04; // aborted
                    _status = (byte)(StatusReady | StatusError);
                }
                else
                    _status = (byte)(StatusReady | StatusDataRequest);
                break;
            default:
                _error = 0x04;
                _status = (byte)(StatusReady | StatusError);
                break;
        }
    }

    public byte ReadDataByte()
    {
        if ((_status & StatusDataRequest) == 0 || _dataIndex >= SectorBytes) return 0xFF;
        byte value = _buffer[_dataIndex++];
        if (_dataIndex >= SectorBytes) _status = StatusReady;
        return value;
    }

    public void WriteDataByte(byte value)
    {
        if ((_status & StatusDataRequest) == 0 || _dataIndex >= SectorBytes) return;
        _buffer[_dataIndex++] = value;
        if (_dataIndex >= SectorBytes)
        {
            if (!WriteSector(_lba, _buffer))
            {
                _error = 0x04;
                _status = (byte)(StatusReady | StatusError);
            }
            else
                _status = StatusReady;
        }
    }

    public void Reset()
    {
        Array.Clear(_buffer);
        _lba = 0;
        _dataIndex = 0;
        _error = 0;
        _status = _image is null ? (byte)0 : StatusReady;
    }

    public AmigaHardDiskSnapshot Capture() => new(_lba, _dataIndex, _status, _error, (byte[])_buffer.Clone());

    public void Restore(AmigaHardDiskSnapshot? snapshot)
    {
        if (snapshot is null) { Reset(); return; }
        if (snapshot.Buffer.Length != SectorBytes) throw new ArgumentException("Invalid HDD buffer size.", nameof(snapshot));
        _lba = snapshot.Lba;
        _dataIndex = Math.Min(snapshot.DataIndex, (ushort)SectorBytes);
        _status = snapshot.Status;
        _error = snapshot.Error;
        snapshot.Buffer.CopyTo(_buffer, 0);
    }
}
