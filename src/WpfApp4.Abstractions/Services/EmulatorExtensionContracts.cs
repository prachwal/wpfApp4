using System.Diagnostics.CodeAnalysis;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services;

/// <summary>Exports a machine's recorded cassette signal to a new WAV file.</summary>
public interface IEmulatorTapeWriter
{
    bool SaveTape(string filePath);
}

/// <summary>
/// Monitor phosphor / monochrome display filter mode shared across all emulated machines.
/// </summary>
public enum MonitorPhosphorMode
{
    Color = 0,
    Green = 1,
    Amber = 2,
    Monochrome = 3
}

/// <summary>How the emulated framebuffer is scaled inside the viewport.</summary>
public enum MonitorScalingMode
{
    /// <summary>Fills the viewport preserving 4:3 CRT aspect ratio using GPU sharp-bilinear scaling (with smooth high-quality fallback) and zero uneven pixel distortion.</summary>
    Fit = 0,

    /// <summary>Exact whole-number physical pixel multiples (1x, 2x, 3x...) with nearest-neighbour sampling — zero uneven pixel distortion. Falls back to Fit when smaller than 1x.</summary>
    [SuppressMessage("Naming", "CA1720:Identifier contains type name", Justification = "Domain term for whole-number pixel scaling.")]
    Integer = 1,
}

/// <summary>
/// Machine-agnostic contract for capturing PNG screenshots and recording 16-bit PCM WAV audio.
/// </summary>
public interface IEmulatorCaptureController
{
    bool IsRecordingWav { get; }

    bool SaveScreenshotToFile(string filePath);

    bool StartWavRecording(string filePath);

    string? StopWavRecording();
}

/// <summary>One PCM ring's opt-in write counters and fixed span-size histogram.</summary>
public sealed record EmulatorPcmWriteRing(string Device, long ScalarWriteCalls, long SpanWriteCalls, long Samples,
    IReadOnlyList<long> SpanBlockHistogram, long? Dropped = null, long? Missing = null, int? Buffered = null);

/// <summary>PCM write-counter snapshot. Timestamp uses Stopwatch.GetTimestamp units.</summary>
public sealed record EmulatorPcmWriteSnapshot(long Timestamp, IReadOnlyList<EmulatorPcmWriteRing> Rings);

/// <summary>Optional diagnostics for PCM producer writes on a machine.</summary>
public interface IEmulatorPcmWriteDiagnostics
{
    void SetPcmWriteDiagnostics(bool enabled, bool reset);
    EmulatorPcmWriteSnapshot GetPcmWriteSnapshot();
}

/// <summary>Firmware currently selected on a machine copy and the four local ROM page paths that can compose it.</summary>
public sealed record EmulatorFirmwareStatus(
    string MainFirmware,
    string ExtensionFirmware,
    IReadOnlyDictionary<string, string?> Pages,
    string? Error);

/// <summary>Optional local firmware selection for a machine. Implementations retain the paths per machine copy.</summary>
public interface IEmulatorFirmwareController
{
    EmulatorFirmwareStatus FirmwareStatus { get; }

    Task<bool> UseDiagnosticFirmwareAsync();

    Task<bool> SelectMainFirmwareAsync(string filePath);

    Task<bool> SelectFirmwarePageAsync(string pageId, string filePath);

    Task<bool> SelectExtensionFirmwareAsync(string? filePath);
}

/// <summary>Firmware supplied to optional expansion cards and exposed by machine_firmware.</summary>
public sealed record EmulatorCardFirmwareStatus(string CardId, string Name, int Slot, string? FilePath,
    int RequiredBytes, bool Loaded, string Status);

/// <summary>Optional local ROM selection for expansion cards.</summary>
public interface IEmulatorCardFirmwareController
{
    IReadOnlyList<EmulatorCardFirmwareStatus> CardFirmwareStatus { get; }
    Task<bool> SelectCardFirmwareAsync(string cardId, string? filePath);
}

/// <summary>Optional local Disk II PROM selection for machines with an Apple II Disk II card.</summary>
public sealed record EmulatorDiskFirmwareStatus(string? P5Name, string? P6Name, string? Error, bool Installed);

public interface IEmulatorDiskFirmwareController
{
    EmulatorDiskFirmwareStatus DiskFirmwareStatus { get; }

