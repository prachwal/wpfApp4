using System.Diagnostics;
using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Serial;

namespace WpfApp4.Emu.Machines.Commodore;

/// <summary>
/// Stacja 1541 (urządzenie 8) na poziomie KERNAL-a: zamiast emulować magistralę IEC i drugi procesor, przechwytuje LOAD (wejście $F4A5)
/// i SAVE (wejście $F5DD) i czyta/pisze pliki wprost z obrazu D64 (albo z pojedynczego PRG, wkładanego jak dyskietka).
/// Obsługuje LOAD/SAVE przez HLE KERNAL-a oraz podstawowe kanały IEC OPEN/PRINT#/INPUT# dla plików CBM. Nie emuluje programów z własnym turbo ani procesora 1541.
/// </summary>
public sealed class C64DiskDrive : IFloppyDrive, IDevice, ICbmIecDevice
{
    private sealed class IecChannel
    {
        public string Name = string.Empty;
        public bool Writable;
        public bool Direct;
        public D64Image.FileType Type = D64Image.FileType.Seq;
        public bool Replace; // OPEN z "@": zapis zastepuje istniejacy plik
        public byte[] Data = [];
        public readonly List<byte> Written = []; // kanal zapisu: wszystkie sesje LISTEN az do CLOSE
        public bool Overflowed; // more data than the disk can hold: CLOSE stores nothing
        public int Position;
        public D64Image.Entry? Entry;
    }

    private readonly Dictionary<byte, IecChannel> _iecChannels = [];
    private readonly List<byte> _iecName = [];
    private readonly List<byte> _iecWriteData = [];
    private readonly List<byte> _iecCommand = [];
    private byte[] _iecStatus = "00, OK,00,00\r"u8.ToArray();
    private byte _iecSecondary;
    private bool _iecCollectingName;
    private bool _iecCollectingData;
    private bool _iecCollectingCommand;
    /// <summary>Komorki zerowej strony, w ktorych KERNAL maszyny przekazuje parametry LOAD/SAVE (C64/VIC-20: $B7/$BB/$BA/$B9, koniec w $AE; Plus/4: $AB/$AF/$AE/$AD).</summary>
    public sealed record LoadLayout(int NameLength, int NamePointer, int Device, int Secondary, int? EndPointer)
    {
        public static LoadLayout Cbm8Bit { get; } = new(0xB7, 0xBB, 0xBA, 0xB9, 0xAE);
        public static LoadLayout Plus4 { get; } = new(0xAB, 0xAF, 0xAE, 0xAD, null);
    }

    public const ushort LoadEntry = 0xF4A5;
    public const ushort SaveEntry = 0xF5DD;
    private static readonly FloppyFormat D64Format = new("c64-d64", "Commodore 1541 170 KB (D64)", new DiskGeometry(35, 1, 21, 256, FirstSector: 0), "*.d64;*.prg");
    private static readonly FloppyFormat G64Format = new("c64-g64", "Commodore 1541 GCR tracks (G64)", new DiskGeometry(42, 1, 21, 256, FirstSector: 0), "*.g64");
    private volatile D64Image? _image;
    private Commodore1541G64Parser.DiskImage? _g64Image;
    private string? _imagePath;
    private MediaFileVersion? _version;
    private string? _g64Path;
    private bool _writable;
    private readonly bool _allowG64;
    private long _activityUntil;
    private int _activityKind;

    private readonly int _directoryStart;
    private readonly LoadLayout _layout;
    private readonly IReadOnlyList<FloppyFormat> _formats;
    private readonly int _primaryAddress;

    /// <param name="loadEntry">Adres wejscia procedury LOAD KERNAL-a (C64: $F4A5, VIC-20: $F549, Plus/4: $F04A).</param>
    /// <param name="directoryStart">Adres, pod ktory laduje sie katalog, gdy LOAD"$",8,1 podaje adres pliku (poczatek BASIC-a maszyny).</param>
    /// <param name="layout">Uklad komorek zerowej strony dla LOAD/SAVE.</param>
    /// <param name="saveEntry">Adres wejscia procedury SAVE KERNAL-a (C64: $F5DD, VIC-20: $F675, Plus/4: $F194).</param>
    /// <param name="allowG64">Whether G64 images are accepted.</param>
    /// <param name="primaryAddress">IEC primary device address (typically 8–11).</param>
    public C64DiskDrive(ushort loadEntry = LoadEntry, int directoryStart = 0x0401, LoadLayout? layout = null, ushort saveEntry = SaveEntry, bool allowG64 = false, int primaryAddress = 8)
    {
        if (primaryAddress is < 4 or > 30) throw new ArgumentOutOfRangeException(nameof(primaryAddress));
        Entry = loadEntry;
        SaveEntryAddress = saveEntry;
        _directoryStart = directoryStart;
        _layout = layout ?? LoadLayout.Cbm8Bit;
        _allowG64 = allowG64;
        _primaryAddress = primaryAddress;
        _formats = allowG64 ? [D64Format, G64Format] : [D64Format];
    }

