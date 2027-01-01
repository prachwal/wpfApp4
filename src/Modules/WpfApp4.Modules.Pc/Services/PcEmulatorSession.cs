using System.IO;
using System.Diagnostics;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Logging.Abstractions;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Audio;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Machines.Pc.Configuration;
using WpfApp4.Emu.Machines.Pc.Mapping;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Thread-safe host of the IBM PC/XT/AT: the machine is built from a <see cref="MachineConfiguration"/> (through
/// <see cref="PcHardwareMapper"/>) and the ROM in
/// <c>roms/ibm-pc-5150/</c>, stepped at 60 Hz, drawn into a 640x400 picture, and debugged through the CPU registers.
/// Media (floppies, XT-IDE hard disk) lives in <see cref="PcEmulatorSession.Media.cs"/>.
/// </summary>
public sealed partial class PcEmulatorSession : IRasterMachineSession, IMachineDebugSession, IMediaHolder, IWavRecordingSession, IDisposable
{
    public const int FramesPerSecond = 60;
    public const int ScreenWidth = 640;
    public const int ScreenHeight = 400;
    public const string BiosFile = "ibm-pc-5150-glabios.rom";
    public const string AtBiosFile = "ibm-pc-at-5170-bios.rom";
    public const string Atlas286BiosFile = "atlas286-pb686-bios.rom";
    public const string XtIdeRomFile = "XTIDE_UNIVERSAL_BIOS_r625_XT_300H.ROM";
    public const string RomFolder = "ibm-pc-5150";
    /// <summary>PS/2 boards: an optional own BIOS <c>roms/&lt;board&gt;/&lt;board&gt;-bios.rom</c> (25/30: 8, 40 or 64 KiB; 286 models: 64 KiB) before the GLaBIOS XT / AT BIOS.</summary>
    public const string Ps2Model25Key = "ibm-ps2-25";
    public const string Ps2Model30Key = "ibm-ps2-30";
    public const string AtRomFolder = "ibm-pc-at-5170";
    /// <summary>Generic PC 386: the Bochs legacy BIOS (64 KiB, CRC32 EF444214), local only; fetched by <c>tools/fetch-bochs-bios-legacy.ps1</c>.</summary>
    public const string Bios386File = "BIOS-bochs-legacy.bin";
    public const string Rom386Folder = "ibm-pc-386";
    /// <summary>Image folder of the Generic PC 386 under <c>images/</c> (drive C: of a new copy starts from the first <c>.img</c> there).</summary>
    public const string Image386Folder = "generic-pc-386";
    /// <summary>Option ROM karty EGA (C0000h). Bez niego BIOS AT zgłasza 401 i 162: konfiguracja mówi EGA, a karty nie ma.</summary>
    public const string EgaOptionRomFile = "ibm-ega-option.rom";
    public const string EgaRomFolder = "ibm-ega";
    /// <summary>Option ROM karty VGA (C0000h): Bochs LGPL VGABIOS 0.8a, wariant 8086/286. Lokalny plik, nie w repozytorium (licencja LGPL-2.1).</summary>
    public const string VgaOptionRomFile = "vgabios-lgpl-8086.bin";
    public const string VgaRomFolder = "ibm-vga";
    /// <summary>Optional option ROM of the PS/2 25/30 MCGA (C0000h, 55 AA, 512 B-40 KiB; built locally from tools/mcgabios, never in the repository). Without it the BIOS works in the CGA-compatible text and graphics modes.</summary>
    public const string McgaOptionRomFile = "mcgabios-8086.bin";
    public const string McgaRomFolder = "ibm-mcga";
    /// <summary>Font 8x16 tekstu VGA (CP437, 4096 B). Bez pliku tekst rysuje wbudowany font.</summary>
    public const string VgaFontFile = "VGA9.F16";
    public const string CgaRomFolder = "ibm-cga";
    public const string CgaFontFile = "CGA.F08";
    internal const int VgaFontLength = 256 * 16;
    private const int RomLength = 0x2000;
    private const int AtRomLength = 0x10000;
    private const int FinishSliceCycles = 65_536;
    private const uint Background = 0xFF000000;

    /// <summary>Resource keys of the errors a session reports (the view model shows them in the user's language).</summary>
    public const string ErrorNoMachine = "Pc_Error_NoMachine";
    public const string ErrorNoHardDisk = "Pc_Error_NoHardDisk";
    public const string ErrorNoCdRom = "Pc_Error_NoCdRom";
    public const string ErrorCdFileMissing = "Pc_Error_CdFileMissing";
    public const string ErrorReadOnlyFile = "Pc_Error_ReadOnlyFile";
    public const string ErrorNoVgaBios = "Pc_Error_NoVgaBios";
    /// <summary>The configuration has validator errors (the codes are in <see cref="ConfigurationRefusal"/>).</summary>
    public const string ErrorConfigInvalid = "Pc_Error_ConfigInvalid";
    /// <summary>The configuration asks for something the PC hardware records cannot do yet (the gap names are in <see cref="ConfigurationRefusal"/>).</summary>
    public const string ErrorConfigUnsupported = "Pc_Error_ConfigUnsupported";

    private readonly Lock _sync = new();
    private readonly Lock _audioSync = new();
    // Guards the snapshot in _renderer between Capture (under _sync) and Draw (without _sync). Order: _renderSync may wait for _sync only before the
    // first snapshot; under _sync it is only tried, never waited for.
    private readonly Lock _renderSync = new();
    private volatile bool _captureRequested;
    private readonly Func<string, string?> _findRom;
    private readonly string? _cmosDirectory;
    private readonly HashSet<uint> _breakpoints = [];
    private PcFrameRenderer _renderer = new(BuiltInRetroFont.Instance);
    private readonly string?[] _floppyPaths = new string?[2];
    private readonly bool[] _floppyWritable = new bool[2];
    private readonly WavStreamRecorder _wavRecorder = new();
    private string? _hardDiskPath;
    private bool _hardDiskWritable;
    private bool _adLib, _soundBlaster, _covox, _gameJoystick;
    private SoundBlasterInputSource _sbInputSource = SoundBlasterInputSource.HostInput;
    private int _sbInputSampleRate = AudioSampleRate;
    // Stan drążka trzymany przez MCP: przeżywa przebudowę maszyny (reset po włożeniu karty).
    private JoystickButtons _joystick;
    private JoystickButtons _gamepadJoystick;
    internal Func<JoystickButtons>? HostGamepad { get; set; }
    private readonly ILogger _logger;
    private MachineConfiguration _configuration = PcModuleConfigurations.FindBasic(PcModuleConfigurations.DefaultId)!;
    // What the running machine was built from; null while there is no machine.
    private MachineConfiguration? _activeConfiguration;
    // The listed profile that was selected last; a configuration of another id does not change it.
    private string _profileId = PcModuleConfigurations.DefaultId;
    private volatile PcBuild? _build;
    private long _version;
    private long _totalCycles;

    public PcEmulatorSession()
        : this(FindLocalRom)
    {
    }

    public PcEmulatorSession(Func<string, string?> findRom)
        : this(findRom, cmosDirectory: null)
    {
    }

    /// <param name="cmosDirectory">Katalog CMOS AT; null = domyślny (%LOCALAPPDATA%). Testy podają katalog tymczasowy.</param>
    public PcEmulatorSession(Func<string, string?> findRom, string? cmosDirectory)
        : this(findRom, cmosDirectory, NullLogger<PcEmulatorSession>.Instance)
    {
    }

    public PcEmulatorSession(ILogger<PcEmulatorSession> logger)
        : this(FindLocalRom, cmosDirectory: null, logger)
    {
    }

    /// <summary>The constructor the container uses: the logger and the settings (the network options <c>Network:*</c> are read from them once).</summary>
    public PcEmulatorSession(ILogger<PcEmulatorSession> logger, Microsoft.Extensions.Configuration.IConfiguration configuration)
        : this(FindLocalRom, cmosDirectory: null, logger)
    {
        PcNetworkAudit.EnsureInstalled(logger, configuration);
    }

    public PcEmulatorSession(Func<string, string?> findRom, string? cmosDirectory, ILogger logger)
    {
        _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _cmosDirectory = cmosDirectory;
        _logger = logger ?? throw new ArgumentNullException(nameof(logger));
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinter);
        _printerHost.Changed += OnPrinterHostChangedInternal;
        MediaLocks.Register(this);
    }

    /// <summary>The last media error as a resource key or a message; null after one that worked.</summary>
    public string? LastError { get; private set; }

    public int FrameWidth => ScreenWidth;

    /// <summary>Lines of the picture: 400, or what the video adapter asks for (the MCGA: 400 or 480 by its vertical timing).</summary>
    public int FrameHeight => _build?.Video is IPcPictureGeometry geometry ? geometry.PictureHeight : ScreenHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    // Both families take the clock of the configuration (8 MHz on PS/2 25/30, 10 MHz on the PS/2 286 models, else the board default).
    public int ClockHz => (int)ConfigurationClockHz(_activeConfiguration ?? _configuration);

    private static long ConfigurationClockHz(MachineConfiguration configuration) =>
        PcHardwareMapper.ClockHz(configuration, PcModuleConfigurations.Catalog.Board(configuration.BoardKey)!);

    public string CpuArchitecture => Runs486 ? CpuName(PcHardwareMapper.Processor(_activeConfiguration ?? _configuration, PcModuleConfigurations.Catalog.Board((_activeConfiguration ?? _configuration).BoardKey)!)) : Runs386 ? "Intel 80386" : RunsAt ? "Intel 80286" : IsPs2XtBoard(_activeConfiguration ?? _configuration) ? "Intel 8086" : "Intel 8088";
    public uint MaximumDebugAddress
    {
        get
        {
            lock (_sync)
            {
                return MaximumDebugAddressFor(_activeConfiguration ?? _configuration);
            }
        }
    }

    /// <summary>The configuration is an AT-class board (80286, 80386 or 80486, WD1003 hard disk on the board).</summary>
    public bool IsAt => IsAtBoard(_configuration);

    /// <summary>The configuration uses the 32-bit Pc386Machine core (80386 or 80486).</summary>
    public bool Is386 => Is386Board(_configuration);

    /// <summary>Key of the folder under <c>images/</c> with this machine's default media (<see cref="WpfApp4.Emu.Abstractions.Media.ImageLibrary.MachineFolder"/> maps the XT 5160 and the PS/2 boards to <c>ibm-pc-5150</c>).</summary>
    public string ImageFolderKey => Is386 ? Image386Folder : _configuration.BoardKey == "ibm-pc-5170" ? "ibm-pc-at-5170" : _configuration.BoardKey;

    private bool Runs386 => Is386Board(_activeConfiguration ?? _configuration);

    private bool Runs486 => Is486Board(_activeConfiguration ?? _configuration);

    private static bool Is486Board(MachineConfiguration configuration) =>
        PcHardwareMapper.Processor(configuration, PcModuleConfigurations.Catalog.Board(configuration.BoardKey)!) is "80486" or "80486sx" or "80486dx" or "80486dx2";

    private static string CpuName(string cpu) => cpu switch
    {
        "80486sx" => "Intel 80486SX",
        "80486dx2" => "Intel 80486DX2",
        _ => "Intel 80486DX"
    };

    private static bool Is386Board(MachineConfiguration configuration) =>
        PcHardwareMapper.Processor(configuration, PcModuleConfigurations.Catalog.Board(configuration.BoardKey)!) is "80386" or "80486" or "80486sx" or "80486dx" or "80486dx2";

    /// <summary>The machine that runs (or, without one, the configuration it would be built from) is AT-class.</summary>
    private bool RunsAt => IsAtBoard(_activeConfiguration ?? _configuration);

    private static bool IsPs2XtBoard(MachineConfiguration configuration) =>
        configuration.BoardKey is Ps2Model25Key or Ps2Model30Key;

    private static bool IsAtBoard(MachineConfiguration configuration) =>
        PcHardwareMapper.Processor(configuration, PcModuleConfigurations.Catalog.Board(configuration.BoardKey)!) is "80286" or "80386" or "80486" or "80486sx" or "80486dx" or "80486dx2";

    private static uint MaximumDebugAddressFor(MachineConfiguration configuration) =>
        Is386Board(configuration) || Is486Board(configuration) ? uint.MaxValue
        : IsAtBoard(configuration) ? 0x00FF_FFFFu
        : 0x000F_FFFFu;

    /// <summary>A hard disk C: can be mounted: the XT-IDE card, or the AT's own WD1003.</summary>
    public bool HasHardDisk => HasXtIde || IsAt;

    public long TotalCycles
    {
        get
        {
            lock (_sync)
            {
                return _totalCycles;
            }
        }
    }

    public bool BreakpointHit { get; private set; }

    /// <summary>The profiles (select_profile): the basic presets of <see cref="PcModuleConfigurations"/>. Other configurations come through <see cref="SetConfiguration"/>.</summary>
    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. PcModuleConfigurations.Basic.Select(preset => new EmulatorProfileInfo(preset.Id, preset.Name))];

    public string SelectedProfileId => _profileId;

    /// <summary>The catalog of the boards, cards and devices this module can describe.</summary>
    public static ConfigurationCatalog Catalog => PcModuleConfigurations.Catalog;

    /// <summary>The stored configuration; the machine is built from it at the next power-on or reset.</summary>
    public MachineConfiguration Configuration => _configuration;

    /// <summary>What the running machine was built from; null while there is none.</summary>
    public MachineConfiguration? ActiveConfiguration
    {
        get
        {
            lock (_sync)
            {
                return _activeConfiguration;
            }
        }
    }

    /// <summary>Why the last start was refused (validator errors or things the hardware cannot do); null when it was not refused.</summary>
    public PcConfigurationRefusal? ConfigurationRefusal { get; private set; }

    /// <summary>Raised after <see cref="Configuration"/> changed (not under the session lock).</summary>
    public event EventHandler? ConfigurationChanged;

    /// <summary>The stored configuration's card, for the screen (monochrome or colour); the running machine decides while there is one.</summary>
    public bool IsMonochrome => IsMonochromeConfiguration(_activeConfiguration ?? _configuration);

    private static bool IsMonochromeConfiguration(MachineConfiguration configuration) => configuration.Has(CardIds.Mda) || configuration.Has(CardIds.Hercules);

    /// <summary>The BIOS file of the configuration (XT: 8 KiB; AT and 386: 64 KiB).</summary>
    public string BiosFileName => Is386 ? Bios386File : IsAt ?
        _configuration.BoardKey == PcBoards.Ibm5170Key && _configuration.Parameter(PcHardwareMapper.BiosParameter) == PcBoards.Atlas286Bios
            ? Atlas286BiosFile : AtBiosFile : BiosFile;

    /// <summary>The folder under <c>roms/</c> the configuration reads its files from.</summary>
    public string RomFolderName => Is386 ? Rom386Folder : IsAt ? AtRomFolder : RomFolder;

    /// <summary>Where the BIOS file goes, relative to <c>roms/</c>, for the screen's message.</summary>
    public string BiosLocation => $"{RomFolderName}/{BiosFileName}";

    /// <summary>Where the VGA option ROM goes, relative to <c>roms/</c>, for the screen's message (profile VGA only).</summary>
    public static string VgaBiosLocation => $"{VgaRomFolder}/{VgaOptionRomFile}";

    /// <summary>Whether the BIOS file of the selected profile is in <c>roms/</c>; without it no machine can start.</summary>
    public bool HasBios => RomAvailable(BiosFileName, BiosLength) || Ps2BiosFile(_configuration) is { } own && OwnBiosLengths(_configuration).Any(length => RomAvailable(own, length));

    public bool XtIdeRomAvailable => RomAvailable(XtIdeRomFile, RomLength);

    private int BiosLength => IsAt ? AtRomLength : RomLength;

    /// <summary>True after HLT with interrupts off: only a reset or an interrupt from a device wakes the CPU.</summary>
    public bool IsHalted
    {
        get
        {
            lock (_sync)
            {
                return _build?.Halted ?? false;
            }
        }
    }

    /// <summary>The XT-IDE card is fitted in the machine's expansion slot (extension <c>hdc</c>).</summary>
    public bool HasXtIde { get; private set; }

    /// <summary>AdLib card (OPL2 at 388h). Not together with a Sound Blaster, which has its own OPL2 at the same port.</summary>
    public bool HasAdLib => _adLib;

    /// <summary>Sound Blaster 2.0 at 220h, IRQ 7, DMA 1 (catalog defaults); includes AdLib.</summary>
    public bool HasSoundBlaster => _soundBlaster;

    /// <summary>Covox Speech Thing on LPT1 (378h).</summary>
    public bool HasCovox => _covox;

    /// <summary>Game port at 201h, the joystick's socket.</summary>
    public bool HasGameJoystick => _gameJoystick;

    /// <summary>Sound samples as the host plays them: the sample rate of <see cref="ReadAudioSamples"/>.</summary>
    public const int AudioSampleRate = PcSpeakerSound.OutputSampleRate;

    public void SetPcmWriteDiagnostics(bool enabled, bool reset)
    {
        lock (_sync)
            foreach (var source in GetPcmRingsUnsafe())
            {
                if (source.Ring is { } ring) ring.SetWriteDiagnosticsEnabled(enabled, reset);
                else source.Opl2!.SetPcmWriteDiagnostics(enabled, reset);
            }
    }

    public EmulatorPcmWriteSnapshot GetPcmWriteSnapshot()
    {
        lock (_sync)
        {
            var rings = GetPcmRingsUnsafe()
                .Select(static item =>
                {
                    var stats = item.Ring?.GetWriteDiagnostics() ?? item.Opl2!.GetPcmWriteDiagnostics();
                    var buffer = item.Ring?.Stats;
                    return new EmulatorPcmWriteRing(item.Name, stats.ScalarWriteCalls, stats.SpanWriteCalls, stats.Samples,
                        stats.SpanBlockHistogram, buffer?.Dropped, buffer?.Missing, buffer?.Buffered);
                })
                .ToArray();
            return new EmulatorPcmWriteSnapshot(Stopwatch.GetTimestamp(), rings);
        }
    }

    private List<(string Name, PcmRing? Ring, IPcmWriteDiagnosticsSource? Opl2)> GetPcmRingsUnsafe()
    {
        var rings = new List<(string, PcmRing?, IPcmWriteDiagnosticsSource?)>();
        if (_build?.Built.Devices.GetValueOrDefault("bus") is AtBus atBus) rings.Add(("pc-speaker", atBus.SpeakerSound.Pcm, null));
        else if (_build?.Built.Devices.GetValueOrDefault("bus") is PcBus bus) rings.Add(("pc-speaker", bus.SpeakerSound.Pcm, null));
        if (_build?.Built.Devices.GetValueOrDefault("sb") is SoundBlaster sb)
        {
            rings.Add(("soundblaster-pcm", sb.DacPcm, null));
            rings.Add(("soundblaster-fm", null, sb));
        }
        else if (_build?.Built.Devices.GetValueOrDefault("adlib") is IPcmWriteDiagnosticsSource adlib) rings.Add(("adlib-fm", null, adlib));
        if (_build?.Built.Devices.GetValueOrDefault("covox") is Covox covox) rings.Add(("covox", covox.Pcm, null));
        return rings;
    }

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    /// <summary>Fits or removes the AdLib card; the machine takes it at the next reset (view model). False when the configuration cannot take the change.</summary>
    public bool SetAdLib(bool fitted) => SetDevice(CardIds.AdLib, fitted);

    public bool SetSoundBlaster(bool fitted) => SetDevice(CardIds.SoundBlaster, fitted);

    public bool SetCovox(bool fitted) => SetDevice(AttachmentIds.ParallelCovox, fitted);

    public bool SetGameJoystick(bool fitted)
    {
        bool changed = SetDevice(AttachmentIds.GameJoystick, fitted);
        if (changed && !fitted) SetJoystick(JoystickButtons.None);
        return changed;
    }

    /// <summary>
    /// The bridge between the expansions and the configuration (K5): fitting or removing a device edits the stored configuration
    /// (<see cref="PcExpansionConfiguration"/>), so the configuration alone says what is fitted and survives a restart. The BIOS detects
    /// cards at start, so the running machine is dropped and built again from the configuration at the next step.
    /// </summary>
    private bool SetDevice(string id, bool fitted)
    {
        lock (_sync)
        {
            EditResult edit = PcExpansionConfiguration.Toggle(Catalog, _configuration, id, fitted);
            if (!edit.Ok)
            {
                return false;
            }

            if (ReferenceEquals(edit.Configuration, _configuration))
            {
                return true;
            }

            ApplyConfigurationUnsafe(edit.Configuration!);
            DisposeBuildUnsafe();
            if (!HasHardDisk)
            {
                EjectHardDiskUnsafe(); // after the dispose: it released the image the drive held
            }
        }

        RefreshHostFolders();
        SyncHostDevices();
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>The printer and the tape follow what the configuration provides (a printer is given when LPT1 has one, a tape goes with the deck).</summary>
    private void SyncHostDevices()
    {
        if ((_printerHost.Status is null) == _lptPrinter)
        {
            _ = _printerHost.SetPrinter(_lptPrinter ? PrinterProfileId : null);
        }

        if (!_cassette && TapePath is not null)
        {
            EjectTape();
        }
    }

    /// <summary>Why fitting or removing the device is refused by the configuration, as a <c>Pc_Unavailable_*</c> resource key; null when it is possible.</summary>
    public string? UnavailableKey(string id, bool fitted)
    {
        lock (_sync)
        {
            return PcExpansionConfiguration.UnavailableKey(Catalog, _configuration, id, fitted);
        }
    }

    /// <summary>Sound samples for the host, 16-bit mono at <see cref="AudioSampleRate"/>; silence while no machine exists.</summary>
    // perf-reviewed 2026-12-31: audio reads no longer wait for the frame lock; 10 s Release DIR /S trace had 85 audio contention waits (10,010 ms total, p95 126.0 ms, p99 129.5 ms) before and 0 audio contention events after. Whole-workload FPS did not improve (42.33 -> 40.7 median), so this is a latency fix, not a throughput win.
    public int ReadAudioSamples(Span<short> destination)
    {
        lock (_audioSync)
        {
            PcBuild? build = _build;
            if (build is null)
            {
                destination.Clear();
                return 0;
            }

            int read = build.ReadSamples(destination);
            if (_wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
            return read;
        }
    }

    /// <summary>Forwards host PCM audio input samples (44.1 kHz, 16-bit mono) to the Sound Blaster ADC ring buffer.</summary>
    public void WriteAudioInputSamples(ReadOnlySpan<short> samples) =>
        (_build?.Built.Devices.GetValueOrDefault("sb") as SoundBlaster)?.WriteInputSamples(samples);

    /// <summary>Active Sound Blaster ADC input source on the currently built machine, or null if no SB is built.</summary>
    public SoundBlasterInputSource? ActiveSoundBlasterInputSource =>
        (_build?.Built.Devices.GetValueOrDefault("sb") as SoundBlaster)?.InputSource;

    /// <summary>Sets the Sound Blaster ADC input source routing and preserves it across machine rebuilds.</summary>
    public void SetSoundBlasterInputSource(SoundBlasterInputSource source)
    {
        lock (_sync)
        {
            _sbInputSource = source;
            if (_build?.Built.Devices.GetValueOrDefault("sb") is SoundBlaster sb)
            {
                sb.InputSource = source;
            }
        }
    }

    /// <summary>Sets the Sound Blaster ADC host input sample rate in Hz and preserves it across machine rebuilds.</summary>
    public void SetSoundBlasterInputSampleRate(int sampleRate)
    {
        lock (_sync)
        {
            _sbInputSampleRate = Math.Clamp(sampleRate, 8_000, 96_000);
            if (_build?.Built.Devices.GetValueOrDefault("sb") is SoundBlaster sb)
            {
                sb.InputSampleRate = _sbInputSampleRate;
            }
        }
    }

    /// <summary>Holds the joystick state (port 1 only) and applies it to the game port of the running machine.</summary>
    public void SetJoystick(JoystickButtons buttons)
    {
        lock (_sync)
        {
            _joystick = buttons;
            _build?.Bus?.SetJoystick(1, buttons | _gamepadJoystick); // the AT has no game port
        }
    }

    internal JoystickButtons GetEffectiveJoystick()
    {
        lock (_sync)
        {
            return _build?.Bus?.GetJoystick(1) ?? JoystickButtons.None;
        }
    }

    public JoystickButtons Joystick
    {
        get
        {
            lock (_sync)
            {
                return _joystick;
            }
        }
    }

    /// <summary>Builds the machine when it does not exist yet. False when the BIOS is missing.</summary>
    bool IMachineDebugSession.EnsureInitialized()
    {
        lock (_sync)
        {
            return EnsureBuiltUnsafe();
        }
    }

    /// <summary>Switches to a basic preset and builds the machine again; media stay in their drives. False for an id that is not listed.</summary>
    public bool SelectProfile(string profileId)
    {
        if (PcModuleConfigurations.FindBasic(profileId) is not { } preset)
        {
            return false;
        }

        lock (_sync)
        {
            ApplyConfigurationUnsafe(preset);
            DisposeBuildUnsafe();
            _ = EnsureBuiltUnsafe();
        }

        RefreshHostFolders();
        SyncHostDevices();
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    /// <summary>
    /// Stores the configuration. A running machine is not touched: it is built from this at the next power-on or reset, and
    /// only then is the configuration checked (a refused start leaves the running machine alone). False for a board the catalog
    /// does not know. Devices the configuration provides are switched on (expansions the user attached stay).
    /// </summary>
    public bool SetConfiguration(MachineConfiguration configuration)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        if (Catalog.Board(configuration.BoardKey) is null)
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            ApplyConfigurationUnsafe(configuration);
            StageConfiguredMediaUnsafe();
        }

        RefreshHostFolders();
        SyncHostDevices();
        ConfigurationChanged?.Invoke(this, EventArgs.Empty);
        return true;
    }

    private void ApplyConfigurationUnsafe(MachineConfiguration configuration)
    {
        _configuration = configuration;
        ConfigurationRefusal = null; // not checked yet: that happens when the machine is built
        if (PcModuleConfigurations.FindBasic(configuration.Id) is { } listed)
        {
            _profileId = listed.Id;
        }

        // The nine expansions (hdc, adlib, sb, covox, joystick, com1, mouse, lpt, cassette) are the configuration seen from the machine: the
        // flags are derived from it (never "or"-ed), so a device the configuration no longer provides does not come back after a restart.
        var board = Catalog.Board(configuration.BoardKey)!;
        if (!Is386Board(configuration) && IsAtBoard(configuration))
        {
            PcAtHardware at = PcHardwareMapper.ToAt(configuration, board);
            HasXtIde = false;
            _adLib = at.AdLib;
            _soundBlaster = at.SoundBlaster;
            _covox = _gameJoystick = _lptPrinter = _cassette = false;
            _com1 = at.Com1;
            _com2 = at.Com2;
            _serialMouse = at.SerialMouse && (_com1 || _com2);
            _serialMouseOnCom2 = _serialMouse && at.SerialMouseOnCom2 && _com2;
            _ps2Mouse = at.Ps2Mouse;
            _virtMouse = at.VirtMouse;
            return;
        }

        if (Is386Board(configuration))
        {
            Pc386Hardware pc386 = PcHardwareMapper.ToPc386(configuration, board);
            HasXtIde = false;
            _adLib = pc386.AdLib;
            _soundBlaster = pc386.SoundBlaster;
            _com1 = pc386.Com1;
            _com2 = pc386.Com2;
            _serialMouse = pc386.SerialMouse && (_com1 || _com2);
            _serialMouseOnCom2 = _serialMouse && pc386.SerialMouseOnCom2 && _com2;
            _ps2Mouse = pc386.Ps2Mouse;
            _virtMouse = pc386.VirtMouse;
            _covox = _gameJoystick = _lptPrinter = _cassette = false;
            return;
        }

        PcHardware xt = PcHardwareMapper.ToXt(configuration, board);
        HasXtIde = xt.XtIde;
        _adLib = xt.AdLib;
        _soundBlaster = xt.SoundBlaster;
        _covox = xt.Covox;
        _gameJoystick = xt.GameJoystick;
        _com1 = xt.Com1;
        _com2 = xt.Com2;
        _serialMouse = xt.SerialMouse && (_com1 || _com2);
        _serialMouseOnCom2 = _serialMouse && xt.SerialMouseOnCom2 && _com2;
        _ps2Mouse = false;
        _virtMouse = xt.VirtMouse;
        _lptPrinter = xt.LptPrinter;
        _cassette = xt.Cassette;
    }

    /// <summary>
    /// Whether the machine can be built from the stored configuration; when not, <see cref="LastError"/> and
    /// <see cref="ConfigurationRefusal"/> say why and a warning is logged. Never degrades: gaps refuse the whole start.
    /// </summary>
    private bool TryCheckConfigurationUnsafe(out PcMapping mapping)
    {
        PcStartCheck check = PcStartCheck.Run(_configuration);
        if (check.CanStart)
        {
            mapping = check.Mapping!;
            ConfigurationRefusal = null;
            return true;
        }

        mapping = null!;
        ConfigurationRefusal = check.Mapping is null
            ? new PcConfigurationRefusal(ErrorConfigInvalid, check.InvalidCodes.Count > 0 ? check.InvalidCodes : [check.InvalidReason ?? string.Empty])
            : new PcConfigurationRefusal(ErrorConfigUnsupported, check.Gaps);
        LastError = ConfigurationRefusal.Key;
        LogConfigurationRefused(_configuration.Id, string.Join(", ", ConfigurationRefusal.Items));
        return false;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "The PC configuration {Id} cannot start: {Reasons}")]
    private partial void LogConfigurationRefused(string id, string reasons);

    /// <summary>Switching on: the machine starts from scratch, RAM included. A configuration that is refused leaves a running machine as it is.</summary>
    public void PowerCycle()
    {
        lock (_sync)
        {
            if (!TryCheckConfigurationUnsafe(out _))
            {
                return;
            }

            DisposeBuildUnsafe();
            _ = EnsureBuiltUnsafe();
        }
    }

    /// <summary>The reset button is a cold start here: the BIOS runs its power-on test again and RAM is cleared.</summary>
    public void Reset() => PowerCycle();

    /// <summary>
    /// Fits or removes the XT-IDE card. The machine takes the change when it is reset (the view model does that as the
    /// expansion requires), so the device is not swapped under a running frame.
    /// </summary>
    public bool SetXtIde(bool fitted) => SetDevice(CardIds.Hdc, fitted);

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureBuiltUnsafe())
            {
                return false;
            }

            if (HostGamepad is { } readGamepad && _build!.Bus?.GamePort is not null)
            {
                _gamepadJoystick = readGamepad();
                _build.Bus.SetJoystick(1, _joystick | _gamepadJoystick);
            }
            else if (_gamepadJoystick != JoystickButtons.None)
            {
                _gamepadJoystick = JoystickButtons.None;
                _build!.Bus?.SetJoystick(1, _joystick);
            }

            var machine = _build!.Built.Machine;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            if (_breakpoints.Count == 0)
            {
                executed = machine.Run(budget, CancellationToken.None).CyclesExecuted;
            }
            else
            {
                while (executed < budget && !BreakpointHit)
                {
                    long cycles = machine.RunInstruction();
                    if (cycles <= 0)
                    {
                        break;
                    }

                    executed += cycles;
                    BreakpointHit = _breakpoints.Contains(_build.InstructionPointer);
                }
            }

            _totalCycles += executed;
            ServeSerialUnsafe();
            _version++;
            if (_captureRequested)
            {
                CaptureForRenderUnsafe();
            }

            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureBuiltUnsafe())
            {
                return;
            }

            _totalCycles += _build!.Built.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>Presses (<paramref name="down"/>) or releases a key by its set 1 scan code (e.g. F1 = 0x3B, arrows 0x48/0x50/0x4B/0x4D).</summary>
    public bool SetKey(byte scanCode, bool down)
    {
        lock (_sync)
        {
            if (!EnsureBuiltUnsafe())
            {
                return false;
            }

            return _build!.SetKey(scanCode, down);
        }
    }

    /// <summary>Queues keys for the keyboard; a line feed is dropped, a return presses Enter.</summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        lock (_sync)
        {
            if (!EnsureBuiltUnsafe())
            {
                return false;
            }

            foreach (char c in text)
            {
                if (c is '\n' or > '\u007F')
                {
                    continue;
                }

                _build!.TypeCharacter((byte)c);
            }

            return true;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (_build is null)
            {
                return string.Empty;
            }

            return _renderer.ReadText(_build.Video);
        }
    }

    /// <summary>
    /// Draws the newest frame. The emulation lock is held only to copy the video state (<see cref="PcFrameRenderer.Capture"/>); drawing runs outside it
    /// under <see cref="_renderSync"/>. While a frame is being emulated the call does not wait for it: it asks <see cref="StepFrame"/> to take the
    /// snapshot at the end of the frame and returns false, so the next call draws it. Only the very first frame of a renderer is waited for.
    /// </summary>
    // perf-reviewed 2026-12-05: render moved out of the StepFrame lock (snapshot under the lock, draw outside, no wait for a running frame).
    // PcVgaPerformanceBenchmarkTests (b), Release, 386 VGA, VGA-writing guest in 12h: flat out with a 16 ms renderer 8.1 -> 32.6 renders/s, TryRender
    // avg 103 -> 0.5 ms (max 116 -> 0.9 ms); paced 60 Hz back-to-back 38 -> 60 renders/s, avg 17.0 -> 1.5 ms (max 72.6 -> 1.9 ms). Emulation speed unchanged.
    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        // The size follows the adapter (MCGA: 400 or 480 lines, VGA graphics its displayed lines). A buffer cut for an earlier size waits for the next call:
        // the caller reads FrameHeight again.
        bool variable = _build?.Video is IPcPictureGeometry;
        if (bgra.Length != ScreenWidth * FrameHeight)
        {
            if (variable)
            {
                return false;
            }

            throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        }

        lock (_renderSync)
        {
            // Always ask for the frame running now: a tick that finds the snapshot current used to ask for nothing, so the next frame was never captured (+1 present tick; measured -4..5 ms avg).
            _captureRequested = true;
            PcFrameRenderer renderer = _renderer;
            if (renderer.SnapshotVersion != Volatile.Read(ref _version) || bgra.Length != ScreenWidth * renderer.SnapshotHeight)
            {
                // The snapshot is behind the machine. Idle machine (paused, between paced frames): take it now. Running: StepFrame takes it at the
                // end of the frame, and meanwhile the older (whole) snapshot is drawn if the caller has not seen it.
                bool locked;
                if (renderer.SnapshotVersion == long.MinValue)
                {
                    _sync.Enter();
                    locked = true;
                }
                else
                {
                    locked = _sync.TryEnter();
                }

                if (locked)
                {
                    try
                    {
                        CaptureLockedUnsafe(_renderer);
                    }
                    finally
                    {
                        _sync.Exit();
                    }
                }
                else
                {
                    _captureRequested = true;
                }

                renderer = _renderer;
            }

            if (renderer.SnapshotVersion == long.MinValue || renderer.SnapshotVersion == lastVersion || bgra.Length != ScreenWidth * renderer.SnapshotHeight)
            {
                return false;
            }

            lastVersion = renderer.SnapshotVersion;
            renderer.Draw(bgra);
            return true;
        }
    }

    // Under _sync, at the end of a frame: the renderer may be drawing on another thread, so the snapshot is skipped (and stays requested) rather than waited for.
    private void CaptureForRenderUnsafe()
    {
        if (!_renderSync.TryEnter())
        {
            return;
        }

        try
        {
            CaptureLockedUnsafe(_renderer);
        }
        finally
        {
            _renderSync.Exit();
        }
    }

    // Under both _sync and _renderSync.
    private void CaptureLockedUnsafe(PcFrameRenderer renderer)
    {
        _captureRequested = false;
        renderer.Capture(_build?.Video, IsMonochromeConfiguration(_activeConfiguration ?? _configuration), _version);
    }

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (_build is null)
            {
                return [];
            }

            List<CpuRegisterSnapshot> registers = [];
            foreach (RegisterValue register in _build.Registers)
            {
                registers.Add(new CpuRegisterSnapshot(register.Name, (uint)register.Value, register.Bits));
            }

            return registers;
        }
    }

    /// <summary>One line of the 8088 registers for the debugger.</summary>
    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers)
    {
        ArgumentNullException.ThrowIfNull(registers);
        StringBuilder text = new();
        foreach (CpuRegisterSnapshot register in registers)
        {
            if (text.Length > 0)
            {
                text.Append(' ');
            }

            text.Append(register.Name).Append('=').Append(register.Value.ToString("X4", System.Globalization.CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }

    /// <summary>Reads physical memory without wrapping at the CPU's address-space boundary.</summary>
    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        byte[] bytes = new byte[length];
        lock (_sync)
        {
            if (_build is null)
            {
                return bytes;
            }

            uint maximumAddress = MaximumDebugAddressFor(_activeConfiguration ?? _configuration);
            for (int i = 0; i < length; i++)
            {
                ulong physicalAddress = (ulong)address + (uint)i;
                bytes[i] = physicalAddress <= maximumAddress ? _build.Memory.Read((uint)physicalAddress) : (byte)0xFF;
            }
        }

        return bytes;
    }

    public string DisassembleAt(uint address, int instructionCount) => DisassembleAtCore(address, instructionCount, null);

    public string DisassembleAt(uint address, int instructionCount, int codeBitness)
    {
        if (codeBitness is not (16 or 32)) throw new ArgumentOutOfRangeException(nameof(codeBitness));
        return DisassembleAtCore(address, instructionCount, codeBitness);
    }

    private string DisassembleAtCore(uint address, int instructionCount, int? codeBitness)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        byte[] bytes;
        bool is386;
        bool is486;
        bool supportsCpuid;
        bool default32;
        bool is80286;
        uint? logicalIp;
        lock (_sync)
        {
            int length = (int)Math.Min((long)instructionCount * 15, 0x1000);
            bytes = _build?.ReadPagedCodeAt(address, length) ?? ReadMemory(address, length);
            is486 = Runs486;
            is386 = Runs386 || is486;
            if (codeBitness == 32 && !is386) throw new NotSupportedException("32-bit code requires a 386 or later CPU.");
            default32 = codeBitness == 32 || (codeBitness is null && (_build?.Default32BitCodeAt(address) ?? false));
            logicalIp = _build?.LogicalCodeOffsetAt(address);
            MachineConfiguration configuration = _activeConfiguration ?? _configuration;
            supportsCpuid = is486 && PcHardwareMapper.Processor(configuration, PcModuleConfigurations.Catalog.Board(configuration.BoardKey)!) == "80486dx2";
            is80286 = RunsAt && !Runs386 && !Runs486;
        }
        if (is386)
        {
            return Pc386Disassembler.Disassemble(address, instructionCount, location =>
            {
                ulong offset = (ulong)location - address;
                return offset < (ulong)bytes.Length ? bytes[(int)offset] : (byte)0xFF;
            }, is486, supportsCpuid, default32, logicalIp);
        }
        return Pc8086Disassembler.Disassemble(address, instructionCount, location =>
        {
            ulong offset = (ulong)location - address;
            return offset < (ulong)bytes.Length ? bytes[(int)offset] : (byte)0xFF;
        }, is80286, logicalIp);
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            uint offset = Runs386 || Runs486 ? address : (ushort)address;
            if (_breakpoints.Remove(offset))
            {
                return false;
            }

            return _breakpoints.Add(offset);
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
        }
    }

    /// <summary>Breakpoints match the instruction pointer (IP or EIP), in any segment.</summary>
    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            return [.. _breakpoints.Order()];
        }
    }

    /// <summary>
    /// Zapis stanu (F5/F9): CPU, RAM, PIC, PIT, PPI, DMA, FDC, karta wideo i CRTC. Dyskietki zostają w napędach (zapis
    /// idzie do pliku obrazu od razu, nic nie czeka w pamięci). Gdy kontroler dyskietek wykonuje polecenie, maszyna działa
    /// dalej, aż ono się skończy (najwyżej sekundę emulowanego czasu), bo jego domknięcie nie da się zapisać.
    /// </summary>
    /// <exception cref="NotSupportedException">Konfiguracja sprzętu nie obsługuje zapisu stanu.</exception>
    public byte[] SaveState()
    {
        lock (_sync)
        {
            if (!EnsureBuiltUnsafe())
            {
                throw new InvalidOperationException(LastError ?? ErrorNoMachine);
            }

            if (!_build!.SaveStateSupported)
            {
                throw new NotSupportedException("IBM PC: this hardware setup cannot be saved to a state.");
            }

            FinishDiskCommandUnsafe();
            MachineConfiguration configuration = _activeConfiguration ?? _configuration;
            return (PcSaveState.Capture(configuration.Id, _totalCycles, _build.Built) with { Configuration = configuration }).Serialize();
        }
    }

    /// <summary>Wczytuje stan zapisany przez <see cref="SaveState"/>. Profil z pliku zmienia maszynę; media zostają w napędach.</summary>
    /// <exception cref="InvalidDataException">Plik nie jest stanem IBM PC albo nie pasuje do sprzętu. Maszyna wtedy startuje od zera.</exception>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        PcSaveState state = PcSaveState.Deserialize(data);
        bool switched = false;
        try
        {
            LoadStateCore(state, ref switched);
        }
        finally
        {
            if (switched)
            {
                ConfigurationChanged?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    private void LoadStateCore(PcSaveState state, ref bool switched)
    {
        lock (_sync)
        {
            MachineConfiguration current = _activeConfiguration ?? _configuration;
            MachineConfiguration saved = state.Configuration
                ?? (string.Equals(state.ProfileId, current.Id, StringComparison.Ordinal) ? current
                    : PcModuleConfigurations.FindBasic(state.ProfileId)
                        ?? throw new InvalidDataException($"Nieznany profil IBM PC w stanie: {state.ProfileId}."));
            if (!new ConfigurationValidator(Catalog).Validate(saved).IsValid)
            {
                throw new InvalidDataException("Nieprawidłowa konfiguracja IBM PC w stanie.");
            }
            MachineConfiguration? source = JsonSerializer.SerializeToUtf8Bytes(saved).AsSpan()
                .SequenceEqual(JsonSerializer.SerializeToUtf8Bytes(current)) ? null : saved;
            if (source is not null)
            {
                ApplyConfigurationUnsafe(source);
                switched = true;
                DisposeBuildUnsafe();
            }

            if (!EnsureBuiltUnsafe())
            {
                throw new InvalidOperationException(LastError ?? ErrorNoMachine);
            }

            if (!_build!.SaveStateSupported)
            {
                throw new NotSupportedException("IBM PC: this hardware setup cannot be saved to a state.");
            }

            try
            {
                state.RestoreTo(_build.Built);
                // Host connections cannot be rewound with the guest.
                GatedBackendUnsafe?.Consent.Set(false);
                SerialSocket.Serve((WpfApp4.Emu.Abstractions.Serial.ISerialMachinePort?)null);
                _ = SerialSocket.Link?.Attach(null);
                SetPrinterOutputFile(null);
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                // Zły plik (np. inna karta wideo) mógł już ruszyć część układów: maszyna startuje od zera, zamiast zostać na pół.
                DisposeBuildUnsafe();
                _ = EnsureBuiltUnsafe();
                throw;
            }

            _totalCycles = state.TotalCycles;
            BreakpointHit = false;
            _version++;
        }
    }

    /// <summary>Kończy trwające polecenie kontrolera dyskietek (najwyżej sekundę emulowanego czasu) przed zapisem stanu.</summary>
    private void FinishDiskCommandUnsafe()
    {
        var machine = _build!.Built.Machine;
        long spent = 0;
        while (_build.Fdc.IsBusy && spent < ClockHz)
        {
            long cycles = machine.Run(FinishSliceCycles, CancellationToken.None).CyclesExecuted;
            if (cycles <= 0)
            {
                break;
            }

            spent += cycles;
            _totalCycles += cycles;
        }

        if (_build.Fdc.IsBusy)
        {
            throw new InvalidOperationException("IBM PC: the disk operation did not finish in time; try saving again.");
        }

        _version++;
    }

    public void Dispose()
    {
        MediaLocks.Unregister(this);
        _folderTimer?.Dispose();
        lock (_sync)
        {
            DisposeBuildUnsafe();
        }

        _printerHost.Dispose();
        lock (_audioSync) _wavRecorder.Dispose();
    }

    private bool RomAvailable(string fileName, int length) => _findRom(fileName) is { } path && new FileInfo(path).Length == length;

    /// <summary>Builds the machine unless it exists. False when the BIOS is missing (the screen stays blank).</summary>
    private bool EnsureBuiltUnsafe()
    {
        if (_build is not null)
        {
            return true;
        }

        if (!TryCheckConfigurationUnsafe(out PcMapping mapping))
        {
            return false;
        }

        byte[]? bios = ReadBios(out bool ps2Bios);
        if (bios is null)
        {
            LastError = ErrorNoMachine;
            return false;
        }

        // Profil VGA: option ROM VGA zamiast EGA. Bez pliku nie ma czego podpiąć pod C0000h, więc maszyna się nie uruchamia.
        byte[]? vgaRom = null;
        if (UsesVga)
        {
            vgaRom = ReadOptionRom(VgaOptionRomFile);
            if (vgaRom is null)
            {
                LastError = ErrorNoVgaBios;
                return false;
            }
        }

        _renderer = new PcFrameRenderer(TextFont());
        BuiltMachine built;
        MachineProfile machineProfile = new(_configuration.Id, mapping.Pc386 is not null ? mapping.Cpu : mapping.At is not null ? "80286" : "8086",
            mapping.ClockHz, [], [], [], DisplayName: _configuration.Name);
        if (mapping.Pc386 is { } mapped386)
        {
            Pc386Hardware hardware386 = mapped386 with { AdLib = _adLib, SoundBlaster = _soundBlaster, CmosDirectory = _cmosDirectory, Network = UniqueHubMac(mapped386.Network) };
            ReadOnlyMemory<byte>? videoRom = null;
            if (vgaRom is not null) videoRom = vgaRom;
            else if (hardware386.EgaAdapter && ReadEgaOptionRom() is { } ega) videoRom = ega;
            built = Pc386Machine.Create(machineProfile, bios, hardware386, videoRom);
        }
        else if (mapping.At is { } mappedAt)
        {
            PcAtHardware atHardware = mappedAt with { AdLib = _adLib, SoundBlaster = _soundBlaster, CmosDirectory = _cmosDirectory, Network = UniqueHubMac(mappedAt.Network) };
            // Dysk C w CMOS 12h dopiero po włożeniu obrazu (InsertHardDisk); bez obrazu BIOS czeka na dysk i wiesza się w POST.
            ReadOnlyMemory<byte>? videoRom = null;
            if (vgaRom is not null) videoRom = vgaRom;
            else if (atHardware.EgaAdapter && ReadEgaOptionRom() is { } ega) videoRom = ega;
            built = PcAtMachine.Create(machineProfile, bios, atHardware, videoRom);
        }
        else
        {
            ReadOnlyMemory<byte> xtIdeRom = HasXtIde && ReadRom(XtIdeRomFile, RomLength) is { } xtIde ? xtIde : default;
            PcHardware hardware = mapping.Xt! with
            {
                // GLaBIOS XT expects the XT keyboard latch and switch block.
                Ps2Planar = mapping.Xt!.Ps2Planar && ps2Bios,
                Timing = !ps2Bios && mapping.Xt.Ps2Planar
                    ? mapping.Xt.Timing! with { DramRefresh = new(true, 4) } : mapping.Xt.Timing,
                XtIde = HasXtIde,
                AdLib = _adLib,
                SoundBlaster = _soundBlaster,
                Covox = _covox,
                GameJoystick = _gameJoystick,
                Com1 = _com1,
                Com2 = _com2,
                SerialMouse = _serialMouse,
                SerialMouseOnCom2 = _serialMouseOnCom2,
                LptPrinter = _lptPrinter,
                Cassette = _cassette,
            };
            ReadOnlyMemory<byte> videoRom = vgaRom ?? (hardware.McgaAdapter && ReadOptionRom(McgaOptionRomFile) is { } mcga ? mcga
                : hardware.EgaAdapter && ReadEgaOptionRom() is { } ega ? ega : []);
            built = PcMachine.Create(machineProfile, bios, hardware, videoRom, xtIdeRom);
        }

        if (built.Devices.GetValueOrDefault("video") is PcVideo cga && ReadRom(CgaFontFile, 256 * 8) is { } cgaFont)
            cga.SetCgaFont(cgaFont);
        lock (_audioSync)
        {
            _activeConfiguration = _configuration;
            _build = new PcBuild(built);
            if (_build.Built.Devices.GetValueOrDefault("sb") is SoundBlaster sb)
            {
                sb.InputSource = _sbInputSource;
                sb.InputSampleRate = _sbInputSampleRate;
            }

            _build.Bus?.SetJoystick(1, _joystick | _gamepadJoystick);
            ReattachMediaUnsafe();
            AttachHostFoldersUnsafe(); // also settles the CMOS disk types // po podpięciu obrazu: typ CMOS 12h liczy się z jego geometrii
            ReattachTapeUnsafe();
            AttachPrinterToBuildUnsafe();
            LogNetworkBuiltUnsafe();
        }

        return true;
    }

    private void DisposeBuildUnsafe()
    {
        lock (_audioSync)
        {
            if (_build is null)
            {
                return;
            }

            _build.Dispose(); // the folder images write what the guest left to the host
            _folderImages.Clear();
            _build = null;
            _activeConfiguration = null;
        }
    }

    private bool UsesVga => _configuration.Has(CardIds.Vga) || _configuration.Has(CardIds.PlanarVga);

    /// <summary>Font tekstu we wszystkich profilach PC: <see cref="VgaFontFile"/> (CP437), a bez pliku Spleen 8x16 przestawiony na CP437.</summary>
    internal RasterGlyphFont TextFont()
    {
        if (ReadRom(VgaFontFile, VgaFontLength) is not { } bytes)
        {
            return Cp437RetroFont.Instance;
        }

        return new RasterGlyphFont("ibm-vga-8x16", "IBM VGA 8x16", "Raw VGA 8x16 (CP437)", VgaFontFile, 8, 16, 256, bytes);
    }

    /// <summary>Option ROM EGA (512 B–40 KiB, jak przyjmuje AtBus) albo null, gdy go nie ma lokalnie.</summary>
    private byte[]? ReadEgaOptionRom() => ReadOptionRom(EgaOptionRomFile);

    /// <summary>Option ROM o dowolnym rozmiarze mieszczącym się w C0000h–C9FFFh (512 B–40 KiB), albo null, gdy go nie ma lokalnie.</summary>
    private byte[]? ReadOptionRom(string fileName)
    {
        try
        {
            return _findRom(fileName) is { } path && new FileInfo(path).Length is >= 512 and <= 0xA000 ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>The BIOS to boot: a PS/2 board takes its own file when it is in roms/ (XT: 8, 40 or 64 KiB; AT: 64 KiB), otherwise the GLaBIOS XT / AT BIOS.</summary>
    private byte[]? ReadBios(out bool ps2Bios)
    {
        ps2Bios = false;
        if (Ps2BiosFile(_configuration) is { } own)
        {
            foreach (int length in OwnBiosLengths(_configuration))
            {
                if (ReadRom(own, length) is { } bytes)
                {
                    ps2Bios = true;
                    return bytes;
                }
            }
        }

        return ReadRom(BiosFileName, BiosLength);
    }

    /// <summary>File name of the optional own BIOS of a PS/2 configuration, e.g. <c>ibm-ps2-30-bios.rom</c> or <c>ibm-ps2-50-bios.rom</c>; null on other boards.</summary>
    public static string? Ps2BiosFile(MachineConfiguration configuration) =>
        PcBoards.Ps2Boards.Contains(configuration.BoardKey, StringComparer.Ordinal) ? $"{configuration.BoardKey}-bios.rom" : null;

    /// <summary>Sizes an own BIOS file may have: the AT bus takes 64 KiB, the XT bus an 8 KiB, 40 KiB or 64 KiB image.</summary>
    private static int[] OwnBiosLengths(MachineConfiguration configuration) => IsAtBoard(configuration) ? [0x10000] : [0x2000, 0xA000, 0x10000];

    private byte[]? ReadRom(string fileName, int length)
    {
        try
        {
            return _findRom(fileName) is { } path && new FileInfo(path).Length == length ? File.ReadAllBytes(path) : null;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    /// <summary>Looks for the file in <c>roms/ibm-pc-5150/</c> and <c>roms/ibm-pc-at-5170/</c> (the file names differ).</summary>
    private static string? FindLocalRom(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            foreach (string folder in (ReadOnlySpan<string>)[RomFolder, AtRomFolder, Rom386Folder, EgaRomFolder, VgaRomFolder, McgaRomFolder, CgaRomFolder, Ps2Model25Key, Ps2Model30Key, PcBoards.Ps2Model30286Key, PcBoards.Ps2Model50Key, PcBoards.Ps2Model60Key])
            {
                string candidate = Path.Combine(directory.FullName, "roms", folder, fileName);
                if (File.Exists(candidate))
                {
                    return candidate;
                }
            }
        }

        return null;
    }

    /// <summary>
    /// The built machine and the parts the session talks to. The XT (<see cref="PcBus"/>, 8088) and the AT (<see cref="AtBus"/>,
    /// 80286) differ in bus and CPU; the XT-only parts (game port, cassette, LPT) are null on the AT.
    /// </summary>
    private sealed class PcBuild : IDisposable
    {
        /// <summary>F1–F10 in set 1 (3Bh–44h) and their set 2 make codes, which the AT keyboard controller takes.</summary>
        private static readonly byte[] FunctionKeysSet2 = [0x05, 0x06, 0x04, 0x0C, 0x03, 0x0B, 0x83, 0x0A, 0x01, 0x09];

        private readonly Cpu8086? _cpu86;
        private readonly Cpu80286? _cpu286;
        private readonly Cpu80386? _cpu386;

        public PcBuild(BuiltMachine built)
        {
            Built = built;
            _cpu86 = built.Machine.Cpu as Cpu8086;
            _cpu286 = built.Machine.Cpu as Cpu80286;
            _cpu386 = built.Machine.Cpu as Cpu80386;
            Bus = built.Devices["bus"] as PcBus;
            At = built.Devices["bus"] as AtBus;
            Video = built.Devices["video"];
            Floppy = (FloppyDriveSet)built.Devices["floppy"];
            Fdc = Bus?.Fdc ?? At!.Fdc;
            Xt = built.Devices.GetValueOrDefault("hdc") as XtIdeController;
            HardDisk = Xt?.Drive ?? At?.HardDriveC;
            Cd = At?.CdController;
            Network = At?.Ne2000;
        }

        public BuiltMachine Built { get; }

        /// <summary>The XT's bus; null on the AT.</summary>
        public PcBus? Bus { get; }

        /// <summary>The AT's bus; null on the XT.</summary>
        public AtBus? At { get; }

        public IBus Memory => Built.Machine.Bus;

        public WpfApp4.Emu.Abstractions.IDevice Video { get; }

        public FloppyDriveSet Floppy { get; }

        public Fdc765 Fdc { get; }

        /// <summary>The XT-IDE card (XT only).</summary>
        public XtIdeController? Xt { get; }

        /// <summary>Drive C: of either machine: the XT-IDE's drive, or the AT's WD1003 drive.</summary>
        public HardDrive? HardDisk { get; }

        /// <summary>The ATAPI CD-ROM of the 386 board; null when the configuration has none.</summary>
        public AtapiCdController? Cd { get; }

        /// <summary>The NE2000 of the 386 board; null when the configuration has none.</summary>
        public Ne2000? Network { get; }

        public IReadOnlyList<RegisterValue> Registers => _cpu86?.Registers ?? _cpu286?.Registers ?? _cpu386!.Registers;

        public bool Halted => _cpu86 is not null ? _cpu86.Halted && !_cpu86.InterruptsEnabled
            : _cpu286 is not null ? _cpu286.Halted && !_cpu286.InterruptsEnabled
            : _cpu386!.Halted && (_cpu386.GetRegister("EFLAGS") & 0x200L) == 0;

        public uint InstructionPointer => _cpu86 is not null ? _cpu86.InstructionPointer
            : _cpu286 is not null ? _cpu286.InstructionPointer : (uint)_cpu386!.GetRegister("EIP");

        public bool Default32BitCodeAt(uint address) => _cpu386 is not null
            && _cpu386.ProgramCounter == address && _cpu386.Default32BitCode;

        public byte[]? ReadPagedCodeAt(uint address, int length)
        {
            if (_cpu386 is null || _cpu386.ProgramCounter != address || (_cpu386.GetRegister("CR0") & 0x80000000L) == 0)
                return null;
            byte[] bytes = new byte[length];
            for (int i = 0; i < length; i++)
            {
                ulong linear = (ulong)address + (uint)i;
                bytes[i] = linear <= uint.MaxValue && _cpu386.TryTranslateDebugLinearAddress((uint)linear, out uint physical)
                    ? Memory.Read(physical) : (byte)0xFF;
            }
            return bytes;
        }

        public uint? LogicalCodeOffsetAt(uint address)
        {
            if (_cpu386 is not null)
                return _cpu386.ProgramCounter == address
                    ? (uint)_cpu386.GetRegister("EIP") : null;
            if (_cpu286 is not null) return _cpu286.ProgramCounter == address ? _cpu286.InstructionPointer : null;
            return _cpu86!.ProgramCounter == address ? _cpu86.InstructionPointer : null;
        }

        /// <summary>Save state support follows the XT bus or the fixed 5170 AT baseline.</summary>
        public bool SaveStateSupported => At?.SaveStateSupported ?? Bus?.SaveStateSupported ?? false;

        /// <summary>False when the key was not accepted: the AT's 8042 refuses keys while the keyboard is disabled or scanning is off.</summary>
        public bool SetKey(byte scanCode, bool down)
        {
            if (Bus is not null)
            {
                Bus.SetKey(scanCode, down);
                return true;
            }

            // The AT keyboard has separate arrow keys: set 2 with the E0 prefix (E0 75 up, E0 72 down, E0 6B left, E0 74 right), which the 8042 translates to E0 48 ... for the BIOS.
            if (scanCode is 0x48 or 0x50 or 0x4B or 0x4D)
            {
                byte set2 = scanCode switch { 0x48 => 0x75, 0x50 => 0x72, 0x4B => 0x6B, _ => 0x74 };
                return At!.KeyboardController.TrySendKey(set2, down, extended: true);
            }

            // Left Alt: set 2 code 11h, which the 8042 translates to 38h (the table in Kbc8042 maps 0x11 -> 0x38). Without it Alt+F1 (Volkov Commander drive menu) reached the BIOS as plain F1.
            if (scanCode == 0x38)
            {
                return At!.KeyboardController.TrySendKey(0x11, down);
            }

            return scanCode is >= 0x3B and <= 0x44
                && At!.KeyboardController.TrySendKey(FunctionKeysSet2[scanCode - 0x3B], down);
        }

        public void TypeCharacter(byte value)
        {
            if (Bus is not null)
            {
                Bus.TypeCharacter(value);
                return;
            }

            _ = At!.KeyboardInput.TryEnqueueInput(value);
        }

        public int ReadSamples(Span<short> destination) => Bus is not null ? Bus.ReadSamples(destination) : At!.ReadSamples(destination);

        public void Dispose()
        {
            HardDisk?.Dispose();
            At?.HardDriveD.Dispose();
            Cd?.SetMedia(null); // closes the image file
            Network?.Dispose();
        }
    }
}

/// <summary>Why a configuration was refused at start: <see cref="Key"/> is a session error key, <see cref="Items"/> the validator codes or the gap names.</summary>
public sealed record PcConfigurationRefusal(string Key, IReadOnlyList<string> Items);