    Task<bool> SelectDisk2P5FirmwareAsync(string filePath);

    Task<bool> SelectDisk2P6FirmwareAsync(string filePath);

    Task<bool> ClearDisk2FirmwareAsync();
}

/// <summary>
/// Machine-agnostic display post-processing options (CRT scanlines, phosphor filter, temporal frame blending and the
/// CRT colour adjustments). Defaults leave the picture unchanged: strength 0 (off), bleed 0, saturation 100.
/// </summary>
public interface IEmulatorDisplayOptions
{
    /// <summary>Current text grid dimensions, when the machine exposes them.</summary>
    string? DisplayMode => null;

    bool ShowScanlines { get; set; }

    MonitorPhosphorMode PhosphorMode { get; set; }

    bool EnableFrameBlending { get; set; }

    /// <summary>Intensity of the CRT colour effect, 0 (off) to 100. It mixes bleed and saturation into the picture.</summary>
    int CrtStrength { get; set; }

    /// <summary>Horizontal colour bleed (colour smear), 0 to 100.</summary>
    int ColorBleed { get; set; }

    /// <summary>Colour saturation in percent, 0 to 200; 100 is unchanged (PAL and NTSC differ mainly here).</summary>
    int Saturation { get; set; }

    MonitorScalingMode ScalingMode { get => MonitorScalingMode.Fit; set { } }

    /// <summary>Exponential CRT phosphor afterglow decay intensity, 0 (off) to 100.</summary>
    int PhosphorDecay { get => 0; set { } }

    /// <summary>CRT barrel curvature intensity, 0 (off) to 100.</summary>
    int CrtCurvature { get => 0; set { } }

    /// <summary>CRT bloom, vignette and glass reflection intensity, 0 (off) to 100.</summary>
    int CrtGlow { get => 0; set { } }
}

/// <summary>
/// Machine-agnostic emulation speed switch (real time or unlimited).
/// </summary>
public interface IEmulatorSpeedController
{
    bool IsUnlimitedSpeed { get; set; }
}

/// <summary>Live runtime telemetry snapshot exposed to MCP status.</summary>
public sealed record EmulatorTelemetrySnapshot(double Fps, int NominalFps, double RealTimePercent, long TotalCycles, int ClockHz);

/// <summary>Optional contract for emulators reporting live FPS and cycle telemetry.</summary>
public interface IEmulatorTelemetryController
{
    EmulatorTelemetrySnapshot? Telemetry { get; }
}

/// <summary>
/// Optional contract for machines with joystick ports, used to drive them remotely (MCP).
/// A remotely set state is held until replaced; pass all <c>false</c> to release.
/// </summary>
public interface IEmulatorJoystickController
{
    IReadOnlyList<int> JoystickPorts { get; }

    /// <summary>Why the joystick cannot be used right now (for example no interface is plugged in), else null.</summary>
    string? JoystickUnavailableReason => null;

    bool SetJoystick(int port, bool up, bool down, bool left, bool right, bool fire);
}

/// <summary>NES pad and PPU status exposed to the runtime tools.</summary>
public sealed record EmulatorNesPpuState(
    int Scanline,
    int Dot,
    long FrameCount,
    ushort VramAddress,
    ushort TempAddress,
    byte FineX,
    bool WriteToggle,
    bool NmiLine,
    bool RenderingEnabled,
    bool OddFrame,
    bool NmiEnabled);

/// <summary>NES-specific input and read-only PPU status for the MCP runtime tools.</summary>
public interface IEmulatorNesController
{
    /// <summary>Sets the complete state of pad 1 or 2. Button names: A, B, Select, Start, Up, Down, Left, Right.</summary>
    bool SetButtons(int port, IReadOnlyList<string> buttons);

    EmulatorNesPpuState ReadPpuState();

    byte[] CapturePpuPalette();

    byte[] CapturePpuOam();

    byte[] CapturePpuNametables();

    byte[] CapturePpuPatterns();
}

/// <summary>A removable device on a machine's expansion connector.</summary>
public sealed record EmulatorExpansion(string Id, string Name, bool IsAvailable, bool IsAttached, string? UnavailableReason);