    /// <summary>Adres procedury LOAD, ktory przechwytuje naped.</summary>
    public ushort Entry { get; }

    /// <summary>Adres procedury SAVE, ktory przechwytuje naped.</summary>
    public ushort SaveEntryAddress { get; }

    public string Name => "C64 disk drive";
    public string Label => $"{_primaryAddress}:";
    public IReadOnlyList<FloppyFormat> Formats => _formats;
    public bool HasDisk => _image is not null || _g64Image is not null;
    /// <summary>The image file behind the disk; null for none and for a program put on a made-up disk.</summary>
    public string? ImagePath => _imagePath;
    public string? ImageName { get; private set; }
    public FloppyFormat? Format => _g64Image is not null ? G64Format : _image is null ? null : D64Format;
    public bool IsWritable => (_image is not null || _g64Image is not null) && _writable;
    public int PrimaryAddress => _primaryAddress;
    public event Action<D64Image?>? ImageChanged;
    public event Action<Commodore1541G64Parser.DiskImage?>? G64ImageChanged;
    public event Action<D64Image>? D64FlushRequested;
    public bool DataAvailable => _iecSecondary == 15 ? _iecStatusPosition < _iecStatus.Length :
        _iecChannels.TryGetValue(_iecSecondary, out var channel) && channel.Position < channel.Data.Length;
    private int _iecStatusPosition;

    public sealed record ChannelState(byte Number, string Name, bool Writable, bool Direct, D64Image.FileType Type,
        bool Replace, byte[] Data, byte[] Written, bool Overflowed, int Position, D64Image.Entry? Entry);
    public sealed record DriveState(string? Path, string? Name, string? FileHash, bool Writable, byte[]? Image,
        bool ImageDirty, ChannelState[] Channels, byte[] NameBuffer, byte[] WriteBuffer, byte[] CommandBuffer,
        byte[] Status, int StatusPosition, byte Secondary, bool CollectingName, bool CollectingData, bool CollectingCommand);

    public DriveState CaptureState()
    {
        if (_g64Image is not null) throw new NotSupportedException("G64 drive state is unavailable.");
        return new(_imagePath, ImageName, FileHash(_imagePath), _writable, _image?.ToBytes(), _image?.IsDirty ?? false,
            _iecChannels.Select(pair => new ChannelState(pair.Key, pair.Value.Name, pair.Value.Writable, pair.Value.Direct,
                pair.Value.Type, pair.Value.Replace, [.. pair.Value.Data], [.. pair.Value.Written], pair.Value.Overflowed,
                pair.Value.Position, pair.Value.Entry)).ToArray(), [.. _iecName], [.. _iecWriteData], [.. _iecCommand],
            [.. _iecStatus], _iecStatusPosition, _iecSecondary, _iecCollectingName, _iecCollectingData, _iecCollectingCommand);
    }

