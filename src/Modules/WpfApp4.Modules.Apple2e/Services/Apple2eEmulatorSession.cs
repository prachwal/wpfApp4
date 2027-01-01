using System.IO;
using System.Text.Json;
using WpfApp4.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Apple2;
using WpfApp4.Emu.Machines.Apple2e;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Apple2e.Services;

public sealed record Apple2eTapeStatus(string? Path, string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool Writable);
public sealed record Apple2eDisk2FirmwareStatus(string? P5Name, string? P6Name, string? Error, bool Installed);
public sealed record Apple2eDiskDriveStatus(int DriveIndex, string? Path, bool Writable, bool UnsavedChanges);

public sealed class Apple2eEmulatorSession : IRasterMachineSession, IMediaHolder, IWavRecordingSession, IAudioStreamAvailability,
    IEmulatorPrinterNotifications, IDisposable
{
    public const int Columns = 40;
    public const int EightyColumns = 80;
    public const int Rows = 24;
    private const int RasterWidth = 280;
    private const int RasterHeight = 192;
    private const int DoubleWidth = 560;
    private const int DoubleHeight = 384;
    private const int HiResBytesPerRow = 40;
    public const int FramesPerSecond = 60;
    private const int InputSliceCycles = 256;
    private const int MaxPendingInput = 4096;
    private const long MaxTapeFileBytes = 256L * 1024 * 1024;
    public const string RomFolder = "apple2e";
    public const string CardRomFolder = "apple2";
    public const string RomFileName = "apple2e_enhanced.rom";
    public const string VideoRomFileName = "apple2e_video.rom";
    public const string DefaultSuperSerialRomFileName = "super_serial_341-0065-A.bin";
    public const string DefaultParallelPrinterRomFileName = "parallel_centronics.bin";
    public const string DefaultMemoryExpansionRomFileName = "slinky_341-0344A.bin";
    public const string DefaultClockRomFileName = "timemaster_rev5.bin";
    public const string DefaultGrapplerPlusRomFileName = "grappler_plus_3.2.bin";
    public const string DefaultDisk2P5RomFileName = "disk2_16_p5_341-0027.bin";
    public const string DefaultDisk2P6RomFileName = "disk2_16_p6_341-0028.bin";
    private const uint Foreground = 0xFFE8E3D2;
    private const uint Background = 0xFF17191C;
    private const uint HiResBlack = 0xFF000000;
    private const uint HiResWhite = 0xFFFFFFFF;
    private static readonly uint[] HiResArtifactPalette = [0xFFD660EF, 0xFF68E043, 0xFF4BB8F1, 0xFFE6792E];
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
    private byte[]? _doubleHiResAuxBytes;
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
    private byte[]? _disk2P5Rom;
    private byte[]? _disk2P6Rom;
    private readonly Apple2Speaker _speaker = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    public SerialSocket SerialSocket { get; } = new();
    private readonly PrinterHost _printerHost;
    private readonly Apple2eDisk2Media?[] _disk2Media = new Apple2eDisk2Media?[Apple2Disk2Card.DriveCount];
    private readonly short[] _wavSamples = new short[2_048];
    private readonly byte[] _defaultRom = LoadRom();
    private readonly byte[]? _defaultVideoRom = LoadVideoRom();
    private byte[] _rom;
    private string _selectedProfileId = "apple2e-enhanced";
    private Apple2eFirmwareImage _firmwareImage;
    private MachineFirmwareSetting _firmwareSetting = new();
    private RasterGlyphFont _primaryFont;
    private RasterGlyphFont _altFont;
    private Apple2eMachine _machine;
    private long _version;

    public Apple2eEmulatorSession()
    {
        MediaLocks.Register(this);
        _networkGate = new HostNetworkGate(new NetworkOptions(), _networkConsent);
        _speaker.SetExtraAudioSource(() => _mockingboardCard?.MixedSample ?? 0);
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinterFromHost);
        _printerHost.Changed += OnPrinterHostChanged;
        _firmwareImage = Apple2eFirmwareLoader.Load(new(), _defaultRom, _defaultVideoRom);
        _rom = _firmwareImage.MainRom;
        (_primaryFont, _altFont) = _firmwareImage.VideoRom is { Length: 4096 } vrom
            ? Apple2eCharacterFont.Create(vrom)
            : Apple2eCharacterFont.CreateFallback();
        LoadDefaultCardRomsUnsafe();
        _machine = CreateMachineUnsafe(new Apple2ExpansionBus());
        ApplyProfileUnsafe("apple2e-enhanced");
    }

    public int ClockHz => Apple2eMachine.ClockHz;
    public int SampleRate => Apple2Speaker.SampleRate;
    public bool HasAudioStream => true;
    public event EventHandler? PrinterChanged;
    public PrinterStatus? PrinterStatus => _printerHost.Status is { } status
        ? new PrinterStatus(status.ProfileId, status.Name, null, status.BytesReceived, status.Overflowed)
        : null;
    public bool IsRecordingWav => _wavRecorder.IsRecording;
    public int FrameWidth { get { lock (_sync) return IsWideDisplayActiveUnsafe() ? DoubleWidth : RasterWidth; } }
    public int FrameHeight { get { lock (_sync) return IsWideDisplayActiveUnsafe() ? DoubleHeight : RasterHeight; } }
    public long TotalCycles { get; private set; }
    public bool BreakpointHit { get; private set; }
    public string SelectedProfileId { get { lock (_sync) return _selectedProfileId; } }
    public IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> SystemRomFiles(string profileId) =>
        [new("system", ["apple2e/apple2e_enhanced.rom"])];
    public bool SystemRomExists(string path) => FindRomPath(RomFolder, Path.GetFileName(path)) is not null;
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
    [
        new("apple2e-enhanced", "Apple IIe Enhanced · 128 KiB (1985)"),
        new("apple2e-gaming", "Apple IIe · Gaming (Mockingboard + Joystick)"),
        new("apple2e-prodos", "Apple IIe · ProDOS (1 MiB + RTC + HDD)")
    ];
    int IRasterMachineSession.FrameWidth => FrameWidth;
    int IRasterMachineSession.FrameHeight => FrameHeight;
    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public bool HasSuperSerialCard { get { lock (_sync) return _superSerialCard is not null; } }
    public bool HasSilentypeCard { get { lock (_sync) return _silentypeCard is not null; } }
    public bool HasMemoryExpansionCard { get { lock (_sync) return _memoryExpansionCard is not null; } }
    public bool HasClockCard { get { lock (_sync) return _clockCard is not null; } }
    public bool HasGrapplerPlusCard { get { lock (_sync) return _grapplerPlusCard is not null; } }
    public bool HasMouseCard { get { lock (_sync) return _mouseCard is not null; } }
    public bool HasUthernet2Card { get { lock (_sync) return _uthernet2Card is not null; } }
    public bool HasMockingboardCard { get { lock (_sync) return _mockingboardCard is not null; } }
    public bool HasJoyportCard { get { lock (_sync) return _joyportCard is not null; } }
    public bool HasZ80Card { get { lock (_sync) return _z80Card is not null; } }
    public bool HasProDosHardDiskCard { get { lock (_sync) return _hardDiskCard is not null; } }
    public bool HasDisk2Card { get { lock (_sync) return _machine.Bus.Expansions.FindCard<Apple2Disk2Card>() is not null; } }

    public string? SilentypeUnavailableReasonKey { get { lock (_sync) return _silentypeRom is null ? "Apple2_SilentypeRomMissing" : null; } }
    public string? MouseUnavailableReasonKey { get { lock (_sync) return _mouseRom is null ? "Apple2_MouseRomMissing" : null; } }

    public bool IsNetworkConsentGranted
    {
        get => _networkConsent.Granted;
        set => _networkConsent.Set(value);
    }

    public string? MainRomDescription { get { lock (_sync) return _firmwareImage.MainDescription; } }
    public string? VideoRomDescription { get { lock (_sync) return _firmwareImage.VideoDescription; } }
    public string? FirmwareError { get { lock (_sync) return _firmwareImage.Error; } }
    public string? SuperSerialRomPath => _firmwareSetting.SuperSerialRomPath;
    public string? SilentypeRomPath => _firmwareSetting.SilentypeRomPath;
    public string? ParallelPrinterRomPath => _firmwareSetting.ParallelPrinterRomPath;
    public string? MemoryExpansionRomPath => _firmwareSetting.MemoryExpansionRomPath;
    public string? ClockRomPath => _firmwareSetting.ClockRomPath;
    public string? GrapplerPlusRomPath => _firmwareSetting.GrapplerPlusRomPath;
    public string? MouseRomPath => _firmwareSetting.MouseRomPath;
    public string? Disk2P5Path => _disk2P5Path;
    public string? Disk2P6Path => _disk2P6Path;
    public string? HardDiskPath { get { lock (_sync) return _hardDiskPath; } }
    public bool HardDiskWritable { get { lock (_sync) return _hardDiskWritable; } }
    public bool HardDiskUnsavedChanges { get { lock (_sync) return _hardDiskCard?.HasUnsavedChanges ?? false; } }

    public Apple2eDisk2FirmwareStatus Disk2FirmwareStatus
    {
        get
        {
            lock (_sync)
            {
                bool installed = HasDisk2Card;
                return new(
                    _disk2P5Path is not null ? Path.GetFileName(_disk2P5Path) : (_disk2P5Rom is not null ? DefaultDisk2P5RomFileName : null),
                    _disk2P6Path is not null ? Path.GetFileName(_disk2P6Path) : (_disk2P6Rom is not null ? DefaultDisk2P6RomFileName : null),
                    null, installed);
            }
        }
    }

    public Apple2eTapeStatus TapeStatus
    {
        get
        {
            lock (_sync)
            {
                CassetteDeck deck = _cassette.Deck;
                return new(deck.ImagePath, deck.ImagePath is { } p ? Path.GetFileName(p) : null,
                    deck.Mode, deck.Position, deck.Length, deck.IsWritable);
            }
        }
    }

    public string CpuName { get { lock (_sync) return _machine.Machine.Cpu.Name; } }
    public bool InstructionBoundary { get { lock (_sync) return _machine.Machine.Cpu is Cpu6502 cpu && cpu.InstructionBoundary; } }
    public uint ProgramCounter { get { lock (_sync) return _machine.Machine.Cpu.ProgramCounter; } }
    public static bool SupportsSaveStates => false;

    private bool IsWideDisplayActiveUnsafe()
    {
        Apple2eBus bus = _machine.Bus;
        return bus.EightyColumns;
    }

    public bool SelectProfile(string profileId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileId);
        lock (_sync)
        {
            if (!Profiles.Any(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase))) return false;
            ApplyProfileUnsafe(profileId);
            return true;
        }
    }

    private void ApplyProfileUnsafe(string profileId)
    {
        _selectedProfileId = Profiles.First(p => p.Id.Equals(profileId, StringComparison.OrdinalIgnoreCase)).Id;
        var expansions = new Apple2ExpansionBus();
        _superSerialCard = null;
        _silentypeCard = null;
        _memoryExpansionCard = null;
        _clockCard = null;
        _grapplerPlusCard = null;
        _mouseCard = null;
        _uthernet2Card = null;
        _mockingboardCard = null;
        _joyportCard = null;
        _z80Card = null;
        _hardDiskCard = null;

        if (_selectedProfileId.Equals("apple2e-gaming", StringComparison.OrdinalIgnoreCase))
        {
            _mockingboardCard = new Apple2MockingboardCard();
            expansions.Insert(4, _mockingboardCard);
            _joyportCard = new Apple2JoyportCard();
            expansions.Insert(5, _joyportCard);
            InsertDisk2Unsafe(expansions, 6);
        }
        else if (_selectedProfileId.Equals("apple2e-prodos", StringComparison.OrdinalIgnoreCase))
        {
            _superSerialCard = new Apple2SuperSerialCard(_serialEndpoint, _superSerialRom);
            expansions.Insert(2, _superSerialCard);
            _memoryExpansionCard = new Apple2MemoryExpansionCard(_memoryExpansionRom);
            expansions.Insert(4, _memoryExpansionCard);
            _clockCard = new Apple2ClockCard(_clockRom);
            expansions.Insert(5, _clockCard);
            InsertDisk2Unsafe(expansions, 6);
            _hardDiskCard = new Apple2ProDosHardDiskCard(_machine?.Bus ?? new Apple2eBus(_rom));
            expansions.Insert(7, _hardDiskCard);
        }
        else
        {
            InsertDisk2Unsafe(expansions, 6);
        }

        _machine = CreateMachineUnsafe(expansions);
        if (_hardDiskCard is not null && _hardDiskPath is null
            && FindAssetPath("images", RomFolder, "apple2e_prodos.hdv") is { } defaultHdv)
        {
            _hardDiskCard.LoadImage(File.ReadAllBytes(defaultHdv), writeProtected: false);
            _hardDiskPath = defaultHdv;
            _hardDiskWritable = true;
            _hardDiskVersion = MediaFileVersion.Of(defaultHdv);
        }
        TotalCycles = 0;
        _speaker.Reset();
        _version++;
    }

    private void InsertDisk2Unsafe(Apple2ExpansionBus expansions, int slot)
    {
        _disk2Slot = slot;
        byte[] p6 = _disk2P6Rom ?? new byte[Apple2Disk2Card.PromSize];
        byte[] p5 = _disk2P5Rom ?? new byte[Apple2Disk2Card.PromSize];
        var card = new Apple2Disk2Card(p6, p5);
        for (int drive = 0; drive < Apple2Disk2Card.DriveCount; drive++)
        {
            if (_disk2Media[drive] is { } media)
            {
                byte[][] tracks = media.EncodeTracks();
                for (int t = 0; t < tracks.Length; t++) card.SetTrack(drive, t, tracks[t]);
                card.SetWriteProtected(drive, !media.Writable);
            }
        }
        expansions.Insert(slot, card);
    }

    public string? GetSlotCardId(int slot)
    {
        lock (_sync)
        {
            return _machine.Bus.Expansions.GetCard(slot) switch
            {
                Apple2ParallelPrinterCard => Apple2eExpansions.PrinterId,
                Apple2SilentypeCard => Apple2eExpansions.SilentypeId,
                Apple2GrapplerPlusCard => Apple2eExpansions.GrapplerPlusId,
                Apple2SuperSerialCard => Apple2eExpansions.SuperSerialId,
                Apple2MouseCard => Apple2eExpansions.MouseId,
                Apple2Uthernet2Card => Apple2eExpansions.Uthernet2Id,
                Apple2MemoryExpansionCard => Apple2eExpansions.MemoryExpansionId,
                Apple2MockingboardCard => Apple2eExpansions.MockingboardId,
                Apple2ClockCard => Apple2eExpansions.ClockId,
                Apple2Z80Card => Apple2eExpansions.Z80Id,
                Apple2Disk2Card => "disk2",
                Apple2ProDosHardDiskCard => Apple2eExpansions.ProDosHddId,
                Apple2JoyportCard => Apple2eExpansions.JoyportId,
                _ => null
            };
        }
    }

    public bool AssignCardToSlot(int slot, string? cardId)
    {
        if (slot is < 1 or > 7) return false;
        lock (_sync)
        {
            Apple2ExpansionBus expansions = _machine.Bus.Expansions;
            var existing = expansions.GetCard(slot);
            if (existing is not null)
            {
                ClearTrackedCardReferenceUnsafe(existing);
                _ = expansions.Remove(slot);
            }

            if (string.IsNullOrWhiteSpace(cardId))
            {
                _machine.Reset();
                _version++;
                return true;
            }

            IApple2ExpansionCard? created = cardId switch
            {
                Apple2eExpansions.PrinterId => CreateParallelPrinterCardUnsafe(slot),
                Apple2eExpansions.SilentypeId => _silentypeRom is not null ? (_silentypeCard = new Apple2SilentypeCard(_silentypeRom)) : null,
                Apple2eExpansions.GrapplerPlusId => _grapplerPlusCard = new Apple2GrapplerPlusCard(value => _ = _printerCapture?.Add(value), _grapplerPlusRom),
                Apple2eExpansions.SuperSerialId => _superSerialCard = new Apple2SuperSerialCard(_serialEndpoint, _superSerialRom),
                Apple2eExpansions.MouseId => _mouseRom is not null ? (_mouseCard = new Apple2MouseCard(_mouseRom)) : null,
                Apple2eExpansions.Uthernet2Id => _uthernet2Card = new Apple2Uthernet2Card(_networkGate),
                Apple2eExpansions.MemoryExpansionId => _memoryExpansionCard = new Apple2MemoryExpansionCard(_memoryExpansionRom),
                Apple2eExpansions.MockingboardId => _mockingboardCard = new Apple2MockingboardCard(),
                Apple2eExpansions.ClockId => _clockCard = new Apple2ClockCard(_clockRom),
                Apple2eExpansions.Z80Id => _z80Card = new Apple2Z80Card(_machine.Bus),
                "disk2" => CreateDisk2CardForSlotUnsafe(slot),
                Apple2eExpansions.ProDosHddId => _hardDiskCard = new Apple2ProDosHardDiskCard(_machine.Bus),
                Apple2eExpansions.JoyportId => _joyportCard = new Apple2JoyportCard(),
                _ => null
            };
            if (created is null) return false;
            expansions.Insert(slot, created);
            _machine.Reset();
            _version++;
            return true;
        }
    }

    private Apple2ParallelPrinterCard CreateParallelPrinterCardUnsafe(int slot)
    {
        _parallelPrinterSlot = slot;
        return new Apple2ParallelPrinterCard(value => _ = _printerCapture?.Add(value), _parallelPrinterRom);
    }

    private Apple2Disk2Card CreateDisk2CardForSlotUnsafe(int slot)
    {
        _disk2Slot = slot;
        var card = new Apple2Disk2Card(_disk2P6Rom ?? new byte[Apple2Disk2Card.PromSize], _disk2P5Rom ?? new byte[Apple2Disk2Card.PromSize]);
        for (int drive = 0; drive < Apple2Disk2Card.DriveCount; drive++)
        {
            if (_disk2Media[drive] is { } media)
            {
                byte[][] tracks = media.EncodeTracks();
                for (int t = 0; t < tracks.Length; t++) card.SetTrack(drive, t, tracks[t]);
                card.SetWriteProtected(drive, !media.Writable);
            }
        }
        return card;
    }

    private void ClearTrackedCardReferenceUnsafe(IApple2ExpansionCard card)
    {
        switch (card)
        {
            case Apple2SuperSerialCard: _superSerialCard = null; break;
            case Apple2SilentypeCard: _silentypeCard = null; break;
            case Apple2MemoryExpansionCard: _memoryExpansionCard = null; break;
            case Apple2ClockCard: _clockCard = null; break;
            case Apple2GrapplerPlusCard: _grapplerPlusCard = null; break;
            case Apple2MouseCard: _mouseCard = null; break;
            case Apple2Uthernet2Card: _uthernet2Card = null; break;
            case Apple2MockingboardCard: _mockingboardCard = null; break;
            case Apple2JoyportCard: _joyportCard = null; break;
            case Apple2Z80Card: _z80Card = null; break;
            case Apple2ProDosHardDiskCard: _hardDiskCard = null; break;
        }
    }

    public bool SetSuperSerialCard(bool attached) => SetSingleCardSlot(2, Apple2eExpansions.SuperSerialId, attached);
    public bool SetSilentypeCard(bool attached) => SetSingleCardSlot(1, Apple2eExpansions.SilentypeId, attached);
    public bool SetMemoryExpansionCard(bool attached) => SetSingleCardSlot(4, Apple2eExpansions.MemoryExpansionId, attached);
    public bool SetClockCard(bool attached) => SetSingleCardSlot(5, Apple2eExpansions.ClockId, attached);
    public bool SetGrapplerPlusCard(bool attached) => SetSingleCardSlot(1, Apple2eExpansions.GrapplerPlusId, attached);
    public bool SetMouseCard(bool attached) => SetSingleCardSlot(2, Apple2eExpansions.MouseId, attached);
    public bool SetUthernet2Card(bool attached) => SetSingleCardSlot(3, Apple2eExpansions.Uthernet2Id, attached);
    public bool SetMockingboardCard(bool attached) => SetSingleCardSlot(4, Apple2eExpansions.MockingboardId, attached);
    public bool SetJoyportCard(bool attached) => SetSingleCardSlot(5, Apple2eExpansions.JoyportId, attached);
    public bool SetZ80Card(bool attached) => SetSingleCardSlot(5, Apple2eExpansions.Z80Id, attached);
    public bool SetProDosHardDiskCard(bool attached) => SetSingleCardSlot(7, Apple2eExpansions.ProDosHddId, attached);

    private bool SetSingleCardSlot(int slot, string cardId, bool attached) => AssignCardToSlot(slot, attached ? cardId : null);

    public bool SetPrinter(string? profileId) => _printerHost.SetPrinter(profileId);
    public void ClearPrintout() => _printerHost.Clear();
    public IReadOnlyList<PrintoutPage> RenderPrintout() => _printerHost.RenderPrintout();
    public IReadOnlyList<string> SavePrintout(string filePath) => PrintoutExporter.SavePng(RenderPrintout(), filePath);

    public bool ConfigureFirmware(MachineFirmwareSetting setting)
    {
        ArgumentNullException.ThrowIfNull(setting);
        lock (_sync)
        {
            _firmwareSetting = setting;
            _firmwareImage = Apple2eFirmwareLoader.Load(setting, _defaultRom, _defaultVideoRom);
            _rom = _firmwareImage.MainRom;
            (_primaryFont, _altFont) = _firmwareImage.VideoRom is { Length: 4096 } vrom
                ? Apple2eCharacterFont.Create(vrom)
                : Apple2eCharacterFont.CreateFallback();
            _machine = CreateMachineUnsafe(_machine.Bus.Expansions);
            TotalCycles = 0;
            _speaker.Reset();
            _version++;
            return _firmwareImage.Error is null;
        }
    }

    public bool ConfigureDisk2Firmware(string? p5Path, string? p6Path)
    {
        lock (_sync)
        {
            _disk2P5Path = p5Path;
            _disk2P6Path = p6Path;
            _disk2P5Rom = p5Path is { Length: > 0 } && Apple2eFirmwareLoader.TryReadDisk2Prom(p5Path, out byte[] p5) ? p5 : TryLoadCardRom(DefaultDisk2P5RomFileName, Apple2Disk2Card.PromSize);
            _disk2P6Rom = p6Path is { Length: > 0 } && Apple2eFirmwareLoader.TryReadDisk2Prom(p6Path, out byte[] p6) ? p6 : TryLoadCardRom(DefaultDisk2P6RomFileName, Apple2Disk2Card.PromSize);
            if (HasDisk2Card)
            {
                _ = _machine.Bus.Expansions.Remove(_disk2Slot);
                InsertDisk2Unsafe(_machine.Bus.Expansions, _disk2Slot);
                _machine.Reset();
                _version++;
            }
            return true;
        }
    }

    public bool ConfigureSuperSerialRom(byte[]? rom) { lock (_sync) { _superSerialRom = rom ?? TryLoadCardRom(DefaultSuperSerialRomFileName, Apple2SuperSerialCard.RomLength); return true; } }
    public bool ConfigureSilentypeRom(byte[]? rom) { lock (_sync) { _silentypeRom = rom; return true; } }
    public bool ConfigureParallelPrinterRom(byte[]? rom) { lock (_sync) { _parallelPrinterRom = rom ?? TryLoadCardRom(DefaultParallelPrinterRomFileName, Apple2ParallelPrinterCard.RomLength); return true; } }
    public bool ConfigureMemoryExpansionRom(byte[]? rom) { lock (_sync) { _memoryExpansionRom = rom ?? TryLoadCardRom(DefaultMemoryExpansionRomFileName, Apple2MemoryExpansionCard.RomLength); return true; } }
    public bool ConfigureClockRom(byte[]? rom) { lock (_sync) { _clockRom = rom ?? TryLoadCardRom(DefaultClockRomFileName, Apple2ClockCard.RomLength); return true; } }
    public bool ConfigureGrapplerPlusRom(byte[]? rom) { lock (_sync) { _grapplerPlusRom = rom ?? TryLoadCardRom(DefaultGrapplerPlusRomFileName, Apple2GrapplerPlusCard.RomLength4K); return true; } }
    public bool ConfigureMouseRom(byte[]? rom) { lock (_sync) { _mouseRom = rom; return true; } }

    public Apple2eDiskDriveStatus GetDiskStatus(int driveIndex)
    {
        ValidateDrive(driveIndex);
        lock (_sync)
        {
            Apple2Disk2Card? card = _machine.Bus.Expansions.FindCard<Apple2Disk2Card>();
            Apple2eDisk2Media? media = _disk2Media[driveIndex];
            return new(driveIndex, media?.Path, media?.Writable ?? false, card?.HasUnsavedChanges(driveIndex) ?? false);
        }
    }

    public bool InsertDisk(int driveIndex, string filePath, bool writable = true)
    {
        ValidateDrive(driveIndex);
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        lock (_sync)
        {
            Apple2Disk2Card? card = _machine.Bus.Expansions.FindCard<Apple2Disk2Card>();
            if (card is null) return false;
            Apple2eDisk2Media media = Apple2eDisk2Media.Open(filePath, writable);
            byte[][] tracks = media.EncodeTracks();
            for (int t = 0; t < tracks.Length; t++) card.SetTrack(driveIndex, t, tracks[t]);
            card.SetWriteProtected(driveIndex, !media.Writable);
            _disk2Media[driveIndex] = media;
            _version++;
            return true;
        }
    }

    public bool EjectDisk(int driveIndex)
    {
        ValidateDrive(driveIndex);
        lock (_sync)
        {
            Apple2Disk2Card? card = _machine.Bus.Expansions.FindCard<Apple2Disk2Card>();
            if (card is not null)
            {
                for (int t = 0; t < Apple2Disk2Card.TrackCount; t++) card.SetTrack(driveIndex, t, null);
                card.SetWriteProtected(driveIndex, true);
            }
            _disk2Media[driveIndex] = null;
            _version++;
            return true;
        }
    }

    public bool SaveDisk(int driveIndex, string? targetPath = null)
    {
        ValidateDrive(driveIndex);
        lock (_sync)
        {
            Apple2Disk2Card? card = _machine.Bus.Expansions.FindCard<Apple2Disk2Card>();
            Apple2eDisk2Media? media = _disk2Media[driveIndex];
            if (card is null || media is null) return false;
            byte[][] tracks = new byte[Apple2Disk2Card.TrackCount][];
            for (int t = 0; t < tracks.Length; t++) tracks[t] = card.CopyTrack(driveIndex, t) ?? [];
            media.Save(tracks, targetPath);
            card.MarkSaved(driveIndex);
            return true;
        }
    }

    public bool LoadHardDisk(string filePath, bool writable = true)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        lock (_sync)
        {
            if (_hardDiskCard is null) return false;
            string fullPath = Path.GetFullPath(filePath);
            byte[] data = File.ReadAllBytes(fullPath);
            _hardDiskCard.LoadImage(data, !writable);
            _hardDiskPath = fullPath;
            _hardDiskWritable = writable;
            _hardDiskVersion = writable ? MediaFileVersion.Of(fullPath) : null;
            _version++;
            return true;
        }
    }

    public bool EjectHardDisk()
    {
        lock (_sync)
        {
            if (_hardDiskPath is null || _hardDiskCard is null) return false;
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
        lock (_sync)
        {
            if (_hardDiskCard is not { HasUnsavedChanges: true } || !_hardDiskWritable || _hardDiskPath is null) return false;
            byte[]? data = _hardDiskCard.CopyImage();
            if (data is null) return false;
            string target = _hardDiskVersion!.PathToWrite(_hardDiskPath);
            File.WriteAllBytes(target, data);
            _hardDiskVersion.Wrote(_hardDiskPath, target);
            _hardDiskPath = target;
            _hardDiskCard.MarkSaved();
            return true;
        }
    }

    public bool LoadTape(string filePath, bool writable = false)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        var info = new FileInfo(filePath);
        if (!info.Exists || info.Length > MaxTapeFileBytes) return false;
        lock (_sync) { _cassette.Deck.Insert(filePath, writable); _version++; return true; }
    }

    public void EjectTape() { lock (_sync) { _cassette.Deck.Eject(); _version++; } }
    public void PlayTape() { lock (_sync) _cassette.Deck.Play(); }
    public void StopTape() { lock (_sync) _cassette.Deck.Stop(); }
    public void RecordTape() { lock (_sync) _cassette.Deck.Record(); }
    public void RewindTape() { lock (_sync) _cassette.Deck.Rewind(); }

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
                    cycles = Math.Max(1, z80.Step() / 2);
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
            long cycles = _z80Card is { IsZ80Active: true } z80
                ? Math.Max(1, z80.Step() / 2)
                : _machine.Machine.RunInstruction();
            if (_z80Card is { IsZ80Active: true }) _machine.Bus.Expansions.Advance(cycles);
            _machine.Bus.AdvanceCycles(cycles);
            TotalCycles += cycles;
            SerialSocket.Serve(_superSerialCard?.Acia);
            _speaker.AdvanceToCycle(TotalCycles);
            CaptureSpeakerSamplesUnsafe();
            _version++;
        }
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

    public void Reset() { lock (_sync) { _machine.Reset(); TotalCycles = 0; _speaker.Reset(); _version++; } }
    public void ResetAudioEpoch() { lock (_sync) _speaker.Reset(_machine.Machine.Cpu.TotalCycles); }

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

    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            string input = text.Replace("\r\n", "\n", StringComparison.Ordinal).Replace('\n', '\r');
            foreach (char ch in input)
            {
                if (_pendingInput.Count >= MaxPendingInput) break;
                if (ch <= 0x7F) _pendingInput.Enqueue((byte)ch);
            }
            return true;
        }
    }

    public void SetPaddle(int index, byte value) { lock (_sync) _machine.Bus.SetPaddle(index, value); }
    public void SetGameButton(int index, bool pressed) { lock (_sync) _machine.Bus.SetButton(index, pressed); }
    internal bool GetGameButton(int index) { lock (_sync) return (_machine.Bus.Read((uint)(0xC061 + index)) & 0x80) != 0; }
    public void SetJoyportState(int port, bool up, bool down, bool left, bool right, bool fire)
    {
        lock (_sync)
        {
            _joyportCard?.SetPort(port, up, down, left, right, fire);
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            Apple2eBus bus = _machine.Bus;
            int page = bus.Page2 && !bus.EightyStore ? 0x0800 : 0x0400;
            bool col80 = bus.EightyColumns;
            int cols = col80 ? EightyColumns : Columns;
            var sb = new System.Text.StringBuilder(Rows * (cols + 1));
            for (int row = 0; row < Rows; row++)
            {
                for (int col = 0; col < cols; col++)
                {
                    byte raw = col80
                        ? ((col & 1) == 0 ? bus.PeekAux((ushort)TextAddress(row, col >> 1, page)) : bus.PeekMain((ushort)TextAddress(row, col >> 1, page)))
                        : bus.PeekMain((ushort)TextAddress(row, col, page));
                    char ch = (char)(raw & 0x7F);
                    sb.Append(ch is >= ' ' and <= '~' ? ch : ' ');
                }
                if (row < Rows - 1) sb.AppendLine();
            }
            return sb.ToString();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        bool wide;
        bool textMode;
        bool mixedMode;
        bool hiRes;
        bool doubleHiRes;
        bool altCharSet;
        int graphicsRows;
        int textRowStart;
        Span<byte> cells40 = stackalloc byte[Columns * Rows];
        Span<byte> cells80 = stackalloc byte[EightyColumns * Rows];

        lock (_sync)
        {
            if (lastVersion == _version) return false;
            Apple2eBus bus = _machine.Bus;
            wide = bus.EightyColumns;
            int expectedLength = wide ? DoubleWidth * DoubleHeight : RasterWidth * RasterHeight;
            if (bgra.Length != expectedLength) return false;
            lastVersion = _version;

            textMode = bus.TextMode;
            mixedMode = !textMode && bus.MixedMode;
            hiRes = !textMode && bus.HiRes;
            doubleHiRes = !textMode && wide && bus.DoubleHiRes;
            altCharSet = bus.AltCharSet;
            graphicsRows = mixedMode ? (Rows - 4) * 8 : RasterHeight;
            textRowStart = textMode ? 0 : mixedMode ? Rows - 4 : Rows;
            int textPage = bus.Page2 && !bus.EightyStore ? 0x0800 : 0x0400;

            if (hiRes)
            {
                byte[] hiResMain = _hiResBytes ??= new byte[RasterHeight * HiResBytesPerRow];
                byte[]? hiResAux = doubleHiRes ? (_doubleHiResAuxBytes ??= new byte[RasterHeight * HiResBytesPerRow]) : null;
                int hiresPage = bus.Page2 && !bus.EightyStore ? 0x4000 : 0x2000;
                for (int row = 0; row < graphicsRows; row++)
                {
                    for (int col = 0; col < HiResBytesPerRow; col++)
                    {
                        ushort addr = (ushort)HiResAddress(row, col, hiresPage);
                        hiResMain[row * HiResBytesPerRow + col] = bus.PeekMain(addr);
                        if (hiResAux is not null) hiResAux[row * HiResBytesPerRow + col] = bus.PeekAux(addr);
                    }
                }
            }

            int firstCellRow = !textMode && !hiRes ? 0 : textRowStart;
            for (int row = firstCellRow; row < Rows; row++)
            {
                for (int col = 0; col < Columns; col++)
                {
                    ushort addr = (ushort)TextAddress(row, col, textPage);
                    byte main = bus.PeekMain(addr);
                    if (wide)
                    {
                        cells80[row * EightyColumns + col * 2] = bus.PeekAux(addr);
                        cells80[row * EightyColumns + col * 2 + 1] = main;
                    }
                    else
                    {
                        cells40[row * Columns + col] = main;
                    }
                }
            }
        }

        RasterGlyphFont font = altCharSet ? _altFont : _primaryFont;
        if (!wide)
        {
            if (hiRes) RenderHiRes(_hiResBytes!, bgra, graphicsRows);
            else if (!textMode) RenderLoRes(cells40, bgra, graphicsRows / 8);
            if (textMode) TextCellRenderer.Render(font, cells40, Columns, bgra, Foreground, Background);
            else if (mixedMode)
            {
                int firstCell = textRowStart * Columns;
                TextCellRenderer.Render(font, cells40.Slice(firstCell), Columns,
                    bgra[(textRowStart * font.GlyphHeight * RasterWidth)..], Foreground, Background);
            }
        }
        else
        {
            if (hiRes && doubleHiRes) RenderDoubleHiRes(_doubleHiResAuxBytes!, _hiResBytes!, bgra, graphicsRows);
            else if (hiRes) RenderHiResScaled2x(_hiResBytes!, bgra, graphicsRows);
            else if (!textMode && doubleHiRes) RenderDoubleLoRes(cells80, bgra, graphicsRows / 8);
            else if (!textMode) RenderLoResScaled2x(cells40, bgra, graphicsRows / 8);

            if (textMode) Render80Columns(font, cells80, bgra, 0, Rows);
            else if (mixedMode) Render80Columns(font, cells80, bgra, textRowStart, Rows);
        }

        return true;
    }

    private static void Render80Columns(RasterGlyphFont font, ReadOnlySpan<byte> cells, Span<uint> bgra, int startRow, int endRow)
    {
        for (int row = startRow; row < endRow; row++)
        {
            for (int col = 0; col < EightyColumns; col++)
            {
                byte code = cells[row * EightyColumns + col];
                ReadOnlySpan<byte> glyphRows = font.GetGlyphRows(code);
                int xBase = col * 7;
                for (int gy = 0; gy < 8; gy++)
                {
                    byte bits = glyphRows[gy];
                    int dst0 = (row * 16 + gy * 2) * DoubleWidth + xBase;
                    int dst1 = dst0 + DoubleWidth;
                    for (int gx = 0; gx < 7; gx++)
                    {
                        uint pixel = (bits & (0x80 >> gx)) != 0 ? Foreground : Background;
                        bgra[dst0 + gx] = pixel;
                        bgra[dst1 + gx] = pixel;
                    }
                }
            }
        }
    }

    private static void RenderDoubleHiRes(ReadOnlySpan<byte> auxBytes, ReadOnlySpan<byte> mainBytes, Span<uint> bgra, int rows)
    {
        for (int row = 0; row < rows; row++)
        {
            int dst0 = row * 2 * DoubleWidth;
            int dst1 = dst0 + DoubleWidth;
            int rowBase = row * HiResBytesPerRow;
            for (int col = 0; col < HiResBytesPerRow; col++)
            {
                byte aux = auxBytes[rowBase + col];
                byte main = mainBytes[rowBase + col];
                int x = col * 14;
                for (int bit = 0; bit < 7; bit++)
                {
                    uint p = (aux & (1 << bit)) != 0 ? HiResWhite : HiResBlack;
                    bgra[dst0 + x + bit] = p;
                    bgra[dst1 + x + bit] = p;
                }
                for (int bit = 0; bit < 7; bit++)
                {
                    uint p = (main & (1 << bit)) != 0 ? HiResWhite : HiResBlack;
                    bgra[dst0 + x + 7 + bit] = p;
                    bgra[dst1 + x + 7 + bit] = p;
                }
            }
        }
    }

    private static void RenderDoubleLoRes(ReadOnlySpan<byte> cells80, Span<uint> bgra, int textRows)
    {
        for (int row = 0; row < textRows; row++)
        {
            for (int col = 0; col < EightyColumns; col++)
            {
                byte val = cells80[row * EightyColumns + col];
                // Aux RAM (even columns) nibble is rotated by 1 bit in hardware; standard lo-res nibble layout works for direct writes
                uint top = LoresPalette[val & 0x0F];
                uint bot = LoresPalette[(val >> 4) & 0x0F];
                int xBase = col * 7;
                for (int y = 0; y < 8; y++)
                {
                    uint color = y < 4 ? top : bot;
                    int d0 = (row * 16 + y * 2) * DoubleWidth + xBase;
                    int d1 = d0 + DoubleWidth;
                    for (int x = 0; x < 7; x++) { bgra[d0 + x] = color; bgra[d1 + x] = color; }
                }
            }
        }
    }

    private static void RenderHiRes(ReadOnlySpan<byte> bytes, Span<uint> bgra, int rows)
    {
        for (int row = 0; row < rows; row++)
        {
            int dst = row * RasterWidth;
            int src = row * HiResBytesPerRow;
            for (int x = 0; x < RasterWidth; x++)
            {
                byte b = bytes[src + x / 7];
                bool on = ((b >> (x % 7)) & 1) != 0;
                if (!on) { bgra[dst + x] = HiResBlack; continue; }
                bool prev = x > 0 && ((bytes[src + (x - 1) / 7] >> ((x - 1) % 7)) & 1) != 0;
                bool next = x + 1 < RasterWidth && ((bytes[src + (x + 1) / 7] >> ((x + 1) % 7)) & 1) != 0;
                bgra[dst + x] = prev || next ? HiResWhite : HiResArtifactPalette[((b >> 7) << 1) | (x & 1)];
            }
        }
    }

    private static void RenderHiResScaled2x(ReadOnlySpan<byte> bytes, Span<uint> bgra, int rows)
    {
        Span<uint> line = stackalloc uint[RasterWidth];
        for (int row = 0; row < rows; row++)
        {
            RenderHiRes(bytes.Slice(row * HiResBytesPerRow, HiResBytesPerRow), line, 1);
            int d0 = row * 2 * DoubleWidth;
            int d1 = d0 + DoubleWidth;
            for (int x = 0; x < RasterWidth; x++)
            {
                uint c = line[x];
                bgra[d0 + x * 2] = c; bgra[d0 + x * 2 + 1] = c;
                bgra[d1 + x * 2] = c; bgra[d1 + x * 2 + 1] = c;
            }
        }
    }

    private static void RenderLoRes(ReadOnlySpan<byte> cells, Span<uint> bgra, int textRows)
    {
        for (int row = 0; row < textRows; row++)
        {
            for (int col = 0; col < Columns; col++)
            {
                byte val = cells[row * Columns + col];
                uint top = LoresPalette[val & 0x0F];
                uint bot = LoresPalette[(val >> 4) & 0x0F];
                int xBase = col * 7;
                for (int y = 0; y < 8; y++)
                {
                    uint color = y < 4 ? top : bot;
                    int dst = (row * 8 + y) * RasterWidth + xBase;
                    for (int x = 0; x < 7; x++) bgra[dst + x] = color;
                }
            }
        }
    }

    private static void RenderLoResScaled2x(ReadOnlySpan<byte> cells, Span<uint> bgra, int textRows)
    {
        for (int row = 0; row < textRows; row++)
        {
            for (int col = 0; col < Columns; col++)
            {
                byte val = cells[row * Columns + col];
                uint top = LoresPalette[val & 0x0F];
                uint bot = LoresPalette[(val >> 4) & 0x0F];
                int xBase = col * 14;
                for (int y = 0; y < 8; y++)
                {
                    uint color = y < 4 ? top : bot;
                    int d0 = (row * 16 + y * 2) * DoubleWidth + xBase;
                    int d1 = d0 + DoubleWidth;
                    for (int x = 0; x < 14; x++) { bgra[d0 + x] = color; bgra[d1 + x] = color; }
                }
            }
        }
    }

    private static int TextAddress(int row, int column, int pageAddress) =>
        pageAddress + ((row & 0x07) << 7) + ((row >> 3) * 40) + column;

    private static int HiResAddress(int row, int column, int pageAddress) =>
        pageAddress + ((row & 0x07) << 10) + (((row >> 3) & 0x07) << 7) + ((row >> 6) * 40) + column;

    public bool EnsureInitialized() => true;
    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            IDebuggableCpu cpu = (IDebuggableCpu)_machine.Machine.Cpu;
            return
            [
                new("PC", (uint)cpu.GetRegister("PC"), 16),
                new("A", (uint)cpu.GetRegister("A"), 8),
                new("X", (uint)cpu.GetRegister("X"), 8),
                new("Y", (uint)cpu.GetRegister("Y"), 8),
                new("SP", (uint)cpu.GetRegister("SP"), 8),
                new("P", (uint)cpu.GetRegister("P"), 8)
            ];
        }
    }
    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++) data[i] = _machine.Bus.Peek(unchecked((ushort)(address + (uint)i)));
            return data;
        }
    }
    public bool CanWriteMemory => true;
    public void WriteMemory(uint address, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        lock (_sync) { for (int i = 0; i < data.Length; i++) _machine.Machine.Bus.Write(unchecked((ushort)(address + (uint)i)), data[i]); _version++; }
    }
    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            return Disassembler6502.Disassemble((ushort)address, instructionCount, _machine.Bus.Peek,
                (ushort)_machine.Machine.Cpu.ProgramCounter, _breakpoints);
        }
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
    public IReadOnlyList<uint> GetBreakpoints() { lock (_sync) return [.. _breakpoints.Order().Select(static b => (uint)b)]; }
    public CpuMonitorDefinition? MonitorDefinition => Mos6502Monitor.Instance;
    public byte[] SaveState() => throw new NotSupportedException();
    public void LoadState(byte[] data) => throw new NotSupportedException();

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

    private static void ValidateDrive(int driveIndex)
    {
        if ((uint)driveIndex >= Apple2Disk2Card.DriveCount) throw new ArgumentOutOfRangeException(nameof(driveIndex));
    }

    private Apple2eMachine CreateMachineUnsafe(Apple2ExpansionBus expansions)
    {
        var machine = Apple2eMachine.Create(_rom, expansions, _speaker.Toggle, _cassette);
        if (_z80Card is not null)
        {
            int slot = expansions.FindSlot<Apple2Z80Card>();
            if (slot < 0) slot = Apple2Z80Card.Slot;
            _ = expansions.Remove(slot);
            _z80Card = new Apple2Z80Card(machine.Bus);
            expansions.Insert(slot, _z80Card);
        }
        if (_hardDiskCard is not null)
        {
            int slot = expansions.FindSlot<Apple2ProDosHardDiskCard>();
            if (slot < 0) slot = Apple2ProDosHardDiskCard.Slot;
            byte[]? existing = _hardDiskCard.CopyImage();
            bool wp = _hardDiskCard.IsWriteProtected;
            _ = expansions.Remove(slot);
            _hardDiskCard = new Apple2ProDosHardDiskCard(machine.Bus);
            if (existing is not null) _hardDiskCard.LoadImage(existing, wp);
            expansions.Insert(slot, _hardDiskCard);
        }
        return machine;
    }

    private void LoadDefaultCardRomsUnsafe()
    {
        _disk2P5Rom = TryLoadCardRom(DefaultDisk2P5RomFileName, Apple2Disk2Card.PromSize);
        _disk2P6Rom = TryLoadCardRom(DefaultDisk2P6RomFileName, Apple2Disk2Card.PromSize);
        _superSerialRom = TryLoadCardRom(DefaultSuperSerialRomFileName, Apple2SuperSerialCard.RomLength);
        _parallelPrinterRom = TryLoadCardRom(DefaultParallelPrinterRomFileName, Apple2ParallelPrinterCard.RomLength);
        _memoryExpansionRom = TryLoadCardRom(DefaultMemoryExpansionRomFileName, Apple2MemoryExpansionCard.RomLength);
        _clockRom = TryLoadCardRom(DefaultClockRomFileName, Apple2ClockCard.RomLength);
        _grapplerPlusRom = TryLoadCardRom(DefaultGrapplerPlusRomFileName, Apple2GrapplerPlusCard.RomLength4K);
    }

    private static byte[]? TryLoadCardRom(string fileName, int expectedLength)
    {
        string? path = FindRomPath(CardRomFolder, fileName) ?? FindRomPath(RomFolder, fileName);
        if (path is null) return null;
        byte[] data = File.ReadAllBytes(path);
        return data.Length == expectedLength ? data : null;
    }

    private static byte[] LoadRom()
    {
        if (FindRomPath(RomFolder, RomFileName) is { } path && File.ReadAllBytes(path) is { Length: Apple2eBus.RomLength } rom)
            return rom;
        var fallback = new byte[Apple2eBus.RomLength];
        fallback[0x3FFC] = 0x00;
        fallback[0x3FFD] = 0xD0;
        fallback[0x1000] = 0x4C; // JMP $D000
        fallback[0x1001] = 0x00;
        fallback[0x1002] = 0xD0;
        return fallback;
    }

    private static byte[]? LoadVideoRom()
    {
        if (FindRomPath(RomFolder, VideoRomFileName) is { } path && File.ReadAllBytes(path) is { Length: 4096 } rom)
            return rom;
        return null;
    }

    private static string? FindRomPath(string folder, string fileName) => FindAssetPath("roms", folder, fileName);

    private static string? FindAssetPath(string rootFolder, string folder, string fileName)
    {
        string[] roots = [AppContext.BaseDirectory, Directory.GetCurrentDirectory()];
        foreach (string root in roots)
        {
            string? dir = root;
            for (int depth = 0; depth < 6 && dir is not null; depth++)
            {
                string candidate = Path.Combine(dir, rootFolder, folder, fileName);
                if (File.Exists(candidate)) return candidate;
                dir = Path.GetDirectoryName(dir);
            }
        }
        return null;
    }
}