/// <summary>
/// Optional contract for machines with removable expansion devices (ZX Spectrum Kempston, Melodik).
/// Plugging or unplugging power-cycles the machine, as on real hardware.
/// </summary>
public interface IEmulatorExpansionController
{
    IReadOnlyList<EmulatorExpansion> Expansions { get; }

    /// <summary>False when the id is unknown or the device cannot be used with the current model.</summary>
    bool SetExpansionAttached(string id, bool attached);
}

/// <summary>
/// Expansion devices that belong to one copy of a machine rather than to the machine type: the start page saves which
/// of them are attached with the tile and attaches them again. The machine raises PropertyChanged for
/// <see cref="IEmulatorExpansionController.Expansions"/> when one of them changes.
/// </summary>
public interface IEmulatorCopyExpansions : IEmulatorExpansionController
{
    IReadOnlyList<string> CopyExpansionIds { get; }
}

/// <summary>Captured printer input or progress units; see <see cref="CountUnit"/> (the ZX Printer counts dots).</summary>
/// <param name="DeviceNumber">IEC device number; null for non-IEC printers such as Centronics and ZX Printer.</param>
public sealed record PrinterStatus(string ProfileId, string Name, int? DeviceNumber, int BytesReceived, bool Overflowed, string CountUnit = "bytes");

/// <summary>
/// Optional contract for machines with printout support. IEC printer profiles use expansion ids named
/// <c>printer-&lt;profile&gt;</c>; machine-specific devices may use another id (ZX uses <c>zxprinter</c>).
/// </summary>
public interface IEmulatorPrinterController
{
    /// <summary>File extension for <see cref="RawPrintout"/> (normally <c>.prn</c>).</summary>
    string RawPrintoutExtension => ".prn";

    /// <summary>The attached printer, or null.</summary>
    PrinterStatus? PrinterStatus { get; }

    /// <summary>
    /// Renders everything printed so far and writes one PNG per page next to <paramref name="filePath"/>: <c>name-0001.png</c>,
    /// <c>name-0002.png</c>... Returns the files; empty when nothing was printed. Existing files are replaced.
    /// </summary>
    IReadOnlyList<string> SavePrintout(string filePath);

    /// <summary>Forgets what was printed, as tearing off the paper.</summary>
    void ClearPrintout();

    /// <summary>The pages of everything printed so far, drawn now; empty when nothing was printed. Costs a render, so a preview asks only when the job changed.</summary>
    IReadOnlyList<PrintoutPage> RenderPrintout();

    /// <summary>The bytes the printer received, as a program sent them.</summary>
    byte[] RawPrintout();
}

/// <summary>
/// Printer output that is also written to a host file as the program prints. Null path detaches it.
/// The file is appended to, never truncated; a path that cannot be opened throws (the reason reaches MCP).
/// </summary>
public interface IEmulatorPrinterFileOutput
{
    /// <summary>The file the printer writes to, or null.</summary>
    string? PrinterOutputFile { get; }

    void SetPrinterOutputFile(string? filePath);
}

/// <summary>
/// Machine with a choice of video connection (Atari 8-bit). Options are the names of the machine's connection enum,
/// lower-cased, so the list the tools show always matches the code.
/// </summary>
public interface IEmulatorVideoConnection
{
    IReadOnlyList<string> VideoConnectionOptions { get; }

    /// <summary>The current option, one of <see cref="VideoConnectionOptions"/>.</summary>
    string VideoConnection { get; }

    /// <summary>Chooses an option (case-insensitive); false when it is not one of <see cref="VideoConnectionOptions"/>.</summary>
    bool SetVideoConnection(string value);
}

/// <summary>Raised when the attached printer, its job, or its overflow state changes.</summary>
public interface IEmulatorPrinterNotifications
{
    event EventHandler? PrinterChanged;
}

/// <summary>Ostatnie polecenie i stan emulowanego adaptera WiC64.</summary>
public sealed record WiC64Status(byte? LastCommand, string? LastAddress, byte? LastStatus, bool IsBusy);

/// <summary>Opcjonalny stan WiC64 udostępniany przez emulator.</summary>
public interface IEmulatorWiC64Status
{
    WiC64Status? WiC64Status { get; }
}

/// <summary>Stan emulowanej karty RR-Net.</summary>
public sealed record RrNetStatus(string MacAddress, long SentFrames, long ReceivedFrames, long DroppedFrames, string Network);