    private static string? FileHash(string? path) => path is null ? null
        : Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(File.ReadAllBytes(path)));

    public void ValidateState(DriveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (_g64Image is not null || state.Path != _imagePath || state.Name != ImageName || state.Writable != _writable
            || state.FileHash != FileHash(_imagePath) || (state.Image is null) != (_image is null)
            || state.StatusPosition < 0 || state.StatusPosition > state.Status.Length
            || state.Channels.Select(channel => channel.Number).Distinct().Count() != state.Channels.Length
            || state.Channels.Any(channel => channel.Position < 0 || channel.Position > channel.Data.Length))
            throw new ArgumentException("Drive state does not match the mounted media.", nameof(state));
        if (state.Image is not null) _ = new D64Image(state.Image);
    }

    public void RestoreState(DriveState state)
    {
        ValidateState(state);
        if (state.Image is not null)
        {
            _image = new D64Image([.. state.Image]);
            _image.RestoreDirtyFlag(state.ImageDirty);
            ImageChanged?.Invoke(_image);
        }
        _iecChannels.Clear();
        foreach (var channel in state.Channels)
        {
            var restored = new IecChannel { Name = channel.Name, Writable = channel.Writable, Direct = channel.Direct,
                Type = channel.Type, Replace = channel.Replace, Data = [.. channel.Data], Overflowed = channel.Overflowed,
                Position = channel.Position, Entry = channel.Entry };
            restored.Written.AddRange(channel.Written);
            _iecChannels.Add(channel.Number, restored);
        }
        _iecName.Clear(); _iecName.AddRange(state.NameBuffer);
        _iecWriteData.Clear(); _iecWriteData.AddRange(state.WriteBuffer);
        _iecCommand.Clear(); _iecCommand.AddRange(state.CommandBuffer);
        _iecStatus = [.. state.Status]; _iecStatusPosition = state.StatusPosition; _iecSecondary = state.Secondary;
        _iecCollectingName = state.CollectingName; _iecCollectingData = state.CollectingData; _iecCollectingCommand = state.CollectingCommand;
    }
    public DriveActivity Activity => Stopwatch.GetTimestamp() < Interlocked.Read(ref _activityUntil)
        ? (DriveActivity)Volatile.Read(ref _activityKind)
        : DriveActivity.Idle;

    public void Insert(string path, bool writable)
    {
        FlushMountedMedia();
        var bytes = File.ReadAllBytes(path);
        var extension = Path.GetExtension(path);
        if (string.Equals(extension, ".g64", StringComparison.OrdinalIgnoreCase))
        {
            if (!_allowG64) throw new InvalidDataException("Obraz G64 wymaga trybu Exact1541. W trybie HLE napęd obsługuje D64 i PRG.");
            var parsed = Commodore1541G64Parser.Parse(bytes);
            Reset();
            _image = null;
            _g64Image = parsed;
            _g64Path = Path.GetFullPath(path);
            _imagePath = Path.GetFullPath(path);
            _version = MediaFileVersion.Of(_imagePath);
            _writable = writable;
            ImageName = Path.GetFileName(path);
            ImageChanged?.Invoke(null);
            G64ImageChanged?.Invoke(parsed);
            return;
        }

        Reset();
        _g64Image = null;
        _g64Path = null;
        G64ImageChanged?.Invoke(null);
        var isPrg = string.Equals(extension, ".prg", StringComparison.OrdinalIgnoreCase);
        _image = isPrg ? D64Image.FromPrg(Path.GetFileName(path), bytes) : new D64Image(bytes); // PRG = wirtualna dyskietka z jednym plikiem
        _imagePath = isPrg ? null : Path.GetFullPath(path);
        _version = _imagePath is null ? null : MediaFileVersion.Of(_imagePath);
        _writable = writable && !isPrg;
        ImageName = Path.GetFileName(path);
        ImageChanged?.Invoke(_image);
    }

    public void InsertProgram(string name, ReadOnlySpan<byte> data)
    {
        FlushMountedMedia();
        Reset();
        _g64Image = null;
        _g64Path = null;
        G64ImageChanged?.Invoke(null);
        var image = D64Image.FromPrg(Path.GetFileNameWithoutExtension(name) + ".prg", data.ToArray());
        _image = image;
        _imagePath = null;
        _writable = false;
        ImageName = Path.GetFileName(name);
        ImageChanged?.Invoke(_image);
    }

    public void Eject()
    {
        FlushMountedMedia();
        Reset();
        _image = null;
        _g64Image = null;
        _imagePath = null;
        _g64Path = null;
        _writable = false;
        ImageName = null;
        ImageChanged?.Invoke(null);
        G64ImageChanged?.Invoke(null);
    }

    private void FlushMountedMedia()
    {
        FlushD64();
        FlushG64();
    }

    private void FlushD64()
    {
        if (_image is null || !_writable || _imagePath is null) return;
        D64FlushRequested?.Invoke(_image);
        if (_image.IsDirty) SaveImage(_image);
    }

    private void FlushG64()
    {
        if (_g64Image is null || !_writable || _g64Path is null || !_g64Image.TrySerializeModifiedTracks(out var bytes)) return;
        var target = _version!.PathToWrite(_g64Path);
        File.WriteAllBytes(target, bytes);
        _version.Wrote(_g64Path, target);
        MoveTo(target);
        _g64Path = target;
    }

    // Never over a file that something else changed: the disk then carries on in a new file.
    private void SaveImage(D64Image image)
    {
        if (_imagePath is null) return;
        var target = _version!.PathToWrite(_imagePath);
        image.Save(target);
        _version.Wrote(_imagePath, target);
        MoveTo(target);
    }

    private void MoveTo(string path)
    {
        _imagePath = path;
        ImageName = Path.GetFileName(path);
    }
    public void Reset()
    {
        _iecChannels.Clear();
        _iecName.Clear();
        _iecWriteData.Clear();
        _iecCommand.Clear();
        _iecCollectingName = _iecCollectingData = _iecCollectingCommand = false;
        _iecStatus = "00, OK,00,00\r"u8.ToArray();
        _iecStatusPosition = 0;
    }
    public void Advance(long cycles) { }

    public void OpenForHostWrite(byte secondaryAddress, bool openCommand)
    {
        _iecSecondary = secondaryAddress;
        if (openCommand)
        {
            if (secondaryAddress == 15)
            {
                _iecCommand.Clear();
                _iecCollectingCommand = true;
                _iecCollectingName = _iecCollectingData = false;
            }
            else
            {
                _iecName.Clear();
                _iecCollectingName = true;
                _iecCollectingData = _iecCollectingCommand = false;
            }
        }
        else
        {
            _iecWriteData.Clear();
            _iecCollectingCommand = secondaryAddress == 15;
            _iecCollectingName = false;
            _iecCollectingData = secondaryAddress != 15;
        }
    }

    public void OpenForHostRead(byte secondaryAddress, bool openCommand)
    {
        _iecSecondary = secondaryAddress;
        _iecCollectingName = _iecCollectingData = _iecCollectingCommand = false;
        if (secondaryAddress == 15)
        {
            // A message read to its end starts again; a partly read one goes on where the last TALK stopped (GET#15 sends TALK per byte).
            if (_iecStatusPosition == _iecStatus.Length) _iecStatusPosition = 0;
            return;
        }
        if (_image is null || !_iecChannels.TryGetValue(secondaryAddress, out var channel) || channel.Writable || channel.Direct) return;
        channel.Position = 0;
    }

    public void CloseChannel()
    {
        // A corrupt image must end in a DOS error, not in an exception on the emulation thread (as in CbmDosEngine.Guard).
        try { EndTransfer(); }
        catch (InvalidDataException) { SetIecStatus(66, "ILLEGAL TRACK OR SECTOR"); }
    }

    private void EndTransfer()
    {
        if (_iecCollectingCommand)
        {
            _iecCollectingCommand = false;
            ExecuteIecCommand(System.Text.Encoding.ASCII.GetString(_iecCommand.ToArray()).TrimEnd('\r', '\n', '\0'));
            _iecCommand.Clear();
            return;
        }
        if (_iecCollectingData && _iecChannels.TryGetValue(_iecSecondary, out var channel))
        {
            if (channel.Direct)
            {
                foreach (byte value in _iecWriteData)
                {
                    channel.Data[channel.Position & 255] = value;
                    channel.Position = (channel.Position + 1) & 255;
                }
            }
            else if (channel.Writable)
            {
                // The buffer never holds more than the disk can store: the overflow is DISK FULL now, not at CLOSE.
                if (channel.Overflowed || channel.Written.Count + _iecWriteData.Count > (_image?.MaxFileBytes ?? 0)) { channel.Overflowed = true; SetIecStatus(72, "DISK FULL"); }
                else channel.Written.AddRange(_iecWriteData);
            }
            else if (channel.Type == D64Image.FileType.Rel) PositionRelativeChannel(channel, _iecWriteData);
        }
        _iecWriteData.Clear();
        _iecCollectingData = false;
        if (!_iecCollectingName) return;
        _iecCollectingName = false;
        var parts = System.Text.Encoding.ASCII.GetString(_iecName.ToArray()).TrimEnd('\r').Split(',');
        _iecName.Clear();
        _iecChannels.Remove(_iecSecondary); // a new OPEN replaces the channel: an unclosed write buffer is dropped, never written
        SetIecStatus(0, "OK"); // jak w 1541: wynik OPEN zastepuje blad poprzedniej komendy; galezie bledow nizej ustawiaja wlasny
        // A direct-access file exposes a 256-byte drive buffer to U1 and B-P.
        if (parts[0].StartsWith('#'))
        {
            if (_image is null) { SetIecStatus(74, "DRIVE NOT READY"); return; }
            _iecChannels[_iecSecondary] = new IecChannel { Direct = true, Data = new byte[256] };
            return;
        }
        var typeLetter = parts.Length > 1 ? parts[1].ToUpperInvariant() : string.Empty;
        var typeGiven = typeLetter.Length > 0;
        var type = typeLetter switch
        {
            "S" => D64Image.FileType.Seq,
            "P" => D64Image.FileType.Prg,
            "U" => D64Image.FileType.Usr,
            "L" => D64Image.FileType.Rel,
            _ => (D64Image.FileType)0
        };
        if (typeGiven && type == 0) { SetIecStatus(64, "FILE TYPE MISMATCH"); return; }
        // Without a mode field, secondary address 1 (SAVE) writes and the others read, as on the 1541.
        var writable = parts.Length > 2 ? parts[2].Equals("W", StringComparison.OrdinalIgnoreCase) : !typeGiven && _iecSecondary == 1;
        var image = _image;
        if (image is null) { SetIecStatus(74, "DRIVE NOT READY"); return; }
        if (writable && !_writable) { SetIecStatus(26, "WRITE PROTECT ON"); return; }
        var name = ParseOpenName(parts[0], out var replace);
        if (writable)
        {
            if (!typeGiven) type = _iecSecondary == 1 ? D64Image.FileType.Prg : D64Image.FileType.Seq; // 1541 defaults
            // CLOSE stores PetsciiName: upper case, only A-Z 0-9 space - ., at most 16 characters. Anything else is a syntax error here.
            if (!IsStoredAsGiven(name)) { SetIecStatus(33, "SYNTAX ERROR"); return; }
            name = System.Text.Encoding.ASCII.GetString(D64Image.PetsciiName(name));
            if (!replace && image.DirectoryEntries().Any(item => System.Text.Encoding.ASCII.GetString(item.Name).Equals(name, StringComparison.OrdinalIgnoreCase)))
            {
                SetIecStatus(63, "FILE EXISTS"); // bez "@" 1541 nie nadpisuje; kanal nie powstaje, wiec zapis nic nie zmienia
                return;
            }
            _iecChannels[_iecSecondary] = new IecChannel { Name = name, Writable = true, Type = type, Replace = replace };
            return;
        }
        // Without a type field a read matches any type; secondary address 0 (LOAD) reads a PRG only.
        D64Image.FileType? wanted = typeGiven ? type : _iecSecondary == 0 ? D64Image.FileType.Prg : null;
        var entry = image.DirectoryEntries().FirstOrDefault(item => (wanted is not { } t || item.Type == t) &&
            System.Text.Encoding.ASCII.GetString(item.Name).Equals(name, StringComparison.OrdinalIgnoreCase));
        if (entry is null) { SetIecStatus(62, "FILE NOT FOUND"); return; }
        type = entry.Type;
        if (type == D64Image.FileType.Rel)
        {
            if (writable) { SetIecStatus(30, "REL WRITE NOT SUPPORTED"); return; }
            var requestedLength = parts.Length > 2 ? ParseRecordLength(parts[2]) : 0;
            if (requestedLength != entry.RecordLength) { SetIecStatus(50, "RECORD NOT PRESENT"); return; }
            var record = image.ReadRelativeRecord(entry, 1);
            if (record is null) { SetIecStatus(50, "RECORD NOT PRESENT"); return; }
            _iecChannels[_iecSecondary] = new IecChannel { Name = name, Type = type, Data = record, Entry = entry };
        }
        else _iecChannels[_iecSecondary] = new IecChannel { Name = name, Type = type, Data = image.ReadFile(entry) };
    }

    public void CloseSecondary(byte secondaryAddress)
    {
        if (!_iecChannels.Remove(secondaryAddress, out var channel) || !channel.Writable) return;
        var image = _image;
        if (image is null || !_writable) return;
        if (channel.Overflowed) return; // CloseChannel already reported 72 DISK FULL: nothing is stored
        try
        {
            image.WriteFile(channel.Name, channel.Written.ToArray(), channel.Type, replace: channel.Replace);
            SaveImage(image);
            SetIecStatus(0, "OK");
        }
        catch (IOException exception) when (exception.Message.Contains("DISK FULL", StringComparison.OrdinalIgnoreCase)) { SetIecStatus(72, "DISK FULL"); }
        catch (ArgumentException exception) when (exception.ParamName == "name") { SetIecStatus(33, "SYNTAX ERROR"); } // empty file name, or none left after PETSCII conversion
        catch (Exception exception) when (exception is IOException or InvalidDataException or UnauthorizedAccessException) { SetIecStatus(25, "WRITE ERROR"); } // np. PRG krotszy niz adres ladowania
    }

    public void Write(byte value)
    {
        if (_iecCollectingCommand) _iecCommand.Add(value);
        else if (_iecCollectingName) _iecName.Add(value);
        else if (_iecCollectingData && _iecWriteData.Count <= (_image?.MaxFileBytes ?? 0)) _iecWriteData.Add(value); // one byte past the limit marks the overflow in CloseChannel
    }

    public bool TryRead(out byte value)
    {
        if (_iecSecondary == 15 && _iecStatusPosition < _iecStatus.Length)
        {
            value = _iecStatus[_iecStatusPosition++];
            // As on the 1541: once the message has been read to the end, the error is cleared (next OPEN reads 00, OK).
            if (_iecStatusPosition == _iecStatus.Length) { SetIecStatus(0, "OK"); _iecStatusPosition = _iecStatus.Length; } // the next read is empty until OPEN
            return true;
        }
        if (_iecChannels.TryGetValue(_iecSecondary, out var channel) && !channel.Writable && channel.Position < channel.Data.Length)
        {
            value = channel.Data[channel.Position++];
            return true;
        }
        value = 0;
        return false;
    }

    private void ExecuteIecCommand(string command)
    {
        if (command.Length == 0) { SetIecStatus(30, "SYNTAX ERROR"); return; }
        // 1541 User's Guide, U1 and B-P direct-access commands.
        // https://www.manualslib.com/manual/841909/Commodore-1541.html?page=40
        if (command.StartsWith("U1", StringComparison.OrdinalIgnoreCase) || command.StartsWith("UA", StringComparison.OrdinalIgnoreCase)
            || command.StartsWith("B-P", StringComparison.OrdinalIgnoreCase))
        {
            ExecuteBufferCommand(command);
            return;
        }
        var action = char.ToUpperInvariant(command[0]);
        var argument = command[1..];
        if (argument.Length >= 2 && argument[0] is >= '0' and <= '9' && argument[1] == ':') argument = argument[2..];
        else if (argument.StartsWith(':')) argument = argument[1..];
        else if (argument.Length == 1 && argument[0] is >= '0' and <= '9' && action is 'V' or 'I') argument = string.Empty;
        var image = _image;
        if (image is null) { SetIecStatus(74, "DRIVE NOT READY"); return; }
        try
        {
            switch (action)
            {
                case 'S':
                    if (!_writable) { SetIecStatus(26, "WRITE PROTECT ON"); break; }
                    if (!IsStoredAsGiven(argument)) { SetIecStatus(33, "SYNTAX ERROR"); break; } // "?" and "*" are not implemented: never act on another file
                    var scratched = 0; // 1541: brak pliku to nie blad, komunikat 01 podaje liczbe skasowanych
                    try { image.DeleteFile(argument); scratched = 1; SaveImage(); }
                    catch (FileNotFoundException) { }
                    SetIecStatus(1, "FILES SCRATCHED", scratched);
                    break;
                case 'R':
                case 'C':
                {
                    if (!_writable) { SetIecStatus(26, "WRITE PROTECT ON"); break; }
                    var split = argument.IndexOf('=');
                    if (split < 1 || split == argument.Length - 1) { SetIecStatus(30, "SYNTAX ERROR"); break; }
                    var newName = StripDrivePrefix(argument[..split]);
                    var oldName = StripDrivePrefix(argument[(split + 1)..]);
                    if (!IsStoredAsGiven(newName) || !IsStoredAsGiven(oldName)) { SetIecStatus(33, "SYNTAX ERROR"); break; }
                    var entry = image.DirectoryEntries().FirstOrDefault(item => System.Text.Encoding.ASCII.GetString(item.Name).Equals(oldName, StringComparison.OrdinalIgnoreCase));
                    if (entry is null) { SetIecStatus(62, "FILE NOT FOUND"); break; }
                    image.WriteFile(newName, image.ReadFile(entry), entry.Type);
                    if (action == 'R') image.DeleteFile(oldName);
                    SaveImage();
                    SetIecStatus(0, "OK");
                    break;
                }
                case 'N':
                {
                    if (!_writable) { SetIecStatus(26, "WRITE PROTECT ON"); break; }
                    var label = argument.Split(',')[0];
                    _image = D64Image.CreateBlank(image.Tracks, label);
                    SaveImage();
                    SetIecStatus(0, "OK");
                    break;
                }
                case 'V':
                case 'I':
                    SetIecStatus(0, "OK");
                    break;
                default:
                    SetIecStatus(30, "SYNTAX ERROR");
                    break;
            }
        }
        catch (FileNotFoundException) { SetIecStatus(62, "FILE NOT FOUND"); }
        catch (IOException) { SetIecStatus(63, "FILE EXISTS"); }
        catch (UnauthorizedAccessException) { SetIecStatus(26, "WRITE PROTECT ON"); }
    }

    private void ExecuteBufferCommand(string command)
    {
        string[] fields = command.Split([':', ',', ' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        bool pointer = fields[0].Equals("B-P", StringComparison.OrdinalIgnoreCase);
        if (fields.Length != (pointer ? 3 : 5) || !byte.TryParse(fields[1], out byte channelNumber)
            || (pointer ? !byte.TryParse(fields[2], out _) : !int.TryParse(fields[2], out _)
                || !int.TryParse(fields[3], out _) || !int.TryParse(fields[4], out _)))
        { SetIecStatus(30, "SYNTAX ERROR"); return; }
        if (!_iecChannels.TryGetValue(channelNumber, out var channel) || !channel.Direct)
        { SetIecStatus(70, "NO CHANNEL"); return; }
        if (pointer) { channel.Position = byte.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture); SetIecStatus(0, "OK"); return; }
        int drive = int.Parse(fields[2], System.Globalization.CultureInfo.InvariantCulture);
        int track = int.Parse(fields[3], System.Globalization.CultureInfo.InvariantCulture);
        int sector = int.Parse(fields[4], System.Globalization.CultureInfo.InvariantCulture);
        if (_image is not { } image) { SetIecStatus(74, "DRIVE NOT READY"); return; }
        if (drive != 0 || track < 1 || track > image.Tracks || sector < 0 || sector >= D64Image.SectorsIn(track))
        { SetIecStatus(66, "ILLEGAL TRACK OR SECTOR", Math.Clamp(track, 0, 99)); return; }
        channel.Data = image.ReadSector(track, sector);
        channel.Position = 0;
        SetIecStatus(0, "OK");
    }

    private static byte ParseRecordLength(string value)
    {
        if (byte.TryParse(value, out var length)) return length;
        return value.Length == 1 && value[0] is > '\0' and <= '\u00FE' ? (byte)value[0] : (byte)0;
    }

    private static string StripDrivePrefix(string name) => name.Length >= 2 && name[1] == ':' ? name[2..] : name;

    /// <summary>True when the DOS stores the name as given: only case and the 16-character cut may change it (no wildcards, no empty name).</summary>
    private static bool IsStoredAsGiven(string name) =>
        name.Length > 0 && System.Text.Encoding.ASCII.GetString(D64Image.PetsciiName(name)).Equals(name.Length > 16 ? name[..16] : name, StringComparison.OrdinalIgnoreCase);

    /// <summary>Nazwa z OPEN: "@0:NAZWA" i "@:NAZWA" daja replace = true, "0:NAZWA" i ":NAZWA" tylko nazwe.</summary>
    private static string ParseOpenName(string name, out bool replace)
    {
        replace = name.StartsWith('@');
        if (replace) name = name[1..];
        return name.StartsWith(':') ? name[1..] : StripDrivePrefix(name);
    }

    private void PositionRelativeChannel(IecChannel channel, List<byte> command)
    {
        if (command.Count < 5 || command[0] != (byte)'P' || channel.Entry is not { } entry || _image is not { } image) return;
        var recordNumber = command[2] | (command[3] << 8);
        var bytePosition = command[4];
        if (recordNumber == 0 || bytePosition == 0) { SetIecStatus(50, "RECORD NOT PRESENT"); return; }
        var record = image.ReadRelativeRecord(entry, recordNumber, bytePosition);
        if (record is null) { SetIecStatus(50, "RECORD NOT PRESENT"); return; }
        channel.Data = record;
        channel.Position = 0;
    }

    private void SaveImage()
    {
        SaveImage(_image!);
    }

    private void SetIecStatus(int code, string message, int track = 0)
    {
        _iecStatus = System.Text.Encoding.ASCII.GetBytes($"{code:00}, {message},{track:00},00\r");
        _iecStatusPosition = 0;
    }

    private void MarkActivity(DriveActivity activity)
    {
        Volatile.Write(ref _activityKind, (int)activity);
        Interlocked.Exchange(ref _activityUntil, Stopwatch.GetTimestamp() + (Stopwatch.Frequency * 2 / 5));
    }

    /// <summary>Wołane na granicy instrukcji: przy wejściu w LOAD dla urządzenia 8 wykonuje całe ładowanie i zwraca true (procesor ma wtedy wykonać RTS).</summary>
    public bool TryLoad(IDebuggableCpu cpu, IC64LoaderBus bus)
    {
        var image = _image;
        if (image is null || bus.Read((uint)_layout.Device) != _primaryAddress) return false;
        var length = bus.Read((uint)_layout.NameLength);
        var pointer = bus.Read((uint)_layout.NamePointer) | (bus.Read((uint)_layout.NamePointer + 1) << 8);
        var name = new byte[length];
        for (var i = 0; i < length; i++) name[i] = bus.Read((uint)(pointer + i));
        if (name.Length >= 2 && name[1] == (byte)':') name = name[2..]; // "0:NAZWA"
        MarkActivity(DriveActivity.Read);

        var relocatable = bus.Read((uint)_layout.Secondary) == 0; // SA = 0: adres z X/Y (poczatek BASIC-a), inaczej adres z pliku
        var requested = (int)(cpu.GetRegister("X") | (cpu.GetRegister("Y") << 8));
        byte[]? file;
        try
        {
            file = name is [(byte)'$', ..] ? image.DirectoryListing(relocatable ? requested : _directoryStart) : image.Find(name) is { } entry ? image.ReadFile(entry) : null;
        }
        catch (InvalidDataException) { file = null; }
        if (file is not { Length: >= 2 }) return Finish(cpu, bus, 0, error: 4, _layout); // FILE NOT FOUND

        var address = relocatable ? requested : file[0] | (file[1] << 8);
        var payload = file.AsSpan(2);
        payload = payload[..Math.Min(payload.Length, 0x10000 - address)];
        if (cpu.GetRegister("A") == 0) bus.LoadRam(address, payload); // A: 0 = LOAD, 1 = VERIFY (nic nie zapisuje)
        return Finish(cpu, bus, (address + payload.Length) & 0xFFFF, error: 0, _layout);
    }

    /// <summary>
    /// Wołane na granicy instrukcji: przy wejściu w SAVE dla urządzenia 8 zapisuje pamięć jako plik PRG i zwraca true (RTS).
    /// Wejście KERNAL-a: A = offset w zerowej stronie wskaźnika końca, X/Y = adres początku.
    /// </summary>
    public bool TrySave(IDebuggableCpu cpu, IC64LoaderBus bus)
    {
        var image = _image;
        if (bus.Read((uint)_layout.Device) != _primaryAddress) return false;
        if (image is null) return FinishSave(cpu, bus, 74); // DRIVE NOT READY
        MarkActivity(DriveActivity.Write);
        if (!IsWritable) return FinishSave(cpu, bus, 26); // WRITE PROTECT ON

        var length = bus.Read((uint)_layout.NameLength);
        var pointer = bus.Read((uint)_layout.NamePointer) | (bus.Read((uint)_layout.NamePointer + 1) << 8);
        var name = new byte[length];
        for (var i = 0; i < length; i++) name[i] = bus.Read((uint)(pointer + i));
        var replace = false;
        if (name is [(byte)'@', ..])
        {
            replace = true;
            name = name[1..];
        }
        if (name.Length >= 2 && name[1] == (byte)':') name = name[2..]; // "0:NAZWA" / "@0:NAZWA"
        if (name.Length == 0) return FinishSave(cpu, bus, 63); // FILE NOT FOUND / brak nazwy

        var end = (int)(cpu.GetRegister("X") | (cpu.GetRegister("Y") << 8));
        var startPointer = (int)cpu.GetRegister("A");
        var start = bus.Read((uint)startPointer) | (bus.Read((uint)(startPointer + 1)) << 8);
        if (end < start || end > 0xFFFF) return FinishSave(cpu, bus, 63);

        var file = new byte[2 + (end - start)];
        file[0] = (byte)start;
        file[1] = (byte)(start >> 8);
        for (var i = 0; i < file.Length - 2; i++) file[2 + i] = bus.Read((uint)(start + i));

        try
        {
            image.WriteFile(System.Text.Encoding.ASCII.GetString(name), file, replace);
            SaveImage(image);
        }
        catch (IOException exception) when (exception.Message.Contains("DISK FULL", StringComparison.OrdinalIgnoreCase))
        {
            return FinishSave(cpu, bus, 72); // DISK FULL
        }
        catch (ArgumentException exception) when (exception.ParamName == "name")
        {
            return FinishSave(cpu, bus, 33); // SYNTAX ERROR: no usable name once converted to PETSCII
        }
        catch (InvalidDataException)
        {
            return FinishSave(cpu, bus, 25); // WRITE ERROR: the chain of the file being replaced is corrupt
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            return FinishSave(cpu, bus, 63); // FILE EXISTS / błąd zapisu
        }

        return FinishSave(cpu, bus, 0);
    }

    private static bool FinishSave(IDebuggableCpu cpu, IC64LoaderBus bus, byte error)
    {
        var p = (byte)cpu.GetRegister("P");
        if (error != 0) { cpu.SetRegister("A", error); p |= 0x01; }
        else { cpu.SetRegister("A", 0); p &= 0xFE; }
        bus.LoadRam(0x90, [0]);
        cpu.SetRegister("P", p);
        var sp = (int)cpu.GetRegister("SP");
        var low = bus.Read((uint)(0x100 + ((sp + 1) & 0xFF)));
        var high = bus.Read((uint)(0x100 + ((sp + 2) & 0xFF)));
        cpu.SetRegister("SP", (sp + 2) & 0xFF);
        cpu.SetRegister("PC", ((high << 8) | low) + 1);
        return true;
    }

    // Kończy LOAD jak KERNAL: X/Y i $AE/$AF = adres końca, C = błąd, ST ($90) = 0, potem RTS do wołającego.
    private static bool Finish(IDebuggableCpu cpu, IC64LoaderBus bus, int end, byte error, LoadLayout layout)
    {
        var p = (byte)cpu.GetRegister("P");
        if (error != 0) { cpu.SetRegister("A", error); p |= 0x01; }
        else { cpu.SetRegister("X", end & 0xFF); cpu.SetRegister("Y", end >> 8); p &= 0xFE; if (layout.EndPointer is { } pointer) bus.LoadRam(pointer, [(byte)end, (byte)(end >> 8)]); }
        bus.LoadRam(0x90, [0]);
        cpu.SetRegister("P", p);
        var sp = (int)cpu.GetRegister("SP");
        var low = bus.Read((uint)(0x100 + ((sp + 1) & 0xFF)));
        var high = bus.Read((uint)(0x100 + ((sp + 2) & 0xFF)));
        cpu.SetRegister("SP", (sp + 2) & 0xFF);
        cpu.SetRegister("PC", ((high << 8) | low) + 1);
        return true;
    }
}
