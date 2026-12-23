using System.IO;
using System.Text.Json;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Apple2.Services;

internal sealed record Apple2SaveState(int Version, long TotalCycles, CpuSnapshot Cpu, Apple2BusState Bus,
    Apple2Disk2MediaState? Drive1 = null, Apple2Disk2MediaState? Drive2 = null);
public sealed record Apple2TapeStatus(string? Path, string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool Writable);
public sealed record Apple2Disk2FirmwareStatus(string? P5Name, string? P6Name, string? Error, bool Installed);
public sealed record Apple2DiskDriveStatus(int DriveIndex, string? Path, bool Writable, bool UnsavedChanges);

public sealed class Apple2EmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IAudioStreamAvailability,
    IEmulatorPrinterNotifications, IDisposable
{
    public const int Columns = 40;
    public const int Rows = 24;
    private const int RasterWidth = 280;
    private const int RasterHeight = 192;
    private const int HiResBytesPerRow = 40;
    public const int FramesPerSecond = 60;
    private const int SaveStateVersion = 1;
    private const int InputSliceCycles = 256;
    private const int MaxPendingInput = 4096;
    private const long MaxTapeFileBytes = 256L * 1024 * 1024;
    public const string RomFolder = "apple2";
    public const string RomFileName = "apple2.rom";
    public const string PlusRomFileName = "apple2plus.rom";
    public const string CharacterRomFileName = "character.rom";
    public const string DefaultSuperSerialRomFileName = "super_serial_341-0065-A.bin";
    public const string DefaultParallelPrinterRomFileName = "parallel_centronics.bin";
    public const string DefaultMemoryExpansionRomFileName = "slinky_341-0344A.bin";
    public const string DefaultClockRomFileName = "timemaster_rev5.bin";
    public const string DefaultEightyColumnRomFileName = "viewmaster80.bin";
    public const string DefaultGrapplerPlusRomFileName = "grappler_plus_3.2.bin";
    public const string DefaultDisk2P5RomFileName = "disk2_16_p5_341-0027.bin";
    public const string DefaultDisk2P6RomFileName = "disk2_16_p6_341-0028.bin";
    private const uint Foreground = 0xFFE8E3D2;
    private const uint Background = 0xFF17191C;
    private const uint HiResBlack = 0xFF000000;
    private const uint HiResWhite = 0xFFFFFFFF;
    private static readonly uint[] HiResArtifactPalette =
    [
        0xFFD660EF, 0xFF68E043, 0xFF4BB8F1, 0xFFE6792E
    ];
    private static readonly uint[] LoresPalette =
    [
        0xFF000000, 0xFFDD0033, 0xFF000099, 0xFFDD22DD,
        0xFF007722, 0xFF555555, 0xFF2222FF, 0xFF66AAFF,
        0xFF885500, 0xFFFF6600, 0xFFAAAAAA, 0xFFFF9988,
        0xFF11DD00, 0xFFFFFF00, 0xFF44FF99, 0xFFFFFFFF
    ];
    private readonly Lock _sync = new();
    private readonly Queue<byte> _pendingInput = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private byte[]? _hiResBytes;
    private byte[]? _hiResTextMask;
    private byte[]? _hiResPreviousBits;
    private readonly Apple2CassetteInterface _cassette = new();
    private readonly SerialHostEndpoint _serialEndpoint = new();
    private Apple2SuperSerialCard? _superSerialCard;
    private byte[]? _superSerialRom;
    private Apple2SilentypeCard? _silentypeCard;
    private byte[]? _silentypeRom;
    private byte[]? _parallelPrinterRom;
    private Apple2MemoryExpansionCard? _memoryExpansionCard;
    private byte[]? _memoryExpansionRom;
    private Apple2ClockCard? _clockCard;
    private byte[]? _clockRom;
    private Apple2EightyColumnCard? _eightyColumnCard;
    private byte[]? _eightyColumnRom;
    private Apple2Saturn128kCard? _saturn128kCard;
    private Apple2GrapplerPlusCard? _grapplerPlusCard;
    private byte[]? _grapplerPlusRom;
    private Apple2MouseCard? _mouseCard;
    private byte[]? _mouseRom;
    private Apple2Uthernet2Card? _uthernet2Card;
    private Apple2MockingboardCard? _mockingboardCard;
    private Apple2JoyportCard? _joyportCard;
    private readonly NetworkConsent _networkConsent = new();
    private readonly HostNetworkGate _networkGate;
    private Apple2Z80Card? _z80Card;
    private Apple2ProDosHardDiskCard? _hardDiskCard;
    private string? _hardDiskPath;
    private bool _hardDiskWritable;
    private MediaFileVersion? _hardDiskVersion;
    private PrintCapture? _printerCapture;
    private int _parallelPrinterSlot = 1;
    private int _disk2Slot = 6;
    private string? _disk2P5Path;
    private string? _disk2P6Path;
    private readonly Apple2Speaker _speaker = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    public SerialSocket SerialSocket { get; } = new();
    private readonly PrinterHost _printerHost;
    private readonly Apple2Disk2Media?[] _disk2Media = new Apple2Disk2Media?[Apple2Disk2Card.DriveCount];
    private readonly short[] _wavSamples = new short[2_048];
    private readonly byte[] _defaultRom = LoadRom();
    private readonly byte[]? _plusRom = LoadPlusRom();
    private byte[] _rom;
    private byte[]? _programmerAidRom;
    private string _selectedProfileId = "apple2-48k";
    private Apple2FirmwareImage _firmwareImage;
    private Apple2Disk2FirmwareImage _disk2FirmwareImage = new(null, null, null, null);
    private MachineFirmwareSetting _firmwareSetting = new();
    private readonly RasterGlyphFont _font = LoadCharacterFont();
    private Apple2Machine _machine;
    private long _version;

    public Apple2EmulatorSession()
    {
        MediaLocks.Register(this);
        _networkGate = new HostNetworkGate(new NetworkOptions(), _networkConsent);
        _speaker.SetExtraAudioSource(() => _mockingboardCard?.MixedSample ?? 0);
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinterFromHost);
        _printerHost.Changed += OnPrinterHostChanged;
        _firmwareImage = Apple2FirmwareLoader.Load(new(), _defaultRom);
        _rom = _firmwareImage.MainRom;
        _programmerAidRom = _firmwareImage.ProgrammerAidRom;
        _machine = Apple2Machine.Create(_rom, speakerClick: _speaker.Toggle, cassette: _cassette, programmerAidRom: _programmerAidRom);
    }

    public int ClockHz => Apple2Machine.ClockHz;
    public int SampleRate => Apple2Speaker.SampleRate;
    public bool HasAudioStream => true;
    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus
    {
        get
        {
            lock (_sync)
                return _printerHost.Status is { } status
                    ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
                    : null;
        }
    }
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int FrameWidth { get { lock (_sync) return IsEightyColumnTextActiveUnsafe() ? Apple2EightyColumnCard.Columns * _font.GlyphWidth : Columns * _font.GlyphWidth; } }
    public int FrameHeight { get { lock (_sync) return IsEightyColumnTextActiveUnsafe() ? Rows * _font.GlyphHeight * 2 : Rows * _font.GlyphHeight; } }

    private bool IsEightyColumnTextActiveUnsafe() => _eightyColumnCard is { IsDisplayActive: true } && _machine.Bus.TextMode;
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("system", [profileId == "apple2-48k" ? "apple2/apple2.rom" : "apple2/apple2plus.rom"])];
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
    [
        new("apple2-48k", "Apple II · 48 KiB (1977)"),
        new("apple2-plus", "Apple II Plus · 64 KiB Standard"),
        new("apple2-plus-gaming", "Apple II Plus · Gaming (Mockingboard + Joystick)"),
        new("apple2-plus-office", "Apple II Plus · Office (Printer + RS-232)"),
        new("apple2-plus-prodos", "Apple II Plus · ProDOS (1 MiB + RTC)"),
        new("apple2-plus-cpm", "Apple II Plus · CP/M (Z-80 + 80-col)")
    ];
    int IRasterMachineSession.FrameWidth => FrameWidth;
    int IRasterMachineSession.FrameHeight => FrameHeight;
    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;
    public bool HasLanguageCard { get { lock (_sync) return _machine.Bus.Expansions.GetCard(0) is Apple2LanguageCard; } }
    public bool HasSuperSerialCard { get { lock (_sync) return _superSerialCard is not null; } }
    public bool HasSilentypeCard { get { lock (_sync) return _silentypeCard is not null; } }
    public bool HasMemoryExpansionCard { get { lock (_sync) return _memoryExpansionCard is not null; } }
    public bool HasClockCard { get { lock (_sync) return _clockCard is not null; } }
    public bool HasEightyColumnCard { get { lock (_sync) return _eightyColumnCard is not null; } }
    public bool HasSaturn128kCard { get { lock (_sync) return _saturn128kCard is not null; } }
    public bool HasGrapplerPlusCard { get { lock (_sync) return _grapplerPlusCard is not null; } }
    public bool HasMouseCard { get { lock (_sync) return _mouseCard is not null; } }
    public bool HasUthernet2Card { get { lock (_sync) return _uthernet2Card is not null; } }
    public bool HasMockingboardCard { get { lock (_sync) return _mockingboardCard is not null; } }
    public bool HasJoyportCard { get { lock (_sync) return _joyportCard is not null; } }
    public bool IsNetworkConsentGranted
    {
        get => _networkConsent.Granted;
        set => _networkConsent.Set(value);
    }
    public bool HasZ80Card { get { lock (_sync) return _z80Card is not null; } }
    public bool HasProDosHardDiskCard { get { lock (_sync) return _hardDiskCard is not null; } }
    public string? HardDiskPath { get { lock (_sync) return _hardDiskPath; } }
    public bool HardDiskWritable { get { lock (_sync) return _hardDiskWritable; } }
    public bool HardDiskUnsaved { get { lock (_sync) return _hardDiskCard?.HasUnsavedChanges ?? false; } }
    public string? ClockUnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2ClockCard.Slot) is not null && _clockCard is null
                    ? "Apple2_Slot5Occupied"
                    : null;
            }
        }
    }
    public string? Z80UnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2Z80Card.Slot) is not null && _z80Card is null
                    ? "Apple2_Slot5Occupied"
                    : null;
            }
        }
    }
    public string? SilentypeUnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                if (_silentypeRom is null) return "Apple2_SilentypeRomRequired";
                return _machine.Bus.Expansions.GetCard(Apple2SilentypeCard.Slot) is not null && _silentypeCard is null
                    ? "Apple2_SilentypeSlotOccupied"
                    : null;
            }
        }
    }
    public string? Saturn128kUnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2Saturn128kCard.Slot) is not null && _saturn128kCard is null
                    ? "Apple2_Slot0Occupied"
                    : null;
            }
        }
    }
    public string? GrapplerPlusUnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2GrapplerPlusCard.Slot) is not null && _grapplerPlusCard is null
                    ? "Apple2_SilentypeSlotOccupied"
                    : null;
            }
        }
    }
    public string? MouseUnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2MouseCard.Slot) is not null && _mouseCard is null
                    ? "Apple2_Slot2Occupied"
                    : null;
            }
        }
    }
    public string? Uthernet2UnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2Uthernet2Card.Slot) is not null && _uthernet2Card is null
                    ? "Apple2_Slot3Occupied"
                    : null;
            }
        }
    }
    public string? MockingboardUnavailableReasonKey
    {
        get
        {
            lock (_sync)
            {
                return _machine.Bus.Expansions.GetCard(Apple2MockingboardCard.Slot) is not null && _mockingboardCard is null
                    ? "Apple2_Slot4Occupied"
                    : null;
            }
        }
    }
    internal Apple2SuperSerialCard? SuperSerialCardForTests { get { lock (_sync) return _superSerialCard; } }
    public Apple2Disk2FirmwareStatus Disk2FirmwareStatus
    {
        get
        {
            lock (_sync) return new(_disk2FirmwareImage.P5Name, _disk2FirmwareImage.P6Name,
                _disk2FirmwareImage.Error, _machine.Bus.Expansions.FindCard<Apple2Disk2Card>() is not null);
        }
    }

    public static IReadOnlyList<string> GetCompatibleCardIds(int slot) => slot == 0
        ? [Apple2Expansions.LanguageCardId, Apple2Expansions.Saturn128kId]
        : [
            Apple2Expansions.PrinterId,
            Apple2Expansions.GrapplerPlusId,
            Apple2Expansions.SilentypeId,
            Apple2Expansions.SuperSerialId,
            Apple2Expansions.MouseId,
            Apple2Expansions.EightyColumnId,
            Apple2Expansions.Uthernet2Id,
            Apple2Expansions.MemoryExpansionId,
            Apple2Expansions.MockingboardId,
            Apple2Expansions.JoyportId,
            Apple2Expansions.ClockId,
            Apple2Expansions.Z80Id,
            "disk2",
            Apple2Expansions.ProDosHddId,
        ];

    public string? GetSlotCardId(int slot)
    {
        if ((uint)slot >= Apple2ExpansionBus.SlotCount) return null;
        lock (_sync) return GetCardIdForCard(_machine.Bus.Expansions.GetCard(slot));
    }

    public bool SetSlotCard(int slot, string? cardId)
    {
        if ((uint)slot >= Apple2ExpansionBus.SlotCount) return false;
        if (cardId is not null && !GetCompatibleCardIds(slot).Contains(cardId, StringComparer.OrdinalIgnoreCase))
            return false;

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            string? currentId = GetCardIdForCard(_machine.Bus.Expansions.GetCard(slot));
            if (string.Equals(currentId, cardId, StringComparison.OrdinalIgnoreCase)) return true;

            if (cardId is not null)
            {
                if (string.Equals(cardId, Apple2Expansions.SilentypeId, StringComparison.OrdinalIgnoreCase) && _silentypeRom is null)
                    return false;
                if (string.Equals(cardId, "disk2", StringComparison.OrdinalIgnoreCase) && _disk2FirmwareImage.Card is null)
                    return false;
                for (int s = 0; s < Apple2ExpansionBus.SlotCount; s++)
                {
                    if (s != slot && string.Equals(GetCardIdForCard(_machine.Bus.Expansions.GetCard(s)), cardId, StringComparison.OrdinalIgnoreCase))
                        return false;
                }
            }

            RemoveCardFromSlotUnsafe(slot);
            if (cardId is not null && !InsertCardInSlotUnsafe(slot, cardId))
                return false;

            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    private static string? GetCardIdForCard(IApple2ExpansionCard? card) => card switch
    {
        Apple2LanguageCard => Apple2Expansions.LanguageCardId,
        Apple2Saturn128kCard => Apple2Expansions.Saturn128kId,
        Apple2ParallelPrinterCard => Apple2Expansions.PrinterId,
        Apple2GrapplerPlusCard => Apple2Expansions.GrapplerPlusId,
        Apple2SilentypeCard => Apple2Expansions.SilentypeId,
        Apple2SuperSerialCard => Apple2Expansions.SuperSerialId,
        Apple2MouseCard => Apple2Expansions.MouseId,
        Apple2EightyColumnCard => Apple2Expansions.EightyColumnId,
        Apple2Uthernet2Card => Apple2Expansions.Uthernet2Id,
        Apple2MemoryExpansionCard => Apple2Expansions.MemoryExpansionId,
        Apple2MockingboardCard => Apple2Expansions.MockingboardId,
        Apple2JoyportCard => Apple2Expansions.JoyportId,
        Apple2ClockCard => Apple2Expansions.ClockId,
        Apple2Z80Card => Apple2Expansions.Z80Id,
        Apple2Disk2Card => "disk2",
        Apple2ProDosHardDiskCard => Apple2Expansions.ProDosHddId,
        _ => null,
    };

    private void RemoveCardFromSlotUnsafe(int slot)
    {
        IApple2ExpansionCard? existing = _machine.Bus.Expansions.GetCard(slot);
        switch (existing)
        {
            case null:
                return;
            case Apple2ParallelPrinterCard:
                _ = _printerHost.SetPrinter(null);
                _ = _machine.Bus.Expansions.Remove(slot);
                break;
            case Apple2GrapplerPlusCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _grapplerPlusCard = null;
                break;
            case Apple2SilentypeCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _silentypeCard = null;
                break;
            case Apple2SuperSerialCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _superSerialCard = null;
                SerialSocket.Serve((WpfApp4.Emu.Abstractions.Serial.ISerialMachinePort?)null);
                break;
            case Apple2MouseCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _mouseCard = null;
                break;
            case Apple2EightyColumnCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _eightyColumnCard = null;
                break;
            case Apple2Uthernet2Card:
                _ = _machine.Bus.Expansions.Remove(slot);
                _uthernet2Card = null;
                break;
            case Apple2MemoryExpansionCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _memoryExpansionCard = null;
                break;
            case Apple2MockingboardCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _mockingboardCard = null;
                break;
            case Apple2JoyportCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _joyportCard = null;
                break;
            case Apple2ClockCard:
                _ = _machine.Bus.Expansions.Remove(slot);
                _clockCard = null;
                break;
            case Apple2Z80Card:
                _ = _machine.Bus.Expansions.Remove(slot);
                _z80Card = null;
                break;
            case Apple2Disk2Card disk2:
                for (int drive = 0; drive < _disk2Media.Length; drive++)
                    if (_disk2Media[drive] is { } media) media.SaveFrom(disk2, drive);
                _ = _machine.Bus.Expansions.Remove(slot);
                break;
            case Apple2ProDosHardDiskCard:
                _ = SaveHardDiskUnsafe();
                _ = _machine.Bus.Expansions.Remove(slot);
                _hardDiskCard = null;
                _hardDiskPath = null;
                _hardDiskWritable = false;
                _hardDiskVersion = null;
                break;
            default:
                _ = _machine.Bus.Expansions.Remove(slot);
                break;
        }
    }

    private bool InsertCardInSlotUnsafe(int slot, string cardId)
    {
        switch (cardId.ToLowerInvariant())
        {
            case Apple2Expansions.LanguageCardId:
                _machine.Bus.Expansions.Insert(slot, new Apple2LanguageCard());
                return true;
            case Apple2Expansions.Saturn128kId:
                _saturn128kCard = new Apple2Saturn128kCard();
                _machine.Bus.Expansions.Insert(slot, _saturn128kCard);
                return true;
            case Apple2Expansions.PrinterId:
                _parallelPrinterSlot = slot;
                _ = _printerHost.SetPrinter("fx80");
                return true;
            case Apple2Expansions.GrapplerPlusId:
                _grapplerPlusCard = new Apple2GrapplerPlusCard(value => _ = _printerCapture?.Add(value), _grapplerPlusRom);
                _machine.Bus.Expansions.Insert(slot, _grapplerPlusCard);
                return true;
            case Apple2Expansions.SilentypeId:
                if (_silentypeRom is null) return false;
                _silentypeCard = new Apple2SilentypeCard(_silentypeRom);
                _machine.Bus.Expansions.Insert(slot, _silentypeCard);
                return true;
            case Apple2Expansions.SuperSerialId:
                _superSerialCard = new Apple2SuperSerialCard(_serialEndpoint, _superSerialRom);
                _machine.Bus.Expansions.Insert(slot, _superSerialCard);
                SerialSocket.Serve(_superSerialCard.Acia);
                return true;
            case Apple2Expansions.MouseId:
                _mouseCard = new Apple2MouseCard(_mouseRom);
                _machine.Bus.Expansions.Insert(slot, _mouseCard);
                return true;
            case Apple2Expansions.EightyColumnId:
                _eightyColumnCard = new Apple2EightyColumnCard(_eightyColumnRom);
                _machine.Bus.Expansions.Insert(slot, _eightyColumnCard);
                return true;
            case Apple2Expansions.Uthernet2Id:
                _uthernet2Card = new Apple2Uthernet2Card(_networkGate);
                _machine.Bus.Expansions.Insert(slot, _uthernet2Card);
                return true;
            case Apple2Expansions.MemoryExpansionId:
                _memoryExpansionCard = new Apple2MemoryExpansionCard(_memoryExpansionRom);
                _machine.Bus.Expansions.Insert(slot, _memoryExpansionCard);
                return true;
            case Apple2Expansions.MockingboardId:
                _mockingboardCard = new Apple2MockingboardCard(Apple2Machine.ClockHz);
                _machine.Bus.Expansions.Insert(slot, _mockingboardCard);
                return true;
            case Apple2Expansions.JoyportId:
                _joyportCard = new Apple2JoyportCard();
                _machine.Bus.Expansions.Insert(slot, _joyportCard);
                return true;
            case Apple2Expansions.ClockId:
                _clockCard = new Apple2ClockCard(_clockRom);
                _machine.Bus.Expansions.Insert(slot, _clockCard);
                return true;
            case Apple2Expansions.Z80Id:
                _z80Card = new Apple2Z80Card(_machine.Bus);
                _machine.Bus.Expansions.Insert(slot, _z80Card);
                return true;
            case "disk2":
            {
                Apple2Disk2Card? built = Apple2Disk2FirmwareLoader.Load(_disk2P5Path, _disk2P6Path).Card;
                if (built is null) return false;
                _disk2Slot = slot;
                _machine.Bus.Expansions.Insert(slot, built);
                for (int drive = 0; drive < _disk2Media.Length; drive++) _disk2Media[drive]?.InsertInto(built, drive);
                return true;
            }
            case Apple2Expansions.ProDosHddId:
                _hardDiskCard = new Apple2ProDosHardDiskCard(_machine.Bus);
                _machine.Bus.Expansions.Insert(slot, _hardDiskCard);
                return true;
            default:
                return false;
        }
    }
    public IReadOnlyList<Apple2DiskDriveStatus> DiskDrives
    {
        get
        {
            lock (_sync)
            {
                Apple2Disk2Card? card = GetDisk2CardUnsafe();
                return
                [
                    new(0, _disk2Media[0]?.Path, _disk2Media[0]?.Writable ?? false, card?.HasUnsavedChanges(0) ?? false),
                    new(1, _disk2Media[1]?.Path, _disk2Media[1]?.Writable ?? false, card?.HasUnsavedChanges(1) ?? false)
                ];
            }
        }
    }
    public EmulatorFirmwareStatus FirmwareStatus
    {
        get
        {
            lock (_sync) return new(_firmwareImage.MainDescription, _firmwareImage.ExtensionDescription,
                new Dictionary<string, string?> { ["E000"] = _firmwareSetting.Page0Path, ["E800"] = _firmwareSetting.Page1Path,
                    ["F000"] = _firmwareSetting.Page2Path, ["F800"] = _firmwareSetting.Page3Path },
                _firmwareImage.Error);
        }
    }

    public bool ConfigureFirmware(MachineFirmwareSetting setting)
    {
        Apple2FirmwareImage image = Apple2FirmwareLoader.Load(setting, _defaultRom);
        lock (_sync)
        {
            bool valid = image.Error is null;
            Apple2ExpansionBus expansions = _machine.Bus.Expansions;
            _rom = image.MainRom;
            _programmerAidRom = image.ProgrammerAidRom;
            _firmwareImage = image;
            _firmwareSetting = setting;
            _machine = CreateMachineUnsafe(expansions);
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return valid;
        }
    }

    public bool ConfigureDisk2Firmware(string? p5Path, string? p6Path)
    {
        Apple2Disk2FirmwareImage image = Apple2Disk2FirmwareLoader.Load(p5Path, p6Path);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (image.Error is not null)
            {
                _disk2FirmwareImage = image;
                return false;
            }
            _disk2P5Path = p5Path;
            _disk2P6Path = p6Path;
            Apple2ExpansionBus expansions = _machine.Bus.Expansions;
            int diskSlot = expansions.FindSlot<Apple2Disk2Card>();
            Apple2Disk2Card? oldCard = diskSlot >= 0 ? expansions.GetCard(diskSlot) as Apple2Disk2Card : null;
            int targetSlot = diskSlot >= 0 ? diskSlot : _disk2Slot;
            if (oldCard is not null)
                for (int drive = 0; drive < _disk2Media.Length; drive++)
                    if (_disk2Media[drive] is { } media) media.SaveFrom(oldCard, drive);
            if (diskSlot >= 0) _ = expansions.Remove(diskSlot);
            if (image.Card is { } card)
            {
                if (expansions.GetCard(targetSlot) is null)
                {
                    expansions.Insert(targetSlot, card);
                    for (int drive = 0; drive < _disk2Media.Length; drive++) _disk2Media[drive]?.InsertInto(card, drive);
                }
            }
            else Array.Clear(_disk2Media);
            _disk2FirmwareImage = image;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public void SetPaddle(int index, byte value) { lock (_sync) _machine.Bus.SetPaddle(index, value); }
    public void SetGameButton(int index, bool pressed) { lock (_sync) _machine.Bus.SetButton(index, pressed); }

    public void SetJoyportState(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        lock (_sync) _joyportCard?.SetPort(port, up, down, left, right, fire);
    }

    public bool SetJoyportCard(bool attached)
    {
        lock (_sync)
        {
            if ((_joyportCard is not null) == attached) return false;
            if (attached)
            {
                if (_machine.Bus.Expansions.GetCard(Apple2JoyportCard.Slot) is not null) return false;
                _joyportCard = new Apple2JoyportCard();
                _machine.Bus.Expansions.Insert(Apple2JoyportCard.Slot, _joyportCard);
            }
            else
            {
                int slot = _machine.Bus.Expansions.FindSlot<Apple2JoyportCard>();
                if (slot >= 0) _ = _machine.Bus.Expansions.Remove(slot);
                _joyportCard = null;
            }
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool SetLanguageCard(bool attached)
    {
        lock (_sync)
        {
            bool current = _machine.Bus.Expansions.GetCard(0) is Apple2LanguageCard;
            if (current == attached) return false;
            if (attached) _machine.Bus.Expansions.Insert(0, new Apple2LanguageCard());
            else _ = _machine.Bus.Expansions.Remove(0);
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool SetSuperSerialCard(bool attached, byte[]? rom = null)
    {
        lock (_sync)
        {
            if ((_superSerialCard is not null) == attached) return false;
            if (attached)
            {
                Apple2SuperSerialCard card = new(_serialEndpoint, rom ?? _superSerialRom);
                _machine.Bus.Expansions.Insert(Apple2SuperSerialCard.Slot, card);
                _superSerialCard = card;
                SerialSocket.Serve(card.Acia);
            }
            else
            {
                _ = _machine.Bus.Expansions.Remove(_machine.Bus.Expansions.FindSlot<Apple2SuperSerialCard>());
                _superSerialCard = null;
                SerialSocket.Serve((WpfApp4.Emu.Abstractions.Serial.ISerialMachinePort?)null);
            }
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureSuperSerialRom(byte[]? rom)
    {
        if (rom is { Length: not Apple2SuperSerialCard.RomLength }) return false;
        lock (_sync)
        {
            _superSerialRom = rom?.ToArray();
            if (_superSerialCard is not null)
            {
                int slot = _machine.Bus.Expansions.FindSlot<Apple2SuperSerialCard>();
                SerialSocket.Serve((WpfApp4.Emu.Abstractions.Serial.ISerialMachinePort?)null);
                _ = _machine.Bus.Expansions.Remove(slot);
                _superSerialCard = new Apple2SuperSerialCard(_serialEndpoint, _superSerialRom);
                _machine.Bus.Expansions.Insert(slot, _superSerialCard);
                SerialSocket.Serve(_superSerialCard.Acia);
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    public bool SetSilentypeCard(bool attached)
    {
        lock (_sync)
        {
            if ((_silentypeCard is not null) == attached) return false;
            if (attached)
            {
                if (_silentypeRom is null) return false;
                if (_machine.Bus.Expansions.GetCard(Apple2SilentypeCard.Slot) is not null) return false;
                Apple2SilentypeCard card = new(_silentypeRom);
                _machine.Bus.Expansions.Insert(Apple2SilentypeCard.Slot, card);
                _silentypeCard = card;
            }
            else
            {
                _ = _machine.Bus.Expansions.Remove(_machine.Bus.Expansions.FindSlot<Apple2SilentypeCard>());
                _silentypeCard = null;
            }
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureSilentypeRom(byte[]? rom)
    {
        if (rom is { Length: not Apple2SilentypeCard.RomLength }) return false;
        lock (_sync)
        {
            _silentypeRom = rom?.ToArray();
            if (_silentypeCard is not null)
            {
                int slot = _machine.Bus.Expansions.FindSlot<Apple2SilentypeCard>();
                _ = _machine.Bus.Expansions.Remove(slot);
                _silentypeCard = null;
                if (_silentypeRom is not null)
                {
                    _silentypeCard = new Apple2SilentypeCard(_silentypeRom);
                    _machine.Bus.Expansions.Insert(slot, _silentypeCard);
                }
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    public bool ConfigureParallelPrinterRom(byte[]? rom)
    {
        if (rom is { Length: not Apple2ParallelPrinterCard.RomLength }) return false;
        lock (_sync)
        {
            _parallelPrinterRom = rom?.ToArray();
            int slot = _machine.Bus.Expansions.FindSlot<Apple2ParallelPrinterCard>();
            if (slot >= 0 && _printerCapture is { } capture)
            {
                _ = _machine.Bus.Expansions.Remove(slot);
                _machine.Bus.Expansions.Insert(slot, new Apple2ParallelPrinterCard(value => _ = capture.Add(value), _parallelPrinterRom));
            }
            _version++;
            return true;
        }
    }

    public bool SetMemoryExpansionCard(bool attached, byte[]? rom = null)
    {
        lock (_sync)
        {
            if ((_memoryExpansionCard is not null) == attached) return false;
            if (attached)
            {
                Apple2MemoryExpansionCard card = new(rom ?? _memoryExpansionRom);
                _machine.Bus.Expansions.Insert(Apple2MemoryExpansionCard.Slot, card);
                _memoryExpansionCard = card;
            }
            else
            {
                _ = _machine.Bus.Expansions.Remove(Apple2MemoryExpansionCard.Slot);
                _memoryExpansionCard = null;
            }
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureMemoryExpansionRom(byte[]? rom)
    {
        if (rom is not null && rom.Length is not (Apple2MemoryExpansionCard.RomLength or 2 * 1024)) return false;
        lock (_sync)
        {
            _memoryExpansionRom = rom?.ToArray();
            if (_memoryExpansionCard is not null)
            {
                _ = _machine.Bus.Expansions.Remove(Apple2MemoryExpansionCard.Slot);
                _memoryExpansionCard = new Apple2MemoryExpansionCard(_memoryExpansionRom);
                _machine.Bus.Expansions.Insert(Apple2MemoryExpansionCard.Slot, _memoryExpansionCard);
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    public bool SetClockCard(bool attached, byte[]? rom = null)
    {
        lock (_sync)
        {
            if ((_clockCard is not null) == attached) return false;
            if (attached)
            {
                Apple2ClockCard card = new(rom ?? _clockRom);
                _machine.Bus.Expansions.Insert(Apple2ClockCard.Slot, card);
                _clockCard = card;
            }
            else
            {
                _ = _machine.Bus.Expansions.Remove(Apple2ClockCard.Slot);
                _clockCard = null;
            }
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureClockRom(byte[]? rom)
    {
        if (rom is not null && rom.Length is not (Apple2ClockCard.RomLength or 2 * 1024)) return false;
        lock (_sync)
        {
            _clockRom = rom?.ToArray();
            if (_clockCard is not null)
            {
                _ = _machine.Bus.Expansions.Remove(Apple2ClockCard.Slot);
                _clockCard = new Apple2ClockCard(_clockRom);
                _machine.Bus.Expansions.Insert(Apple2ClockCard.Slot, _clockCard);
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    public void InsertDisk(string filePath, int driveIndex = 0, bool writable = true)
    {
        ValidateDrive(driveIndex);
        Apple2Disk2Media media = Apple2Disk2Media.Open(filePath, writable);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            Apple2Disk2Card card = GetDisk2CardUnsafe()
                ?? throw new InvalidOperationException("The Disk II card is not installed.");
            if (media.SectorsPerTrack != card.SectorsPerTrack)
                throw new InvalidOperationException("Disk image sector count does not match the installed Disk II PROM pair.");
            MediaLocks.Claim(this, $"disk{driveIndex + 1}", media.Path, writable);
            SaveDiskUnsafe(card, driveIndex);
            if (_disk2Media[driveIndex] is { } current
                && string.Equals(current.Path, media.Path, StringComparison.OrdinalIgnoreCase))
                media = Apple2Disk2Media.Open(filePath, writable);
            _disk2Media[driveIndex] = media;
            media.InsertInto(card, driveIndex);
            _version++;
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        ValidateDrive(driveIndex);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_disk2Media[driveIndex] is null) return false;
            Apple2Disk2Card card = GetDisk2CardUnsafe()
                ?? throw new InvalidOperationException("The Disk II card is not installed.");
            SaveDiskUnsafe(card, driveIndex);
            for (int track = 0; track < Apple2Disk2Card.TrackCount; track++) card.SetTrack(driveIndex, track, null);
            card.SetWriteProtected(driveIndex, true);
            _disk2Media[driveIndex] = null;
            _version++;
            return true;
        }
    }

    public bool SaveDisk(int driveIndex = 0)
    {
        ValidateDrive(driveIndex);
        lock (_sync)
        {
            Apple2Disk2Card? card = GetDisk2CardUnsafe();
            return card is not null && SaveDiskUnsafe(card, driveIndex);
        }
    }

    public string? ActiveDiskPath
    {
        get { lock (_sync) return GetDisk2CardUnsafe() is { } card ? _disk2Media[card.ActiveDrive]?.Path : null; }
    }

    public bool SelectProfile(string profileId)
    {
        string? normalized = Profiles.FirstOrDefault(p => string.Equals(p.Id, profileId, StringComparison.OrdinalIgnoreCase))?.Id;
        if (normalized is null) return false;
        lock (_sync)
        {
            if (string.Equals(_selectedProfileId, normalized, StringComparison.OrdinalIgnoreCase)) return true;
            _selectedProfileId = normalized;
            _ = SetSaturn128kCardUnsafe(false);
            _ = SetGrapplerPlusCardUnsafe(false);
            _ = SetMouseCardUnsafe(false);
            _ = SetUthernet2CardUnsafe(false);
            _ = SetMockingboardCardUnsafe(false);
            _ = SetJoyportCard(false);
            if (normalized == "apple2-48k")
            {
                _ = SetLanguageCardUnsafe(false);
                _ = _printerHost.SetPrinter(null);
                _ = SetSuperSerialCardUnsafe(false);
                _ = SetEightyColumnCardUnsafe(false);
                _ = SetMemoryExpansionCardUnsafe(false);
                _ = SetClockCardUnsafe(false);
                _ = SetZ80CardUnsafe(false);
            }
            else if (normalized == "apple2-plus")
            {
                _ = SetLanguageCardUnsafe(true);
                _ = _printerHost.SetPrinter("fx80");
                _ = SetSuperSerialCardUnsafe(false);
                _ = SetEightyColumnCardUnsafe(false);
                _ = SetMemoryExpansionCardUnsafe(false);
                _ = SetClockCardUnsafe(false);
                _ = SetZ80CardUnsafe(false);
            }
            else if (normalized == "apple2-plus-gaming")
            {
                _ = SetLanguageCardUnsafe(true);
                _ = _printerHost.SetPrinter(null);
                _ = SetSuperSerialCardUnsafe(false);
                _ = SetEightyColumnCardUnsafe(false);
                _ = SetMemoryExpansionCardUnsafe(false);
                _ = SetClockCardUnsafe(false);
                _ = SetZ80CardUnsafe(false);
                _ = SetMockingboardCardUnsafe(true);
                _ = InsertCardInSlotUnsafe(2, Apple2Expansions.JoyportId);
            }
            else if (normalized == "apple2-plus-office")
            {
                _ = SetLanguageCardUnsafe(true);
                _ = _printerHost.SetPrinter("fx80");
                _ = SetSuperSerialCardUnsafe(true);
                _ = SetEightyColumnCardUnsafe(false);
                _ = SetMemoryExpansionCardUnsafe(false);
                _ = SetClockCardUnsafe(false);
                _ = SetZ80CardUnsafe(false);
            }
            else if (normalized == "apple2-plus-prodos")
            {
                _ = SetLanguageCardUnsafe(true);
                _ = _printerHost.SetPrinter("fx80");
                _ = SetSuperSerialCardUnsafe(false);
                _ = SetEightyColumnCardUnsafe(false);
                _ = SetMemoryExpansionCardUnsafe(true);
                _ = SetZ80CardUnsafe(false);
                _ = SetClockCardUnsafe(true);
            }
            else if (normalized == "apple2-plus-cpm")
            {
                _ = SetLanguageCardUnsafe(true);
                _ = _printerHost.SetPrinter("fx80");
                _ = SetSuperSerialCardUnsafe(true);
                _ = SetEightyColumnCardUnsafe(true);
                _ = SetMemoryExpansionCardUnsafe(false);
                _ = SetClockCardUnsafe(false);
                _ = SetZ80CardUnsafe(true);
            }
            _machine = CreateMachineUnsafe(_machine.Bus.Expansions);
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    private bool SetLanguageCardUnsafe(bool attached)
    {
        bool current = _machine.Bus.Expansions.GetCard(0) is Apple2LanguageCard;
        if (current == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(0) is not null) return false;
            _machine.Bus.Expansions.Insert(0, new Apple2LanguageCard());
        }
        else _ = _machine.Bus.Expansions.Remove(0);
        return true;
    }

    private bool SetMemoryExpansionCardUnsafe(bool attached)
    {
        if ((_memoryExpansionCard is not null) == attached) return false;
        if (attached)
        {
            _memoryExpansionCard = new Apple2MemoryExpansionCard(_memoryExpansionRom);
            _machine.Bus.Expansions.Insert(Apple2MemoryExpansionCard.Slot, _memoryExpansionCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2MemoryExpansionCard.Slot);
            _memoryExpansionCard = null;
        }
        return true;
    }

    private bool SetSuperSerialCardUnsafe(bool attached)
    {
        if ((_superSerialCard is not null) == attached) return false;
        if (attached)
        {
            _superSerialCard = new Apple2SuperSerialCard(_serialEndpoint, _superSerialRom);
            _machine.Bus.Expansions.Insert(Apple2SuperSerialCard.Slot, _superSerialCard);
            SerialSocket.Serve(_superSerialCard.Acia);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(_machine.Bus.Expansions.FindSlot<Apple2SuperSerialCard>());
            _superSerialCard = null;
            SerialSocket.Serve((WpfApp4.Emu.Abstractions.Serial.ISerialMachinePort?)null);
        }
        return true;
    }

    private bool SetClockCardUnsafe(bool attached)
    {
        if ((_clockCard is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2ClockCard.Slot) is not null) return false;
            _clockCard = new Apple2ClockCard(_clockRom);
            _machine.Bus.Expansions.Insert(Apple2ClockCard.Slot, _clockCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2ClockCard.Slot);
            _clockCard = null;
        }
        return true;
    }

    private bool SetEightyColumnCardUnsafe(bool attached)
    {
        if ((_eightyColumnCard is not null) == attached) return false;
        if (attached)
        {
            _eightyColumnCard = new Apple2EightyColumnCard(_eightyColumnRom);
            _machine.Bus.Expansions.Insert(Apple2EightyColumnCard.Slot, _eightyColumnCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2EightyColumnCard.Slot);
            _eightyColumnCard = null;
        }
        return true;
    }

    private bool SetZ80CardUnsafe(bool attached)
    {
        if ((_z80Card is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2Z80Card.Slot) is not null) return false;
            _z80Card = new Apple2Z80Card(_machine.Bus);
            _machine.Bus.Expansions.Insert(Apple2Z80Card.Slot, _z80Card);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2Z80Card.Slot);
            _z80Card = null;
        }
        return true;
    }

    public bool SetEightyColumnCard(bool attached, byte[]? rom = null)
    {
        lock (_sync)
        {
            if (rom is not null) _eightyColumnRom = rom.ToArray();
            if (!SetEightyColumnCardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureEightyColumnRom(byte[]? rom)
    {
        if (rom is { Length: not Apple2EightyColumnCard.RomLength }) return false;
        lock (_sync)
        {
            _eightyColumnRom = rom?.ToArray();
            if (_eightyColumnCard is not null)
            {
                _ = _machine.Bus.Expansions.Remove(Apple2EightyColumnCard.Slot);
                _eightyColumnCard = new Apple2EightyColumnCard(_eightyColumnRom);
                _machine.Bus.Expansions.Insert(Apple2EightyColumnCard.Slot, _eightyColumnCard);
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    public bool SetZ80Card(bool attached)
    {
        lock (_sync)
        {
            if (!SetZ80CardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    private bool SetSaturn128kCardUnsafe(bool attached)
    {
        if ((_saturn128kCard is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2Saturn128kCard.Slot) is not null) return false;
            _saturn128kCard = new Apple2Saturn128kCard();
            _machine.Bus.Expansions.Insert(Apple2Saturn128kCard.Slot, _saturn128kCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2Saturn128kCard.Slot);
            _saturn128kCard = null;
        }
        return true;
    }

    public bool SetSaturn128kCard(bool attached)
    {
        lock (_sync)
        {
            if (!SetSaturn128kCardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    private bool SetGrapplerPlusCardUnsafe(bool attached)
    {
        if ((_grapplerPlusCard is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2GrapplerPlusCard.Slot) is not null) return false;
            _grapplerPlusCard = new Apple2GrapplerPlusCard(value => _ = _printerCapture?.Add(value), _grapplerPlusRom);
            _machine.Bus.Expansions.Insert(Apple2GrapplerPlusCard.Slot, _grapplerPlusCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2GrapplerPlusCard.Slot);
            _grapplerPlusCard = null;
        }
        return true;
    }

    public bool SetGrapplerPlusCard(bool attached, byte[]? rom = null)
    {
        lock (_sync)
        {
            if (rom is not null) _grapplerPlusRom = rom.ToArray();
            if (!SetGrapplerPlusCardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureGrapplerPlusRom(byte[]? rom)
    {
        if (rom is not null && rom.Length != Apple2GrapplerPlusCard.RomLength2K && rom.Length != Apple2GrapplerPlusCard.RomLength4K)
            return false;
        lock (_sync)
        {
            _grapplerPlusRom = rom?.ToArray();
            if (_grapplerPlusCard is not null)
            {
                _ = _machine.Bus.Expansions.Remove(Apple2GrapplerPlusCard.Slot);
                _grapplerPlusCard = new Apple2GrapplerPlusCard(value => _ = _printerCapture?.Add(value), _grapplerPlusRom);
                _machine.Bus.Expansions.Insert(Apple2GrapplerPlusCard.Slot, _grapplerPlusCard);
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    private bool SetMouseCardUnsafe(bool attached)
    {
        if ((_mouseCard is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2MouseCard.Slot) is not null) return false;
            _mouseCard = new Apple2MouseCard(_mouseRom);
            _machine.Bus.Expansions.Insert(Apple2MouseCard.Slot, _mouseCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2MouseCard.Slot);
            _mouseCard = null;
        }
        return true;
    }

    public bool SetMouseCard(bool attached, byte[]? rom = null)
    {
        lock (_sync)
        {
            if (rom is not null) _mouseRom = rom.ToArray();
            if (!SetMouseCardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool ConfigureMouseRom(byte[]? rom)
    {
        if (rom is { Length: not Apple2MouseCard.RomLength }) return false;
        lock (_sync)
        {
            _mouseRom = rom?.ToArray();
            if (_mouseCard is not null)
            {
                _ = _machine.Bus.Expansions.Remove(Apple2MouseCard.Slot);
                _mouseCard = new Apple2MouseCard(_mouseRom);
                _machine.Bus.Expansions.Insert(Apple2MouseCard.Slot, _mouseCard);
                _machine.Reset();
                TotalCycles = 0;
                _speaker.Reset();
            }
            _version++;
            return true;
        }
    }

    public void SetMousePosition(int x, int y, bool buttonDown)
    {
        lock (_sync) _mouseCard?.SetPosition(x, y, buttonDown);
    }

    private bool SetUthernet2CardUnsafe(bool attached)
    {
        if ((_uthernet2Card is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2Uthernet2Card.Slot) is not null) return false;
            _uthernet2Card = new Apple2Uthernet2Card(_networkGate);
            _machine.Bus.Expansions.Insert(Apple2Uthernet2Card.Slot, _uthernet2Card);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2Uthernet2Card.Slot);
            _uthernet2Card = null;
        }
        return true;
    }

    public bool SetUthernet2Card(bool attached)
    {
        lock (_sync)
        {
            if (!SetUthernet2CardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    private bool SetMockingboardCardUnsafe(bool attached)
    {
        if ((_mockingboardCard is not null) == attached) return false;
        if (attached)
        {
            if (_machine.Bus.Expansions.GetCard(Apple2MockingboardCard.Slot) is not null) return false;
            _mockingboardCard = new Apple2MockingboardCard(Apple2Machine.ClockHz);
            _machine.Bus.Expansions.Insert(Apple2MockingboardCard.Slot, _mockingboardCard);
        }
        else
        {
            _ = _machine.Bus.Expansions.Remove(Apple2MockingboardCard.Slot);
            _mockingboardCard = null;
        }
        return true;
    }

    public bool SetMockingboardCard(bool attached)
    {
        lock (_sync)
        {
            if (!SetMockingboardCardUnsafe(attached)) return false;
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public bool SetProDosHardDiskCard(bool attached)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if ((_hardDiskCard is not null) == attached) return false;
            if (attached)
            {
                _hardDiskCard = new Apple2ProDosHardDiskCard(_machine.Bus);
                _machine.Bus.Expansions.Insert(Apple2ProDosHardDiskCard.Slot, _hardDiskCard);
            }
            else
            {
                _ = SaveHardDiskUnsafe();
                _ = _machine.Bus.Expansions.Remove(Apple2ProDosHardDiskCard.Slot);
                _hardDiskCard = null;
                _hardDiskPath = null;
                _hardDiskWritable = false;
                _hardDiskVersion = null;
            }
            _machine.Reset();
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return true;
        }
    }

    public void InsertHardDisk(string filePath, bool writable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string ext = Path.GetExtension(filePath);
        if (!ext.Equals(".hdv", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".po", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("ProDOS hard disk accepts .hdv or .po images.");
        string fullPath = Path.GetFullPath(filePath);
        byte[] image = File.ReadAllBytes(fullPath);
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            Apple2ProDosHardDiskCard card = _hardDiskCard
                ?? throw new InvalidOperationException("The ProDOS Hard Disk card is not installed.");
            MediaLocks.Claim(this, "hd1", fullPath, writable);
            _ = SaveHardDiskUnsafe();
            card.LoadImage(image, !writable);
            _hardDiskPath = fullPath;
            _hardDiskWritable = writable;
            _hardDiskVersion = writable ? MediaFileVersion.Of(fullPath) : null;
            _version++;
        }
    }

    public bool EjectHardDisk()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (_hardDiskPath is null || _hardDiskCard is null) return false;
            _ = SaveHardDiskUnsafe();
            _hardDiskCard.LoadImage(null);
            _hardDiskPath = null;
            _hardDiskWritable = false;
            _hardDiskVersion = null;
            _version++;
            return true;
        }
    }

    public bool SaveHardDisk()
    {
        lock (_sync) return SaveHardDiskUnsafe();
    }

    private bool SaveHardDiskUnsafe()
    {
        if (_hardDiskCard is not { HasUnsavedChanges: true } || !_hardDiskWritable || _hardDiskPath is null) return false;
        byte[]? data = _hardDiskCard.CopyImage();
        if (data is null) return false;
        string target = _hardDiskVersion!.PathToWrite(_hardDiskPath);
        if (target == _hardDiskPath && !File.Exists(_hardDiskPath + ".bak")) File.Copy(_hardDiskPath, _hardDiskPath + ".bak");
        File.WriteAllBytes(target, data);
        _hardDiskVersion.Wrote(_hardDiskPath, target);
        _hardDiskPath = target;
        _hardDiskCard.MarkSaved();
        return true;
    }

    public void PowerCycle()
    {
        lock (_sync)
        {
            _machine = CreateMachineUnsafe(_machine.Bus.Expansions);
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
        }
    }

    private Apple2Machine CreateMachineUnsafe(Apple2ExpansionBus expansions)
    {
        Apple2Machine machine = _selectedProfileId is "apple2-plus" or "apple2-plus-gaming" or "apple2-plus-office" or "apple2-plus-prodos" or "apple2-plus-cpm"
            && _plusRom is { Length: 12 * 1024 } plusRom
            ? Apple2Machine.Create(plusRom[4096..], expansions, _speaker.Toggle, _cassette, extendedRom: plusRom[..4096])
            : Apple2Machine.Create(_rom, expansions, _speaker.Toggle, _cassette, _programmerAidRom);
        if (_z80Card is not null)
        {
            int z80Slot = expansions.FindSlot<Apple2Z80Card>();
            if (z80Slot < 0) z80Slot = Apple2Z80Card.Slot;
            _ = expansions.Remove(z80Slot);
            _z80Card = new Apple2Z80Card(machine.Bus);
            expansions.Insert(z80Slot, _z80Card);
        }
        if (_hardDiskCard is not null)
        {
            int hddSlot = expansions.FindSlot<Apple2ProDosHardDiskCard>();
            if (hddSlot < 0) hddSlot = Apple2ProDosHardDiskCard.Slot;
            byte[]? existing = _hardDiskCard.CopyImage();
            bool wp = _hardDiskCard.IsWriteProtected;
            _ = expansions.Remove(hddSlot);
            _hardDiskCard = new Apple2ProDosHardDiskCard(machine.Bus);
            if (existing is not null) _hardDiskCard.LoadImage(existing, wp);
            expansions.Insert(hddSlot, _hardDiskCard);
        }
        return machine;
    }

    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; _speaker.Reset(); _version++; } }

    public void ResetAudioEpoch()
    {
        lock (_sync) _speaker.Reset(_machine.Machine.Cpu.TotalCycles);
    }

    public int ReadSamples(Span<short> destination)
    {
        lock (_sync)
        {
            int read = _speaker.ReadSamples(destination);
            return read;
        }
    }

    public void StartWavRecording(string filePath) { lock (_sync) _wavRecorder.Start(filePath, SampleRate); }
    public string? StopWavRecording() { lock (_sync) return _wavRecorder.Stop(); }

    public bool SetPrinter(string? profileId)
    {
        lock (_sync)
        {
            if (profileId is not null && _machine.Bus.Expansions.GetCard(_parallelPrinterSlot) is { } card
                && card is not Apple2ParallelPrinterCard) return false;
            return _printerHost.SetPrinter(profileId);
        }
    }
    public IReadOnlyList<PrintoutPage> RenderPrintout()
    {
        lock (_sync) return _printerHost.RenderPrintout();
    }
    public byte[] RawPrintout() => _printerHost.RawPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        return PrintoutExporter.SavePng(RenderPrintout(), filePath);
    }
    public void ClearPrintout()
    {
        lock (_sync)
        {
            _printerHost.Clear();
        }
        OnPrinterHostChanged();
    }
    internal Apple2ParallelPrinterCard? PrinterCardForTests
    {
        get { lock (_sync) return _machine.Bus.Expansions.GetCard(1) as Apple2ParallelPrinterCard; }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                if (!_machine.Bus.KeyboardStrobe && _pendingInput.TryDequeue(out byte key)) _machine.Bus.SendKey(key);
                long cycles;
                if (_z80Card is { IsZ80Active: true } z80)
                {
                    int z80Cycles = z80.Step();
                    cycles = Math.Max(1, z80Cycles / 2);
                    _machine.Bus.Expansions.Advance(cycles);
                }
                else
                {
                    cycles = _breakpoints.Count == 0 && _z80Card is null
                        ? _machine.Machine.Run(Math.Min(InputSliceCycles, budget - executed), CancellationToken.None).CyclesExecuted
                        : _machine.Machine.RunInstruction();
                }
                if (cycles <= 0) break;
                _machine.Bus.AdvanceCycles(cycles);
                executed += cycles;
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
            }

            TotalCycles += executed;
            SerialSocket.Serve(_superSerialCard?.Acia);
            _speaker.AdvanceToCycle(TotalCycles);
            CaptureSpeakerSamplesUnsafe();
            _version++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            long cycles;
            if (_z80Card is { IsZ80Active: true } z80)
            {
                cycles = Math.Max(1, z80.Step() / 2);
                _machine.Bus.Expansions.Advance(cycles);
            }
            else
            {
                cycles = _machine.Machine.RunInstruction();
            }
            _machine.Bus.AdvanceCycles(cycles);
            TotalCycles += cycles;
            SerialSocket.Serve(_superSerialCard?.Acia);
            _speaker.AdvanceToCycle(TotalCycles);
            CaptureSpeakerSamplesUnsafe();
            _version++;
        }
    }

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            string input = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', '\r');
            if (input.Length == 0 || _pendingInput.Count + input.Length > MaxPendingInput) return false;
            int accepted = 0;
            foreach (char character in input)
            {
                if (character is >= ' ' and <= '~' or '\r' or '\u0002')
                {
                    _pendingInput.Enqueue(character == '\u0002' ? (byte)character : (byte)char.ToUpperInvariant(character));
                    accepted++;
                }
            }
            return accepted > 0;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (_eightyColumnCard is { IsDisplayActive: true } card && _machine.Bus.TextMode)
            {
                int start = card.StartAddress;
                System.Text.StringBuilder text80 = new(Rows * (Apple2EightyColumnCard.Columns + 1));
                for (int row = 0; row < Rows; row++)
                {
                    for (int column = 0; column < Apple2EightyColumnCard.Columns; column++)
                        text80.Append(DecodeScreenCharacter(card.ReadVram(start + row * Apple2EightyColumnCard.Columns + column)));
                    if (row + 1 < Rows) text80.Append('\n');
                }
                return text80.ToString();
            }
            Apple2Bus bus = _machine.Bus;
            int pageAddress = bus.Page2 ? 0x0800 : 0x0400;
            int firstVisibleTextRow = bus.TextMode ? 0 : bus.MixedMode ? Rows - 4 : Rows;
            System.Text.StringBuilder text = new(Rows * (Columns + 1));
            for (int row = 0; row < Rows; row++)
            {
                for (int column = 0; column < Columns; column++)
                {
                    char character = row >= firstVisibleTextRow
                        ? DecodeScreenCharacter(bus.Peek((ushort)TextAddress(row, column, pageAddress)))
                        : ' ';
                    text.Append(character);
                }
                if (row + 1 < Rows) text.Append('\n');
            }
            return text.ToString();
        }
    }

    // perf-reviewed 2026-12-16: artifact color, Release best of five per 2,000 frames. Text 104.42 -> 106.00–107.31 ms, lo-res 48.96 -> 41.43–49.93 ms, HGR 118.21 -> 132.21–135.97 ms, 40 B in each mode.
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        Span<byte> cells = stackalloc byte[Columns * Rows];
        bool loRes;
        bool hiRes;
        bool textMode;
        bool mixedMode;
        bool scannedHiRes = false;
        bool eightyColumns = false;
        int graphicsRows;
        int textRowStart;
        Span<byte> cells80 = stackalloc byte[Apple2EightyColumnCard.Columns * Rows];
        lock (_sync)
        {
            if (lastVersion == _version) return false;
            Apple2Bus bus = _machine.Bus;
            textMode = bus.TextMode;
            eightyColumns = textMode && _eightyColumnCard is { IsDisplayActive: true };
            int expectedLength = eightyColumns
                ? Apple2EightyColumnCard.Columns * _font.GlyphWidth * Rows * _font.GlyphHeight * 2
                : RasterWidth * RasterHeight;
            if (bgra.Length != expectedLength) return false;
            lastVersion = _version;
            if (eightyColumns && _eightyColumnCard is { } card80)
            {
                int start = card80.StartAddress;
                for (int i = 0; i < cells80.Length; i++) cells80[i] = card80.ReadVram(start + i);
            }
            mixedMode = !textMode && bus.MixedMode;
            loRes = !textMode && !bus.HiRes;
            hiRes = !textMode && bus.HiRes;
            graphicsRows = mixedMode ? (Rows - 4) * 8 : RasterHeight;
            textRowStart = textMode ? 0 : mixedMode ? Rows - 4 : Rows;
            int pageAddress = bus.Page2 ? 0x0800 : 0x0400;
            if (hiRes)
            {
                byte[] hiResBytes = _hiResBytes ??= new byte[RasterHeight * HiResBytesPerRow];
                int hiresPageAddress = bus.Page2 ? 0x4000 : 0x2000;
                byte[] textMask = _hiResTextMask ??= new byte[RasterHeight * HiResBytesPerRow];
                byte[] previousBits = _hiResPreviousBits ??= new byte[RasterHeight];
                bool scanned = bus.TryCopyScannedHiRes(hiResBytes, textMask, previousBits);
                scannedHiRes = scanned;
                if (!scanned)
                    for (int row = 0; row < graphicsRows; row++)
                        for (int column = 0; column < HiResBytesPerRow; column++)
                            hiResBytes[row * HiResBytesPerRow + column] = bus.Peek((ushort)HiResAddress(row, column, hiresPageAddress));
            }
            if (!eightyColumns && !scannedHiRes)
            {
                int firstCellRow = loRes ? 0 : textRowStart;
                for (int row = firstCellRow; row < Rows; row++)
                {
                    for (int column = 0; column < Columns; column++)
                        cells[row * Columns + column] = bus.Peek((ushort)TextAddress(row, column, pageAddress));
                }
            }
        }
        if (hiRes && scannedHiRes)
        {
            RenderNtscHiRes(_hiResBytes!, _hiResTextMask!, _hiResPreviousBits!, bgra);
            RenderScannedText(_hiResBytes!, _hiResTextMask!, bgra);
            return true;
        }
        if (hiRes) RenderHiRes(_hiResBytes!, bgra, graphicsRows);
        else if (loRes) RenderLoRes(cells, bgra, graphicsRows / 8);
        if (eightyColumns) Render80Columns(_font, cells80, bgra);
        else if (textMode) TextCellRenderer.Render(_font, cells, Columns, bgra, Foreground, Background);
        else if (mixedMode)
        {
            int firstCell = textRowStart * Columns;
            TextCellRenderer.Render(_font, cells.Slice(firstCell), Columns,
                bgra[(textRowStart * _font.GlyphHeight * RasterWidth)..], Foreground, Background);
        }
        return true;
    }

    private void RenderScannedText(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> textMask, Span<uint> bgra)
    {
        for (int line = 160; line < RasterHeight; line++)
        {
            for (int column = 0; column < Columns; column++)
            {
                if (textMask[line * Columns + column] == 0) continue;
                byte code = bytes[line * Columns + column];
                byte pixels = _font.GetGlyphRows(code)[line % _font.GlyphHeight];
                int offset = line * RasterWidth + column * _font.GlyphWidth;
                for (int x = 0; x < _font.GlyphWidth; x++)
                    bgra[offset + x] = (pixels & (0x80 >> x)) != 0 ? Foreground : Background;
            }
        }
    }

    // The active signal is decoded with a narrow-band NTSC chroma filter.
    // perf-reviewed 2026-12-18: Release 10 frames, best of 5, 25.282 -> 24.453 ms, 0 B.
    private static void RenderNtscHiRes(ReadOnlySpan<byte> bytes, ReadOnlySpan<byte> textMask,
        ReadOnlySpan<byte> previousBits, Span<uint> bgra)
    {
        Span<byte> graphics = stackalloc byte[HiResBytesPerRow];
        for (int line = 0; line < RasterHeight; line++)
        {
            int offset = line * HiResBytesPerRow;
            ReadOnlySpan<byte> row = bytes.Slice(offset, HiResBytesPerRow);
            ReadOnlySpan<byte> mask = textMask.Slice(offset, HiResBytesPerRow);
            if (line >= 160 && mask.IndexOf((byte)0) < 0) continue; // Rendered as text below.
            if (line >= 160 && mask.Contains((byte)1))
            {
                row.CopyTo(graphics);
                for (int column = 0; column < graphics.Length; column++)
                    if (mask[column] != 0) graphics[column] = 0;
                Apple2NtscSignal.DecodeHiResLine(graphics, bgra.Slice(line * RasterWidth, RasterWidth), HiResArtifactPalette, previousBits[line] != 0);
            }
            else Apple2NtscSignal.DecodeHiResLine(row, bgra.Slice(line * RasterWidth, RasterWidth), HiResArtifactPalette, previousBits[line] != 0);
        }
    }

    private static void Render80Columns(RasterGlyphFont font, ReadOnlySpan<byte> cells, Span<uint> bgra)
    {
        const int width80 = Apple2EightyColumnCard.Columns * 7; // 560 px
        int glyphWidth = font.GlyphWidth;
        for (int row = 0; row < Rows; row++)
        {
            for (int col = 0; col < Apple2EightyColumnCard.Columns; col++)
            {
                byte raw = cells[row * Apple2EightyColumnCard.Columns + col];
                // Videx 80-column VRAM stores 7-bit ASCII (0x20..0x7F) or high-bit Apple II ASCII (0xA0..0xFF); map both to normal white-on-black glyphs.
                byte code = (raw & 0x80) != 0 ? raw : (byte)(raw < 0x20 ? raw | 0xC0 : raw | 0x80);
                ReadOnlySpan<byte> glyphRows = font.GetGlyphRows(code);
                int xBase = col * glyphWidth;
                for (int gy = 0; gy < 8; gy++)
                {
                    byte bits = glyphRows[gy];
                    int dst0 = (row * 16 + gy * 2) * width80 + xBase;
                    int dst1 = dst0 + width80;
                    for (int gx = 0; gx < glyphWidth; gx++)
                    {
                        uint pixel = (bits & (0x80 >> gx)) != 0 ? Foreground : Background;
                        bgra[dst0 + gx] = pixel;
                        bgra[dst1 + gx] = pixel;
                    }
                }
            }
        }
    }

    // Apple II Reference Manual, pp. 19-20: pixel phase, adjacent dots and byte bit 7 select the six HGR artifact colors.
    private static void RenderHiRes(ReadOnlySpan<byte> bytes, Span<uint> bgra, int rows = RasterHeight)
    {
        for (int row = 0; row < rows; row++)
        {
            int sourceOffset = row * HiResBytesPerRow;
            int destinationOffset = row * RasterWidth;
            for (int column = 0; column < HiResBytesPerRow; column++)
            {
                byte data = bytes[sourceOffset + column];
                byte previous = column == 0 ? (byte)0 : bytes[sourceOffset + column - 1];
                byte next = column + 1 == HiResBytesPerRow ? (byte)0 : bytes[sourceOffset + column + 1];
                int x = column * 7;
                for (int bit = 0; bit < 7; bit++)
                {
                    bool lit = (data & (1 << bit)) != 0;
                    if (!lit)
                    {
                        bgra[destinationOffset + x + bit] = HiResBlack;
                        continue;
                    }

                    bool leftLit = bit == 0 ? (previous & 0x40) != 0 : (data & (1 << (bit - 1))) != 0;
                    bool rightLit = bit == 6 ? (next & 0x01) != 0 : (data & (1 << (bit + 1))) != 0;
                    uint color = leftLit || rightLit
                        ? HiResWhite
                        : HiResArtifactPalette[((data >> 7) << 1) | ((x + bit) & 1)];
                    bgra[destinationOffset + x + bit] = color;
                }
            }
        }
    }

    private static void RenderLoRes(ReadOnlySpan<byte> cells, Span<uint> bgra, int rows = Rows)
    {
        for (int row = 0; row < rows; row++)
        {
            for (int column = 0; column < Columns; column++)
            {
                byte cell = cells[row * Columns + column];
                int x = column * 7;
                int y = row * 8;
                uint topColor = LoresPalette[cell & 0x0F];
                uint bottomColor = LoresPalette[cell >> 4];
                for (int halfRow = 0; halfRow < 4; halfRow++)
                {
                    bgra.Slice((y + halfRow) * RasterWidth + x, 7).Fill(topColor);
                    bgra.Slice((y + halfRow + 4) * RasterWidth + x, 7).Fill(bottomColor);
                }
            }
        }
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return [new("PC", (uint)cpu.GetRegister("PC"), 16), new("A", (uint)cpu.GetRegister("A"), 8),
                new("X", (uint)cpu.GetRegister("X"), 8), new("Y", (uint)cpu.GetRegister("Y"), 8),
                new("SP", (uint)cpu.GetRegister("SP"), 8), new("P", (uint)cpu.GetRegister("P"), 8)];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++) bytes[i] = _machine.Bus.Peek(unchecked((ushort)(address + (uint)i)));
            return bytes;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync) return Disassembler6502.Disassemble((ushort)address, instructionCount, _machine.Bus.Peek,
            (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints);
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address)) return true;
            _ = _breakpoints.Remove((ushort)address);
            return false;
        }
    }
    public void ClearBreakpoints() { lock (_sync) { _breakpoints.Clear(); BreakpointHit = false; } }
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order().Select(static item => (uint)item)]; }
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;

    public void InsertTape(string path, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Apple II cassette images must be WAV files.");
        if (File.Exists(path) && new FileInfo(path).Length > MaxTapeFileBytes) throw new InvalidDataException("The cassette image is too large.");
        if (!File.Exists(path) && !writable) throw new FileNotFoundException("Apple II cassette image was not found.", path);

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Claim(this, "tape", path, writable);
            _cassette.Insert(path, writable);
            _version++;
        }
    }

    public bool ControlTape(string action)
    {
        ArgumentNullException.ThrowIfNull(action);
        lock (_sync)
        {
            if (!_cassette.Deck.HasTape) return false;
            switch (action.ToUpperInvariant())
            {
                case "PLAY": _cassette.Play(); break;
                case "RECORD": _cassette.Record(); break;
                case "STOP": _cassette.Stop(); break;
                case "REWIND": _cassette.Rewind(); break;
                case "EJECT": _cassette.Eject(); break;
                default: return false;
            }
            _version++;
            return true;
        }
    }

    public Apple2TapeStatus ReadTapeStatus()
    {
        lock (_sync)
        {
            CassetteDeck deck = _cassette.Deck;
            return new(deck.ImagePath, deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable);
        }
    }

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = new(4);
                for (int drive = 0; drive < _disk2Media.Length; drive++)
                    if (_disk2Media[drive] is { } disk) media.Add(new($"disk{drive + 1}", disk.Path, disk.Writable));
                if (_hardDiskPath is not null) media.Add(new("hd1", _hardDiskPath, _hardDiskWritable));
                if (_cassette.Deck.ImagePath is { } path) media.Add(new("tape", path, _cassette.Deck.IsWritable));
                return media;
            }
        }
    }

    public void Dispose()
    {
        SerialSocket.Serve((WpfApp4.Emu.Abstractions.Serial.ISerialMachinePort?)null);
        _printerHost.Changed -= OnPrinterHostChanged;
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }

    private void AttachPrinterFromHost(PrinterProfile? profile, PrintCapture? capture)
    {
        lock (_sync)
        {
            Apple2ExpansionBus expansions = _machine.Bus.Expansions;
            int existingSlot = expansions.FindSlot<Apple2ParallelPrinterCard>();
            if (existingSlot >= 0) _ = expansions.Remove(existingSlot);
            int targetSlot = existingSlot >= 0 ? existingSlot : _parallelPrinterSlot;
            _printerCapture = profile is not null ? capture : null;
            if (profile is not null && capture is not null && expansions.GetCard(targetSlot) is null)
                expansions.Insert(targetSlot, new Apple2ParallelPrinterCard(value => _ = capture.Add(value), _parallelPrinterRom));
        }
    }

    private void OnPrinterHostChanged() => PrinterChanged?.Invoke(this, EventArgs.Empty);

    private void CaptureSpeakerSamplesUnsafe()
    {
        int count = _speaker.ReadGeneratedSamples(_wavSamples);
        if (count > 0 && _wavRecorder.IsRecording) _wavRecorder.WriteSamples(_wavSamples.AsSpan(0, count));
    }

    private Apple2Disk2Card? GetDisk2CardUnsafe() => _machine.Bus.Expansions.FindCard<Apple2Disk2Card>();

    private bool SaveDiskUnsafe(Apple2Disk2Card card, int driveIndex) =>
        _disk2Media[driveIndex]?.SaveFrom(card, driveIndex) ?? false;

    private static void ValidateDrive(int driveIndex)
    {
        if ((uint)driveIndex >= Apple2Disk2Card.DriveCount) throw new ArgumentOutOfRangeException(nameof(driveIndex));
    }

    public bool CanWriteMemory => true;
    public void WriteMemory(uint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_sync)
        {
            for (int i = 0; i < data.Length; i++) _machine.Machine.Bus.Write(unchecked((ushort)(address + (uint)i)), data[i]);
            _version++;
        }
    }

    public byte[] SaveState()
    {
        lock (_sync) return JsonSerializer.SerializeToUtf8Bytes(new Apple2SaveState(SaveStateVersion, TotalCycles,
            _machine.Machine.Cpu.Capture(), _machine.Bus.CaptureState(), _disk2Media[0]?.CaptureState(), _disk2Media[1]?.CaptureState()));
    }

    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        Apple2SaveState? state = JsonSerializer.Deserialize<Apple2SaveState>(data);
        if (state is not { Version: SaveStateVersion, Bus.Ram.Length: Apple2Bus.RamLength, Cpu: not null }
            || state.TotalCycles < 0 || !ValidDiskState(state.Drive1) || !ValidDiskState(state.Drive2)
            || state.Bus.Disk2 is null && (state.Drive1 is not null || state.Drive2 is not null))
            throw new InvalidDataException("Invalid Apple II state.");
        int stateSectorsPerTrack = state.Bus.Disk2?.SectorsPerTrack ?? 0;
        if (state.Drive1 is { } firstMedia && MediaSectorCount(firstMedia) != stateSectorsPerTrack
            || state.Drive2 is { } secondMedia && MediaSectorCount(secondMedia) != stateSectorsPerTrack)
            throw new InvalidDataException("Invalid Apple II state disk format.");
        if (state.Drive1 is { } first && state.Drive2 is { } second
            && string.Equals(Path.GetFullPath(first.Path), Path.GetFullPath(second.Path), StringComparison.OrdinalIgnoreCase)
            && (first.Writable || second.Writable)) throw new InvalidDataException("Invalid Apple II state.");
        lock (_sync)
        {
            try
            {
                _machine.Bus.ValidateState(state.Bus);
                Apple2Machine.Create(_rom).Machine.Cpu.Restore(state.Cpu);
            }
            catch (Exception exception) when (exception is ArgumentException or InvalidOperationException or JsonException or NullReferenceException)
            {
                throw new InvalidDataException("Invalid Apple II state.", exception);
            }
        }
        Apple2Disk2Media?[] restoredMedia = new Apple2Disk2Media?[Apple2Disk2Card.DriveCount];
        bool[] writable = new bool[Apple2Disk2Card.DriveCount];
        Apple2Disk2MediaState?[] savedMedia = [state.Drive1, state.Drive2];
        for (int drive = 0; drive < savedMedia.Length; drive++)
            if (savedMedia[drive] is { } saved) restoredMedia[drive] = Apple2Disk2Media.RestoreState(saved, out writable[drive]);

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            _machine.Bus.ValidateState(state.Bus);
            Apple2Disk2Media?[] previousMedia = _disk2Media.ToArray();
            Apple2Disk2Card? previousCard = GetDisk2CardUnsafe();
            Array.Clear(_disk2Media);
            try
            {
                for (int drive = 0; drive < restoredMedia.Length; drive++)
                    if (restoredMedia[drive] is { } media)
                        MediaLocks.Claim(this, $"disk{drive + 1}", media.Path, writable[drive]);
                if (previousCard is { } card)
                    for (int drive = 0; drive < previousMedia.Length; drive++)
                        if (previousMedia[drive] is { } previous) previous.SaveFrom(card, drive);
                _machine.Bus.RestoreState(state.Bus);
                _machine.Machine.Cpu.Restore(state.Cpu);
                restoredMedia.CopyTo(_disk2Media, 0);
                if (GetDisk2CardUnsafe() is { } restoredCard)
                    for (int drive = 0; drive < restoredMedia.Length; drive++)
                        restoredCard.SetWriteProtected(drive, restoredMedia[drive] is null || !writable[drive]);
                TotalCycles = state.TotalCycles;
                _speaker.Reset(TotalCycles);
                _version++;
            }
            catch
            {
                previousMedia.CopyTo(_disk2Media, 0);
                throw;
            }
        }
    }

    private static bool ValidDiskState(Apple2Disk2MediaState? state)
    {
        if (state is null) return true;
        if (string.IsNullOrWhiteSpace(state.Path) || !Path.IsPathFullyQualified(state.Path)) return false;
        string extension = Path.GetExtension(state.Path);
        return extension.Equals(".d13", StringComparison.OrdinalIgnoreCase)
            ? state.Contents is { Length: Apple2Disk2Codec13.ImageSize }
            : (extension.Equals(".do", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".dsk", StringComparison.OrdinalIgnoreCase)
                || extension.Equals(".po", StringComparison.OrdinalIgnoreCase))
                && state.Contents is { Length: Apple2Disk2Card.ImageSize };
    }

    private static int MediaSectorCount(Apple2Disk2MediaState state) =>
        Path.GetExtension(state.Path).Equals(".d13", StringComparison.OrdinalIgnoreCase)
            ? Apple2Disk2Codec13.SectorCount
            : Apple2Disk2Card.SectorCount;

    private static int TextAddress(int row, int column, int pageAddress = 0x0400) =>
        pageAddress + ((row & 7) << 7) + ((row >> 3) * Columns) + column;

    // Interleaved scan-line layout follows Apple II Reference Manual, p. 82: https://apple2history.org/dl/Apple_II_Redbook.pdf#page=82.
    private static int HiResAddress(int row, int column, int pageAddress) =>
        pageAddress + ((row & 7) << 10) + (((row >> 3) & 7) << 7) + ((row >> 6) * 0x28) + column;

    private static char DecodeScreenCharacter(byte value)
    {
        int character = value & 0x3F;
        return (char)(character < 0x20 ? character + 0x40 : character);
    }

    private static RasterGlyphFont LoadCharacterFont()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", RomFolder, CharacterRomFileName);
        return File.Exists(path) && new FileInfo(path).Length == 2048
            ? Apple2CharacterFont.Create(File.ReadAllBytes(path))
            : Apple2CharacterFont.CreateFallback();
    }

    private static byte[] LoadRom()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", RomFolder, RomFileName);
        if (File.Exists(path) && new FileInfo(path).Length == Apple2Machine.RomLength) return File.ReadAllBytes(path);
        return Apple2DiagnosticRom.Create();
    }

    private static byte[]? LoadPlusRom()
    {
        string path = Path.Combine(AppContext.BaseDirectory, "roms", RomFolder, PlusRomFileName);
        return File.Exists(path) && new FileInfo(path).Length == 12 * 1024 ? File.ReadAllBytes(path) : null;
    }
}