/// <summary>Opcjonalny stan karty RR-Net.</summary>
public interface IEmulatorRrNetStatus
{
    RrNetStatus? RrNetStatus { get; }
}

/// <summary>Stan połączenia i ostatniej transakcji FujiNet.</summary>
public sealed record FujiNetStatus(int Port, bool Connected, string? LastFrame, long Timeouts);

/// <summary>Opcjonalny stan połączenia FujiNet.</summary>
public interface IEmulatorFujiNetStatus
{
    FujiNetStatus? FujiNetStatus { get; }
}

/// <summary>The Spectranet card: whether its memory is paged in, whether the firmware changed its flash, and its four sockets.</summary>
public sealed record SpectranetStatus(bool IsPaged, bool IsFlashModified, IReadOnlyList<string> Sockets);

/// <summary>Optional state of a Spectranet; null while none is fitted.</summary>
public interface IEmulatorSpectranetStatus
{
    SpectranetStatus? SpectranetStatus { get; }
}

/// <summary>One drive of a Microdrive chain. <see cref="Index"/> is zero based (BASIC drive = index + 1).</summary>
public sealed record EmulatorMicrodrive(
    int Index, string? CartridgeName, int SectorCount, bool IsMotorOn, bool IsWriteProtected, bool HasUnsavedChanges);

/// <summary>
/// Optional contract for machines with ZX Microdrives. <see cref="Microdrives"/> is empty while the
/// interface that carries them is unplugged. Writes stay in memory until saved; implementations save on
/// eject and before the cartridge can be lost, and never replace a file with a partial image.
/// </summary>
public interface IEmulatorMicrodriveController
{
    IReadOnlyList<EmulatorMicrodrive> Microdrives { get; }

    /// <summary>Why the last operation returned false.</summary>
    string? MicrodriveError { get; }

    bool InsertMicrodriveCartridge(int index, string filePath);

    bool EjectMicrodriveCartridge(int index);

    /// <summary>Creates a blank, unformatted cartridge in a new file; an existing file is not overwritten.</summary>
    bool CreateMicrodriveCartridge(int index, string filePath);

    bool SaveMicrodriveCartridge(int index);

    bool SetMicrodriveWriteProtection(int index, bool writeProtected);
}

/// <summary>The hard disk of a machine's disk controller (IBM PC: XT-IDE drive C:). <see cref="IsWritable"/> is what the image was opened with.</summary>
public sealed record EmulatorHardDisk(string? ImageName, bool IsWritable, bool IsConnected, string? Description)
{
    /// <summary>Opcjonalne kody ostrzeżeń geometrii obrazu.</summary>
    public string? GeometryWarning { get; init; }
}

/// <summary>Optional read-only view of a host folder shared as a hard disk (<c>hdd-folder</c>, T17.13).</summary>
public interface IEmulatorHostFolderStatus
{
    /// <summary>One of none, no-consent, ready, mounted, missing, refused, busy (see the PC module's session).</summary>
    string HostFolderStatus { get; }

    /// <summary>
    /// Read only for MCP: the user ticks the consent box in the machine's panel, no action sets it. Without it the configured
    /// host folder is not shown to the guest.
    /// </summary>
    bool HostFolderConsent { get; }

    /// <summary>Full paths of the folders the guest sees, by drive (hd0 = C:, hd1 = D:).</summary>
    IReadOnlyDictionary<string, string> HostFolders { get; }

    /// <summary>The last problem writing the guest's changes back to the folder; null when the last write worked.</summary>
    string? HostFolderError { get; }

    /// <summary>Copies (<c>.conflict-*</c>) written beside files the host changed meanwhile.</summary>
    IReadOnlyList<string> HostFolderConflicts { get; }

    /// <summary>Images the configuration names that were not mounted (file not found, path refused, in use), one line each ("hd0: path: reason"); empty when all went in.</summary>
    IReadOnlyList<string> ConfiguredMediaProblems { get; }
}

/// <summary>
/// Optional contract for machines with a fixed disk. <see cref="HardDisk"/> is null while the controller that carries the
/// disk is not fitted. The image is held open while attached, so the drive can write back to it.
/// </summary>
public interface IEmulatorHardDiskController
{
    EmulatorHardDisk? HardDisk { get; }

    /// <summary>Why the last insert or eject returned false, in the user's language; null after one that worked.</summary>
    string? HardDiskError { get; }

    bool InsertHardDisk(string filePath, bool writable);

    bool EjectHardDisk();
}

/// <summary>The ATAPI CD-ROM drive of a machine. <see cref="RemovalPrevented"/>: the guest locked the tray (PREVENT MEDIUM REMOVAL).</summary>
public sealed record EmulatorCdRom(string? ImageName, bool HasDisc, bool RemovalPrevented, string? Description);

/// <summary>
/// Optional contract for machines with a CD-ROM drive (Generic PC 386: ATAPI on the secondary IDE channel). A disc is an <c>.iso</c> or a raw
/// 2352-byte <c>.bin</c> of one data track and is read only, so the same file may be in several machines. The guest can eject it (START STOP UNIT)
/// unless it locked the tray; <see cref="CdRom"/> then shows an empty drive. <see cref="CdRom"/> is null while the configuration has no drive.
/// </summary>
public interface IEmulatorCdRomController
{
    EmulatorCdRom? CdRom { get; }

    /// <summary>Why the last insert or eject returned false, in the user's language; null after one that worked.</summary>
    string? CdRomError { get; }

    bool InsertCdRom(string filePath);

    bool EjectCdRom();
}

/// <summary>
/// A network card of a machine, as the MCP sees it. <see cref="Backend"/> is what is connected now (<c>net-none</c>: the cable leads nowhere, frames the guest sends
/// are dropped); <see cref="RequestedBackend"/> is what the configuration stores (<c>net-hub</c>, <c>net-slirp</c>). The hub and the SLIRP connect only while
/// <see cref="Consent"/> is true, which the user sets with the "Allow network connections" box in the machine's panel (per copy, off at every start, never kept) and no
/// MCP action can set. <see cref="AllowLocalTargets"/> and <see cref="AllowPrivateTargets"/> are the settings-file exceptions (<c>Network:AllowLocalTargets</c>,
/// <c>Network:AllowPrivateTargets</c>), read only. The frame counters count what the card sent and received, also frames a <c>net-none</c> backend dropped;
/// <see cref="Host"/> counts what the SLIRP did on the host (null for the hub and without consent).
/// </summary>
public sealed record EmulatorNetwork(string Card, string Backend, string RequestedBackend, bool Connected, int BasePort, int Irq, string MacAddress,
    long TxFrames, long RxFrames, long TxBytes, long RxBytes, long DroppedRxFrames,
    bool Consent = false, bool AllowLocalTargets = false, bool AllowPrivateTargets = false, EmulatorNetworkHost? Host = null);

/// <summary>What the SLIRP backend did on the host network: sockets open now, connections opened in total, bytes each way, refusals by reason (<c>local</c>, <c>private</c>, <c>port</c>, <c>tcpLimit</c>, ...) and malformed packets.</summary>
public sealed record EmulatorNetworkHost(long OpenTcp, long OpenUdp, long TotalConnections, long BytesOut, long BytesIn, long DeniedTotal,
    IReadOnlyDictionary<string, long> Denied, long ParserErrors);

/// <summary>
/// Optional contract for machines with a network card (Generic PC 386: NE2000). Read only: the consent for a hub or SLIRP connection is never set from MCP;
/// <see cref="Network"/> is null while the configuration has no card.
/// </summary>
public interface IEmulatorNetworkStatus
{
    EmulatorNetwork? Network { get; }
}

/// <summary>
/// Optional contract for machines with a cartridge slot.
/// </summary>
public interface IEmulatorCartridgeController
{
    bool IsCartridgeInserted { get; }

    bool InsertCartridge(string filePath);

    bool EjectCartridge();
}

/// <summary>One floppy drive as the MCP reports it. <see cref="UnsavedChanges"/>: writes kept in memory, not yet in the file.</summary>
public sealed record EmulatorDiskDriveStatus(int DriveIndex, string? Path, bool Writable, bool UnsavedChanges);

/// <summary>
/// Optional contract for machines with several floppy drives (Amiga DF0 and DF1). Writes stay in memory until the disk is
/// saved or ejected; <see cref="SaveDisk"/> writes the whole image back to its file.
/// </summary>
public interface IEmulatorDiskDrives
{
    IReadOnlyList<EmulatorDiskDriveStatus> DiskDrives { get; }

    bool SaveDisk(int driveIndex = 0);
}

/// <summary>Physical floppy drive settings, independent of the inserted disk.</summary>
public sealed record EmulatorDiskDriveConfiguration(int DriveIndex, bool EightInch, bool DoubleSided, bool DoubleTrack, byte StepRate);

public interface IEmulatorDiskDriveConfiguration
{
    IReadOnlyList<EmulatorDiskDriveConfiguration> DiskDriveConfigurations { get; }
    bool ConfigureDiskDrive(EmulatorDiskDriveConfiguration configuration);
}

/// <summary>
/// Optional contract for machines that load a raw program straight into RAM.
/// </summary>
public interface IEmulatorProgramController
{
    /// <summary>Why the last load returned false, in the user's language.</summary>
    string? ProgramError { get; }

    /// <summary>Copies the file to <paramref name="loadAddress"/> and jumps to the start address (default: load address).</summary>
    bool LoadProgram(string filePath, ushort loadAddress, ushort? startAddress = null);
}

/// <summary>
/// Optional contract for machines that run a program held in memory: the program goes onto a made-up, read-only disk
/// in drive 8 (no host file, so nothing is written back). The user then types LOAD"*",8,1 and RUN, as on a real C64.
/// </summary>
public interface IEmulatorProgramDiskController
{
    /// <summary>Why the last <see cref="InsertProgramDisk"/> returned false, in the user's language.</summary>
    string? ProgramDiskError { get; }

    bool InsertProgramDisk(string name, ReadOnlyMemory<byte> prg);
}

/// <summary>
/// Optional contract for machines with pointer devices (the C64 1351 mouse and light pen, both in control port 1).
/// A device that is not fitted refuses the input, so the caller learns it from the result.
/// </summary>
public interface IEmulatorPointerInput
{
    /// <summary>Relative mouse motion and its left button; false when the mouse is not fitted.</summary>
    bool SetMouse(int deltaX, int deltaY, bool leftButton);

    /// <summary>Light pen on a pixel of the visible picture (0-based) and its button; false when the pen is not fitted.</summary>
    bool SetLightPen(int x, int y, bool pressed);
}

/// <summary>
/// Where an emulated pointer is on the guest's screen, in the guest's pixels (0,0 = top left of the picture).
/// <see cref="Valid"/> is false while the machine is off or its system has not set the pointer up yet.
/// <see cref="Moving"/>: a <see cref="IEmulatorPointerPosition.MovePointerTo"/> is still being carried out; <see cref="TargetX"/> and
/// <see cref="TargetY"/> are where it goes. <see cref="Reached"/> and <see cref="TimedOut"/> tell how the last move ended.
/// <see cref="Source"/> names where the position was read.
/// </summary>
public sealed record EmulatorPointerPosition(
    bool Valid, int X, int Y, bool LeftButton, int ScreenWidth, int ScreenHeight,
    bool Moving, int? TargetX, int? TargetY, bool Reached, bool TimedOut, string Source);

/// <summary>
/// Optional contract for machines whose pointer position can be read and set absolutely (the Macintosh: the position is read from
/// the System's own pointer variable and reached by feeding the relative mouse until it matches). The move is carried out by the
/// running machine, so the call returns at once; poll <see cref="GetPointerPosition"/>.
/// </summary>
public interface IEmulatorPointerPosition
{
    EmulatorPointerPosition GetPointerPosition();

    /// <summary>Starts moving the pointer to a pixel of the guest screen (clamped to it); the button is held until the next call. False when the machine is off.</summary>
    bool MovePointerTo(int x, int y, bool leftButton);
}

/// <summary>
/// The C64 on-screen keyboard: its panel and presses of its keys by id (<see cref="OnScreenKeyIds"/>). A press holds the key
/// for the real hold time, then releases it; a latch (SHIFT, C=, CTRL) toggles and stays held until pressed again.
/// </summary>
public interface IEmulatorOnScreenKeyboard
{
    /// <summary>Whether the on-screen keyboard panel is shown.</summary>
    bool IsOnScreenKeyboardVisible { get; set; }

    /// <summary>Every key id the panel has.</summary>
    IReadOnlyList<string> OnScreenKeyIds { get; }

    /// <summary>Presses a key by id; false for an unknown id.</summary>
    bool PressOnScreenKey(string keyId);
}

/// <summary>
/// A machine copy's first use (its first open after it was added): the machine may mount its default media once, never again.
/// </summary>
public interface IEmulatorFirstUseMedia
{
    void MountFirstUseMedia();
}

/// <summary>
/// Machine-agnostic model / ROM profile selection and persistence contract.
/// </summary>
public interface IEmulatorProfileSelector
{
    string SelectedProfileId { get; }

    IReadOnlyList<string> AvailableProfileIds { get; }

    bool SelectProfile(string profileId);
}

/// <summary>
/// Choice of the CIA chip version on a machine that has CIAs of two kinds (C64: the old MOS 6526, whose interrupt output
/// shows one cycle late, or the 6526A). Ids are "6526" and "6526a". Selecting a different one rebuilds the machine, so the
/// disk, tape and cartridge are lost, as with a region or SID change.
/// </summary>
public interface IEmulatorCiaRevision
{
    IReadOnlyList<string> CiaRevisionIds { get; }

    string SelectedCiaRevisionId { get; }

    /// <summary>False for an unknown id.</summary>
    bool SelectCiaRevision(string revisionId);
}

/// <summary>
/// Machine-agnostic save state and snapshot persistence contract (F5 QuickSave / F9 QuickLoad + file save/load).
/// </summary>
public interface IEmulatorStateController
{
    string StateFileExtension { get; }

    bool HasQuickSave { get; }

    bool QuickSave();

    bool QuickLoad();

    bool SaveStateToFile(string filePath);

    bool LoadStateFromFile(string filePath);
}

/// <summary>Optional with <see cref="IEmulatorStateController"/>: the localized reason the last save or load was refused, or null after one that worked.</summary>
public interface IEmulatorStateRefusal
{
    string? LastStateRefusal { get; }
}

/// <summary>
/// Snapshot of a single CPU register value exposed by <see cref="IEmulatorDebuggerController"/>.
/// </summary>
public readonly record struct CpuRegisterSnapshot(string Name, uint Value, int BitWidth);

/// <summary>
/// Machine-agnostic CPU &amp; RAM live debugger contract (registers, disassembler, memory inspector, stepping, breakpoints).
/// </summary>
public interface IEmulatorDebuggerController
{
    string CpuArchitecture { get; }

    /// <summary>The highest address the debugger accepts for this machine.</summary>
    uint MaximumDebugAddress => ushort.MaxValue;

    bool IsDebuggerOpen { get; set; }

    IReadOnlyList<CpuRegisterSnapshot> ReadRegisters();

    byte[] ReadMemory(uint address, int length);

    string DisassembleAt(uint address, int instructionCount);

    /// <summary>Disassembles with an explicit instruction size when the machine supports it.</summary>
    string DisassembleAt(uint address, int instructionCount, int codeBitness) =>
        throw new NotSupportedException("This debugger does not support selecting code bitness.");

    void StepInstruction();

    bool ToggleBreakpoint(uint address);

    void ClearBreakpoints();

    IReadOnlyList<uint> GetBreakpoints();
}

/// <summary>Machines built from a board, cards in slots and devices on card connectors (PC family).</summary>
public interface IEmulatorConfigurationController
{
    ConfigurationCatalog Catalog { get; }

    /// <summary>Availability of local ROM sets, when the machine uses external firmware.</summary>
    IRomSetCatalog? RomSets => null;

    /// <summary>The saved configuration; the machine is built from it at the next power-on or reset.</summary>
    MachineConfiguration Configuration { get; }

    /// <summary>What the running machine was built from; null while powered off.</summary>
    MachineConfiguration? ActiveConfiguration { get; }

    /// <summary>
    /// Stores the configuration and raises PropertyChanged(Configuration); false for a board outside the catalog.
    /// Errors from the validator do not block storing, only starting.
    /// </summary>
    bool SetConfiguration(MachineConfiguration configuration);

    /// <summary>
    /// Why the last start or reset from the stored configuration was refused (validator errors, or something the machine cannot build yet),
    /// in the user's language; null when it was not refused. A refused start leaves a running machine untouched.
    /// </summary>
    string? ConfigurationRefusal => null;
}
