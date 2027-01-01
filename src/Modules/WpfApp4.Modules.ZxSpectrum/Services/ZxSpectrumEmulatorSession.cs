using Microsoft.Extensions.Configuration;
using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.ZxSpectrum.Services;

/// <summary>
/// Snapshot of the ZX Spectrum cassette deck state.
/// </summary>
public readonly record struct ZxTapeState(bool HasTape, bool IsPlaying, string? TapeName, double ProgressPercent);

/// <summary>
/// Thread-safe host wrapper around <see cref="ZxMachine"/> managing lazy ROM discovery,
/// frame stepping across the Sinclair/Amstrad Spectrum, Pentagon 128 and Timex models, double-buffered BGRA frame publishing,
/// Beeper + AY-3-8912 audio streaming, .tap cassette deck, 8x5 keyboard matrix, and Kempston joystick.
/// </summary>
public sealed partial class ZxSpectrumEmulatorSession : IMediaHolder, IDisposable, IWavRecordingSession, IMachineDebugSession
{
    public const int FrameWidth = ZxUla.FrameWidth;
    public const int FrameHeight = ZxUla.FrameHeight;

    public static IReadOnlyList<ZxSpectrumModel> AvailableModels => ZxSpectrumModel.All;

    private readonly Lock _sync = new();
    private readonly Lock _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private BuiltMachine? _built;
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;

    public ZxSpectrumEmulatorSession(IConfiguration? configuration = null)
    {
        _allowLocalTargets = bool.TryParse(configuration?[AllowLocalTargetsKey], out bool allow) && allow;
        UpdateRomProbeStatus();
        MediaLocks.Register(this);
    }

    public ZxSpectrumModel SelectedModel { get; private set; } = AvailableModels[0];

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROMs";

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string? MountedDiskPath { get; private set; }

    public string? MountedTapePath { get; private set; }

    public ZxError? LastError { get; private set; }

    public bool IsInitialized
    {
        get
        {
            lock (_sync)
            {
                return _built is not null;
            }
        }
    }

    public int AudioSampleRate
    {
        get
        {
            lock (_sync)
            {
                if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IAudioStreamSource source)
                {
                    return source.SampleRate;
                }

                return ZxBus.SampleRateHz;
            }
        }
    }

    public bool EnsureInitialized()
    {
        lock (_sync)
        {
            return EnsureInitializedUnsafe();
        }
    }

    public void Reset()
    {
        ReleaseNetHold(); // before _sync: the net lock comes first
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _built!.Machine.Reset();
            TotalCycles = 0;
            PublishFrameUnsafe();
        }
    }

    public void Reconfigure(ZxSpectrumModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            FlushTrdBeforeResetUnsafe();
            SelectedModel = model;
            LastError = null;
            _built = null;
            Array.Clear(_floppyPaths);
            Array.Clear(_trdImages);
            Array.Clear(_trdVersions);
            MountedDiskPath = null;
            MountedTapePath = null;
            TotalCycles = 0;
            BreakpointHit = false;

            if (!EnsureInitializedUnsafe())
            {
                UpdateRomProbeStatus();
                return;
            }

            _built!.Machine.Reset();
            TotalCycles = 0;
            PublishFrameUnsafe();
        }
    }

    public bool StepAndPublishFrame()
    {
        if (_netCable)
        {
            lock (_sync)
            {
                if (!EnsureInitializedUnsafe())
                {
                    return false;
                }
            }

            return StepOnNet();
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                BreakpointHit = false;
                return false;
            }

            return StepAloneUnsafe();
        }
    }

    private bool StepAloneUnsafe()
    {
        BreakpointHit = false;
        if (_breakpoints.Count == 0)
        {
            RunResult result = _built!.Machine.Run(SelectedModel.FrameTStates, CancellationToken.None);
            TotalCycles = _built.Machine.TotalCpuCycles;
            PublishFrameUnsafe();
            return result.Reason == StopReason.BreakpointHit;
        }

        if (!TryGetBusAndCpuUnsafe(out _, out CpuZ80? cpu))
        {
            return false;
        }

        long frameCycles = 0;
        long frameBudget = SelectedModel.FrameTStates;
        while (frameCycles < frameBudget)
        {
            RunResult stepResult = _built!.Machine.Run(1, CancellationToken.None);
            if (stepResult.CyclesExecuted <= 0)
            {
                break;
            }

            frameCycles += stepResult.CyclesExecuted;
            if (_breakpoints.Contains((ushort)cpu!.ProgramCounter))
            {
                BreakpointHit = true;
                break;
            }
        }

        TotalCycles = _built!.Machine.TotalCpuCycles;
        PublishFrameUnsafe();
        return BreakpointHit;
    }

    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (!TryGetBusAndCpuUnsafe(out _, out CpuZ80? cpu))
            {
                return [];
            }

            return
            [
                new("AF", unchecked((uint)cpu!.GetRegister("AF")), 16),
                new("BC", unchecked((uint)cpu.GetRegister("BC")), 16),
                new("DE", unchecked((uint)cpu.GetRegister("DE")), 16),
                new("HL", unchecked((uint)cpu.GetRegister("HL")), 16),
                new("AF'", unchecked((uint)cpu.GetRegister("AF'")), 16),
                new("BC'", unchecked((uint)cpu.GetRegister("BC'")), 16),
                new("DE'", unchecked((uint)cpu.GetRegister("DE'")), 16),
                new("HL'", unchecked((uint)cpu.GetRegister("HL'")), 16),
                new("IX", unchecked((uint)cpu.GetRegister("IX")), 16),
                new("IY", unchecked((uint)cpu.GetRegister("IY")), 16),
                new("SP", unchecked((uint)cpu.GetRegister("SP")), 16),
                new("PC", unchecked((uint)cpu.GetRegister("PC")), 16),
                new("I", unchecked((uint)cpu.GetRegister("I")), 8),
                new("R", unchecked((uint)cpu.GetRegister("R")), 8),
                new("IFF1", unchecked((uint)cpu.GetRegister("IFF1")), 1),
                new("IFF2", unchecked((uint)cpu.GetRegister("IFF2")), 1),
                new("IM", unchecked((uint)cpu.GetRegister("IM")), 2)
            ];
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        if (length == 0)
        {
            return [];
        }

        lock (_sync)
        {
            if (!TryGetBusAndCpuUnsafe(out ZxBus? bus, out _))
            {
                return [];
            }

            byte[] buffer = new byte[length];
            for (int i = 0; i < length; i++)
            {
                buffer[i] = bus!.Read(unchecked((ushort)(address + i)));
            }

            return buffer;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        if (instructionCount == 0)
        {
            return string.Empty;
        }

        lock (_sync)
        {
            if (!TryGetBusAndCpuUnsafe(out ZxBus? bus, out _))
            {
                return string.Empty;
            }

            return DisassemblerZ80.Disassemble(addr => bus!.Read(addr), (ushort)address, instructionCount);
        }
    }

    public void StepInstruction()
    {
        if (_netCable)
        {
            lock (_sync)
            {
                BreakpointHit = false;
                if (!EnsureInitializedUnsafe())
                {
                    return;
                }
            }

            StepInstructionOnNet();
            return;
        }

        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            _ = _built!.Machine.Run(1, CancellationToken.None);
            TotalCycles = _built.Machine.TotalCpuCycles;
            PublishFrameUnsafe();
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            if (_breakpoints.Add((ushort)address))
            {
                return true;
            }

            _ = _breakpoints.Remove((ushort)address);
            return false;
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
            BreakpointHit = false;
        }
    }

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            if (_breakpoints.Count == 0)
            {
                return [];
            }

            uint[] sorted = [.. _breakpoints];
            Array.Sort(sorted);
            return sorted;
        }
    }

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public bool TryCopyLatestFrameForCapture(out uint[] pixels, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_frontWidth <= 0 || _frontHeight <= 0 || _frontBuffer.Length < _frontWidth * _frontHeight)
            {
                pixels = [];
                width = 0;
                height = 0;
                return false;
            }

            int pixelCount = _frontWidth * _frontHeight;
            pixels = new uint[pixelCount];
            Array.Copy(_frontBuffer, pixels, pixelCount);
            width = _frontWidth;
            height = _frontHeight;
            return true;
        }
    }

    public bool TryCopyPublishedFrame(ref long lastVersion, ref uint[] destination, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_publishedFrameVersion == lastVersion || _frontWidth <= 0 || _frontHeight <= 0)
            {
                width = _frontWidth;
                height = _frontHeight;
                return false;
            }

            int pixelCount = _frontWidth * _frontHeight;
            if (destination.Length != pixelCount)
            {
                destination = new uint[pixelCount];
            }

            Array.Copy(_frontBuffer, destination, pixelCount);
            width = _frontWidth;
            height = _frontHeight;
            lastVersion = _publishedFrameVersion;
            return true;
        }
    }

    public int ReadAudioSamples(Span<short> destination)
    {
        IAudioStreamSource? source;
        lock (_sync)
        {
            source = _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev)
                ? dev as IAudioStreamSource
                : null;
        }

        if (source is null)
        {
            destination.Clear();
            return 0;
        }

        int read = source.ReadSamples(destination);
        if (read > 0 && _wavRecorder.IsRecording)
        {
            _wavRecorder.WriteSamples(destination[..read]);
        }

        return read;
    }

    /// <summary>ponytail: one drive until the UI handles the whole chain of eight.</summary>
    public const int MicrodriveCount = 1;

    private static readonly string[] Interface1RomFiles = ["if1-2.rom", "if1-1.rom"];
    private ZxInterface1? _interface1;
    private byte[]? _interface1Rom;
    private bool _interface1RomProbed;
    private bool _isInterface1Attached;
    private readonly string?[] _floppyPaths = new string?[2];
    private readonly ZxTrdImage?[] _trdImages = new ZxTrdImage?[2];
    private readonly MediaFileVersion?[] _trdVersions = new MediaFileVersion?[2];
    private readonly string?[] _microdrivePaths = new string?[MicrodriveCount];
    private readonly MediaFileVersion?[] _microdriveVersions = new MediaFileVersion?[MicrodriveCount];

    /// <summary>The interface with its drives, once it has been plugged in; kept while unplugged.</summary>
    public ZxInterface1? Interface1
    {
        get
        {
            lock (_sync)
            {
                return _interface1;
            }
        }
    }

    public bool HasInterface1Rom
    {
        get
        {
            lock (_sync)
            {
                return ProbeInterface1RomUnsafe() is not null;
            }
        }
    }

    /// <summary>Whether Interface 1 fits the model (16K, 48K and 128K; the +2A/+3 cannot use it, the +2 is unverified).</summary>
    public bool ModelSupportsInterface1 => SelectedModel.Id is "zx16" or "zx48" or "zxplus" or "zx128";

    /// <summary>Replaces the ROM read from roms/zxspectrum; null means no ROM. For tests.</summary>
    public void SetInterface1Rom(byte[]? rom)
    {
        lock (_sync)
        {
            _interface1Rom = rom;
            _interface1RomProbed = true;
            _interface1 = null;
            ApplyInterface1Unsafe();
        }
    }

    public bool IsInterface1Attached
    {
        get
        {
            lock (_sync)
            {
                return _isInterface1Attached;
            }
        }

        set
        {
            lock (_sync)
            {
                _isInterface1Attached = value;
                ApplySpectranetUnsafe(); // the two cards page memory the same way: Interface 1 wins
                ApplyInterface1Unsafe();
            }
        }
    }

    public IReadOnlyList<EmulatorMicrodrive> GetMicrodrives()
    {
        lock (_sync)
        {
            if (!IsInterface1ActiveUnsafe() || _interface1 is null)
            {
                return [];
            }

            return
            [
                .. Enumerable.Range(0, MicrodriveCount).Select(i => new EmulatorMicrodrive(
                    i, Path.GetFileName(_microdrivePaths[i]), _interface1.GetCartridge(i)?.SectorCount ?? 0, _interface1.IsMotorOn(i),
                    _interface1.GetCartridge(i)?.IsWriteProtected ?? false, _interface1.GetCartridge(i)?.IsModified ?? false))
            ];
        }
    }

    public bool InsertMicrodriveCartridge(int index, string filePath, out ZxError? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!TryCheckDrive(index, out error))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            ZxMdrCartridge cartridge;
            try
            {
                string fullPath = Path.GetFullPath(filePath);
                // A cartridge counts as writable even while protected: the tab can be put back in the drive.
                if (MediaLocks.IsTaken(this, MicrodriveSlot(index), fullPath, writable: true))
                {
                    error = new ZxError("Zx_ErrorMdrInUse", Path.GetFileName(fullPath));
                    return false;
                }

                // Before reading: the cartridge now in this drive may be this very file.
                if (!TryFlushUnsafe(index, out error))
                {
                    return false;
                }

                if (new FileInfo(fullPath).Length > (ZxMdrCartridge.MaxSectors * ZxMdrCartridge.SectorLength) + 1)
                {
                    throw new InvalidDataException("Not a .mdr image: the file is larger than a full cartridge.");
                }

                cartridge = ZxMdrCartridge.Parse(File.ReadAllBytes(fullPath));
                if (new FileInfo(fullPath).IsReadOnly)
                {
                    // A read-only file behaves like a cartridge with its write-protect tab broken off.
                    cartridge.IsWriteProtected = true;
                    cartridge.MarkSaved();
                }

                _interface1!.Insert(index, cartridge);
                _microdrivePaths[index] = fullPath;
                _microdriveVersions[index] = MediaFileVersion.Of(fullPath);
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                error = ZxError.From(ex, filePath, "Zx_ErrorBadMdr");
                return false;
            }
        }

        return true;
    }

    private static string MicrodriveSlot(int index) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"microdrive-{index}");

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media =
                [
                    .. Enumerable.Range(0, MicrodriveCount)
                        // The cartridge stays in its drive while the interface is unplugged.
                        .Where(i => _microdrivePaths[i] is not null && _interface1?.GetCartridge(i) is not null)
                        .Select(i => new MediaUse(MicrodriveSlot(i), _microdrivePaths[i]!, Writable: true))
                ];
                for (int i = 0; i < _floppyPaths.Length; i++)
                {
                    if (_floppyPaths[i] is { } disk)
                    {
                        media.Add(new MediaUse($"disk-{i}", disk, Writable: _trdImages[i]?.IsWritable == true));
                    }
                }

                // A tape loaded from bytes has a name only, not a file.
                if (MountedTapePath is { } tape && Path.IsPathFullyQualified(tape))
                {
                    media.Add(new MediaUse("tape", tape, Writable: false));
                }

                return media;
            }
        }
    }

    public bool CreateMicrodriveCartridge(int index, string filePath, out ZxError? error)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        if (!TryCheckDrive(index, out error))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (!TryFlushUnsafe(index, out error))
            {
                return false;
            }

            ZxMdrCartridge blank = ZxMdrCartridge.CreateBlank();
            try
            {
                if (File.Exists(filePath))
                {
                    error = new ZxError("Zx_ErrorMdrExists", Path.GetFileName(filePath));
                    return false;
                }

                // Its file may have been deleted while the cartridge stayed in a drive.
                if (MediaLocks.IsTaken(this, MicrodriveSlot(index), filePath, writable: true))
                {
                    error = new ZxError("Zx_ErrorMdrInUse", Path.GetFileName(filePath));
                    return false;
                }

                WriteImageAtomically(filePath, blank.ToImage(), overwrite: false);
            }
            catch (Exception ex) when (IsFileError(ex))
            {
                error = ZxError.From(ex, filePath, "Zx_ErrorFileIo");
                return false;
            }

            _interface1!.Insert(index, blank);
            _microdrivePaths[index] = Path.GetFullPath(filePath);
            _microdriveVersions[index] = MediaFileVersion.Of(_microdrivePaths[index]!);
        }

        return true;
    }

    public bool SaveMicrodriveCartridge(int index, out ZxError? error)
    {
        if (!TryCheckDrive(index, out error))
        {
            return false;
        }

        lock (_sync)
        {
            if (_interface1!.GetCartridge(index) is null)
            {
                error = new ZxError("Zx_ErrorMdrEmpty");
                return false;
            }

            return TryFlushUnsafe(index, out error);
        }
    }

    public bool SetMicrodriveWriteProtection(int index, bool writeProtected, out ZxError? error)
    {
        if (!TryCheckDrive(index, out error))
        {
            return false;
        }

        lock (_sync)
        {
            if (_interface1!.GetCartridge(index) is not { } cartridge)
            {
                error = new ZxError("Zx_ErrorMdrEmpty");
                return false;
            }

            if (!writeProtected && _microdrivePaths[index] is { } path && File.Exists(path) && new FileInfo(path).IsReadOnly)
            {
                error = new ZxError("Zx_ErrorMdrReadOnlyFile");
                return false;
            }

            cartridge.IsWriteProtected = writeProtected;
            return true;
        }
    }

    /// <summary>Cheap check for the UI while the emulation writes to tape.</summary>
    public bool HasUnsavedMicrodriveData
    {
        get
        {
            lock (_sync)
            {
                return _interface1?.GetCartridge(0)?.IsModified == true;
            }
        }
    }

    /// <summary>Writes every changed cartridge to its file; false (with the reason) if one could not be saved.</summary>
    public bool FlushMicrodrives(out ZxError? error)
    {
        lock (_sync)
        {
            return TryFlushAllUnsafe(out error);
        }
    }

    private bool TryFlushAllUnsafe(out ZxError? error)
    {
        error = null;
        for (int i = 0; i < MicrodriveCount; i++)
        {
            if (!TryFlushUnsafe(i, out ZxError? failure))
            {
                error = failure;
            }
        }

        return error is null;
    }

    private bool TryFlushUnsafe(int index, out ZxError? error)
    {
        error = null;
        if (_interface1?.GetCartridge(index) is not { IsModified: true } cartridge || _microdrivePaths[index] is not { } path)
        {
            return true;
        }

        try
        {
            MediaFileVersion version = _microdriveVersions[index]!;
            string target = version.PathToWrite(path);
            WriteImageAtomically(target, cartridge.ToImage(), overwrite: true);
            version.Wrote(path, target);
            _microdrivePaths[index] = target;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            error = new ZxError("Zx_ErrorMdrNotSaved", Path.GetFileName(path), ZxError.From(ex, path, "Zx_ErrorFileIo"))
            {
                Detail = ex.Message,
            };
            LastError = error;
            return false;
        }

        cartridge.MarkSaved();
        return true;
    }

    private static bool IsFileError(Exception ex) =>
        ex is IOException or UnauthorizedAccessException or ArgumentException or NotSupportedException;

    // The new image is written next to the target and then swapped in, so a failure never leaves half a cartridge.
    private static void WriteImageAtomically(string path, byte[] image, bool overwrite)
    {
        string temporary = $"{path}.{Guid.NewGuid():N}.tmp";
        try
        {
            File.WriteAllBytes(temporary, image);
            if (overwrite && File.Exists(path))
            {
                File.Replace(temporary, path, destinationBackupFileName: null);
            }
            else
            {
                File.Move(temporary, path);
            }
        }
        finally
        {
            if (File.Exists(temporary))
            {
                File.Delete(temporary);
            }
        }
    }

    // Two machines can hold a cartridge of the same name and close in the same second; neither copy may be lost.
    internal static string FreeRecoveryPath(string folder, string fileName, DateTime time)
    {
        string stamp = time.ToString("yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture);
        string path = Path.Combine(folder, $"{stamp}-{fileName}");
        for (int number = 2; File.Exists(path); number++)
        {
            path = Path.Combine(folder, string.Create(System.Globalization.CultureInfo.InvariantCulture, $"{stamp}-{number}-{fileName}"));
        }

        return path;
    }

    // Last chance on shutdown: if a cartridge cannot be saved to its own file, keep a copy elsewhere.
    private void SaveMicrodrivesBeforeExit()
    {
        lock (_sync)
        {
            for (int i = 0; i < MicrodriveCount; i++)
            {
                if (TryFlushUnsafe(i, out _) || _interface1?.GetCartridge(i) is not { } cartridge)
                {
                    continue;
                }

                try
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "recovery");
                    _ = Directory.CreateDirectory(folder);
                    string copy = FreeRecoveryPath(folder, Path.GetFileName(_microdrivePaths[i])!, DateTime.Now);
                    WriteImageAtomically(copy, cartridge.ToImage(), overwrite: false);
                    cartridge.MarkSaved();
                }
                catch (Exception ex) when (IsFileError(ex))
                {
                    LastError = ZxError.From(ex, _microdrivePaths[i], "Zx_ErrorFileIo");
                }
            }
        }
    }

    public bool EjectMicrodriveCartridge(int index, out ZxError? error)
    {
        if (!TryCheckDrive(index, out error))
        {
            return false;
        }

        lock (_sync)
        {
            if (_interface1!.GetCartridge(index) is null)
            {
                error = new ZxError("Zx_ErrorMdrEmpty");
                return false;
            }

            if (!TryFlushUnsafe(index, out error))
            {
                return false;
            }

            _interface1.Eject(index);
            _microdrivePaths[index] = null;
        }

        return true;
    }

    private bool TryCheckDrive(int index, out ZxError? error)
    {
        lock (_sync)
        {
            error = !IsInterface1ActiveUnsafe() || _interface1 is null ? new ZxError("Zx_ErrorIf1NotAttached")
                : index is < 0 or >= MicrodriveCount ? new ZxError("Zx_ErrorMdrIndex", MicrodriveCount - 1)
                : null;
            return error is null;
        }
    }

    private bool IsInterface1ActiveUnsafe() => _isInterface1Attached && ModelSupportsInterface1;

    private byte[]? ProbeInterface1RomUnsafe()
    {
        if (!_interface1RomProbed)
        {
            _interface1RomProbed = true;
            foreach (string fileName in Interface1RomFiles)
            {
                string? path = FindRomFile("zxspectrum", fileName);
                if (path is not null && IsValidRomFile(path, ZxInterface1.RomLength))
                {
                    _interface1Rom = File.ReadAllBytes(path);
                    break;
                }
            }
        }

        return _interface1Rom;
    }

    private void ApplyInterface1Unsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not ZxBus bus)
        {
            if (IsInterface1ActiveUnsafe() && _interface1 is null && ProbeInterface1RomUnsafe() is { } early)
            {
                _interface1 = new ZxInterface1(early);
            }

            return;
        }

        if (IsInterface1ActiveUnsafe() && ProbeInterface1RomUnsafe() is { } rom)
        {
            // The same instance is plugged back into rebuilt machines, so cartridges stay in the drives.
            _interface1 ??= new ZxInterface1(rom);
            bus.Interface1 = _interface1;
        }
        else
        {
            // Unplugged (or a model that cannot use it): the cartridges stay in the drives, but save them now.
            _ = TryFlushAllUnsafe(out _);
            bus.Interface1 = null;
        }
    }

    // Legacy snapshots cannot represent the Interface 1 shadow ROM.
    private static void ThrowIfInterfaceRomPaged(ZxBus bus, bool legacy = false)
    {
        if (bus.BetaDisk is { IsPaged: true })
        {
            throw new ZxException(new ZxError("Zx_ErrorStateTrdosPaged"));
        }

        if (legacy && bus.Interface1 is { IsRomPaged: true })
            throw new ZxException(new ZxError("Zx_ErrorStateIf1Paged"));

    }

    private bool _isMelodikAttached;

    /// <summary>Melodik preference; only takes effect on models without a built-in AY.</summary>
    public bool IsMelodikAttached
    {
        get
        {
            lock (_sync)
            {
                return _isMelodikAttached;
            }
        }

        set
        {
            lock (_sync)
            {
                _isMelodikAttached = value;
                if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is ZxBus bus)
                {
                    bus.IsMelodikAttached = value;
                }
            }
        }
    }

    private bool _isKempstonAttached = true;

    /// <summary>Kempston interface presence; survives model changes and machine rebuilds.</summary>
    public bool IsKempstonAttached
    {
        get
        {
            lock (_sync)
            {
                return _isKempstonAttached;
            }
        }

        set
        {
            lock (_sync)
            {
                _isKempstonAttached = value;
                if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is ZxBus bus)
                {
                    bus.IsKempstonAttached = value;
                }
            }
        }
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        int maxPort = SelectedModel.HasTimexJoysticks ? 2 : 1;
        if (port < 1 || port > maxPort)
        {
            return;
        }

        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is ZxBus bus && port <= bus.JoystickPorts)
            {
                bus.SetJoystick(port, buttons);
            }
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        int maxPort = SelectedModel.HasTimexJoysticks ? 2 : 1;
        if (port < 1 || port > maxPort)
        {
            return JoystickButtons.None;
        }

        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is ZxBus bus && port <= bus.JoystickPorts
                ? bus.GetJoystick(port)
                : JoystickButtons.None;
        }
    }

    public bool InsertDisk(string filePath, int driveIndex = 0)
    {
        if (string.IsNullOrWhiteSpace(filePath) || driveIndex is < 0 or > 1)
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!SelectedModel.HasFloppyDrive || !EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("bus", out IDevice? dev) || dev is not ZxBus bus)
            {
                return false;
            }

            if (SelectedModel.HasBetaDisk ? bus.BetaDisk is null : bus.Fdc is null)
            {
                LastError = SelectedModel.HasBetaDisk ? new ZxError("Zx_ErrorMissingRom", "trdos.rom") : null;
                return false;
            }

            try
            {
                bool scl = string.Equals(Path.GetExtension(filePath), ".scl", StringComparison.OrdinalIgnoreCase);
                bool writable = bus.BetaDisk is not null && !new FileInfo(filePath).IsReadOnly;
                MediaLocks.Claim(this, $"disk-{driveIndex}", filePath, writable);
                if (!TryFlushTrdUnsafe(driveIndex)) return false;
                byte[] bytes = File.ReadAllBytes(filePath);
                ZxTrdImage? trd = bus.BetaDisk is not null ? scl ? ZxSclImage.Load(bytes, writable) : ZxTrdImage.Load(bytes, writable) : null;
                MediaFileVersion? version = writable ? MediaFileVersion.Of(filePath) : null;
                if (bus.BetaDisk is { } beta)
                {
                    beta.Insert(driveIndex, trd);
                }
                else
                {
                    bus.Fdc!.QueueDisk(driveIndex, DskImage.Load(bytes, writable: false));
                }

                _floppyPaths[driveIndex] = filePath;
                _trdImages[driveIndex] = trd;
                _trdVersions[driveIndex] = version;
                if (driveIndex == 0)
                {
                    MountedDiskPath = filePath;
                }

                return true;
            }
            catch (MediaInUseException)
            {
                LastError = new ZxError(MediaInUseException.MessageKey, Path.GetFileName(filePath));
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ZxError.From(ex, filePath, SelectedModel.HasBetaDisk ? "Zx_ErrorBadTrd" : "Zx_ErrorBadDsk");
                return false;
            }
        }
    }

    public bool EjectDisk(int driveIndex = 0)
    {
        if (driveIndex is < 0 or > 1)
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!SelectedModel.HasFloppyDrive || !EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("bus", out IDevice? dev) || dev is not ZxBus bus || (bus.Fdc is null && bus.BetaDisk is null))
            {
                return false;
            }

            if (!TryFlushTrdUnsafe(driveIndex)) return false;
            bus.Fdc?.QueueDisk(driveIndex, null);
            bus.BetaDisk?.Insert(driveIndex, null);
            _floppyPaths[driveIndex] = null;
            _trdImages[driveIndex] = null;
            _trdVersions[driveIndex] = null;
            if (driveIndex == 0)
            {
                MountedDiskPath = null;
            }

            return true;
        }
    }

    private bool TryFlushTrdUnsafe(int drive)
    {
        if (_trdImages[drive] is not { IsModified: true } image || _floppyPaths[drive] is not { } path) return true;
        try
        {
            MediaFileVersion version = _trdVersions[drive]!;
            string target = version.PathToWrite(path);
            WriteImageAtomically(target, SerializeTrDosImage(path, image), overwrite: true);
            version.Wrote(path, target);
            _floppyPaths[drive] = target;
            if (drive == 0) MountedDiskPath = target;
            image.MarkSaved();
            return true;
        }
        catch (Exception ex) when (IsFileError(ex))
        {
            LastError = ZxError.From(ex, path, "Zx_ErrorFileIo");
            return false;
        }
    }

    private static byte[] SerializeTrDosImage(string path, ZxTrdImage image) =>
        string.Equals(Path.GetExtension(path), ".scl", StringComparison.OrdinalIgnoreCase) ? ZxSclImage.Save(image) : image.ToImage();

    private void FlushTrdBeforeResetUnsafe()
    {
        for (int i = 0; i < _trdImages.Length; i++)
            if (!TryFlushTrdUnsafe(i)) throw new ZxException(LastError!);
    }

    private void SaveTrdBeforeExit()
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            for (int i = 0; i < _trdImages.Length; i++)
            {
                if (TryFlushTrdUnsafe(i) || _trdImages[i] is not { } image) continue;
                try
                {
                    string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WpfApp4", "recovery");
                    _ = Directory.CreateDirectory(folder);
                    string path = _floppyPaths[i]!;
                    WriteImageAtomically(FreeRecoveryPath(folder, Path.GetFileName(path), DateTime.Now), SerializeTrDosImage(path, image), overwrite: false);
                    image.MarkSaved();
                }
                catch (Exception ex) when (IsFileError(ex))
                {
                    LastError = ZxError.From(ex, _floppyPaths[i], "Zx_ErrorFileIo");
                }
            }
        }
    }

    public ZxSaveState CaptureSaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out ZxBus? bus, out CpuZ80? cpu))
            {
                throw new ZxException(new ZxError("Zx_ErrorNotInitialized"));
            }

            RefuseStateWithSpectranetUnsafe();
            ThrowIfInterfaceRomPaged(bus!);
            return ZxSaveState.Capture(bus!, cpu!, TotalCycles) with
            {
                MicrodrivePaths = bus!.Interface1 is null ? null : (string?[])_microdrivePaths.Clone()
            };
        }
    }

    public void RestoreSaveState(ZxSaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            RefuseStateWithSpectranetUnsafe();
            LastError = null;
            ZxSpectrumModel? targetModel = ZxSpectrumModel.FindById(state.ModelId)
                ?? throw new ZxException(new ZxError("Zx_ErrorUnknownModel", state.ModelId));
            SwitchModelIfNeededUnsafe(targetModel);

            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out ZxBus? bus, out CpuZ80? cpu))
            {
                throw new ZxException(new ZxError("Zx_ErrorMissingRom", SelectedModel.RomFileName));
            }

            bus!.ResetPeripheralPaging();
            if (state.Interface1 is { } interfaceState)
            {
                if (!ModelSupportsInterface1 || ProbeInterface1RomUnsafe() is null)
                    throw new ZxException(new ZxError("Zx_ErrorMissingRom", "if1-2.rom"));
                string?[] paths = state.MicrodrivePaths ?? new string?[MicrodriveCount];
                if (paths.Length != MicrodriveCount || interfaceState.Drives.Length != ZxInterface1.DriveCount)
                    throw new InvalidDataException("Invalid Microdrive paths.");
                for (int i = 0; i < paths.Length; i++)
                    if (paths[i] is { } path && interfaceState.Drives[i].Cartridge is not null)
                        MediaLocks.Claim(this, MicrodriveSlot(i), path, writable: true);
                if (!TryFlushAllUnsafe(out ZxError? error)) throw new ZxException(error!);
                _isInterface1Attached = true;
                ApplySpectranetUnsafe();
                ApplyInterface1Unsafe();
                state.Restore(bus!, cpu!);
                for (int i = 0; i < paths.Length; i++)
                {
                    _microdrivePaths[i] = interfaceState.Drives[i].Cartridge is null ? null : paths[i];
                    _microdriveVersions[i] = _microdrivePaths[i] is { } path && File.Exists(path)
                        && File.ReadAllBytes(path).AsSpan().SequenceEqual(_interface1!.GetCartridge(i)!.ToImage())
                        ? MediaFileVersion.Of(path) : MediaFileVersion.Unseen();
                    if (_microdrivePaths[i] is not null) _interface1!.GetCartridge(i)!.MarkModified();
                }
            }
            else state.Restore(bus!, cpu!);
            TotalCycles = state.TotalCycles;
            BreakpointHit = false;
            PublishFrameUnsafe();
        }
    }

    public byte[] SaveStateToBytes(string filePath)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        string ext = Path.GetExtension(filePath);

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out ZxBus? bus, out CpuZ80? cpu))
            {
                throw new ZxException(new ZxError("Zx_ErrorNotInitialized"));
            }

            RefuseStateWithSpectranetUnsafe();
            if (string.Equals(ext, ".sna", StringComparison.OrdinalIgnoreCase))
            {
                ThrowIfInterfaceRomPaged(bus!, legacy: true);
                return ZxSaveState.SaveSna(bus!, cpu!);
            }

            return CaptureSaveState().Serialize();
        }
    }

    public void LoadStateFromBytes(string filePath, byte[] data)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(filePath);
        ArgumentNullException.ThrowIfNull(data);

        string ext = Path.GetExtension(filePath);
        if (string.Equals(ext, ".zxstate", StringComparison.OrdinalIgnoreCase))
        {
            ZxSaveState state = ZxSaveState.Deserialize(data);
            RestoreSaveState(state);
            return;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            RefuseStateWithSpectranetUnsafe();
            LastError = null;
            if (string.Equals(ext, ".sna", StringComparison.OrdinalIgnoreCase))
            {
                ZxSpectrumModel requiredModel = ZxSaveState.DetectSnaRequiredModel(data);
                // A 48K program does not fit in a 16K machine.
                // Nor does it run on the TS2068, whose ROM is not a Spectrum ROM.
                if (SelectedModel.HasTimexJoysticks || requiredModel.Has128Paging != SelectedModel.Has128Paging || SelectedModel.RamBankCount < requiredModel.RamBankCount)
                {
                    SwitchModelIfNeededUnsafe(requiredModel);
                }

                if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out ZxBus? bus, out CpuZ80? cpu))
                {
                    throw new ZxException(new ZxError("Zx_ErrorMissingRom", SelectedModel.RomFileName));
                }

                ZxSaveState.LoadSna(data, bus!, cpu!);
                bus!.ResetPeripheralPaging();
                TotalCycles = 0;
                BreakpointHit = false;
                PublishFrameUnsafe();
                return;
            }

            if (string.Equals(ext, ".z80", StringComparison.OrdinalIgnoreCase))
            {
                ZxSpectrumModel requiredModel = ZxSaveState.DetectZ80RequiredModel(data);
                bool needsSwitch = requiredModel.HasPlus3SpecialPaging
                    ? !SelectedModel.HasPlus3SpecialPaging
                    : requiredModel.Has128Paging
                        ? !SelectedModel.Has128Paging
                        : SelectedModel.Has128Paging || SelectedModel.RamBankCount < requiredModel.RamBankCount;
                if (needsSwitch || SelectedModel.HasTimexJoysticks)
                {
                    SwitchModelIfNeededUnsafe(requiredModel);
                }

                if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out ZxBus? bus, out CpuZ80? cpu))
                {
                    throw new ZxException(new ZxError("Zx_ErrorMissingRom", SelectedModel.RomFileName));
                }

                ZxSaveState.LoadZ80(data, bus!, cpu!);
                bus!.ResetPeripheralPaging();
                TotalCycles = 0;
                BreakpointHit = false;
                PublishFrameUnsafe();
                return;
            }

            throw new ZxException(new ZxError("Zx_ErrorSnapshotType", ext));
        }
    }

    public bool LoadTape(string path)
    {
        if (string.IsNullOrWhiteSpace(path))
        {
            return false;
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, "tape", path, writable: false);
                byte[] data = File.ReadAllBytes(path);
                tape.Load(Path.GetFileName(path), data);
                MountedTapePath = path;
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = new ZxError(MediaInUseException.MessageKey, Path.GetFileName(path));
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ZxError.From(ex, path, "Zx_ErrorBadTape");
                return false;
            }
        }
    }

    public bool LoadTapeBytes(string name, ReadOnlySpan<byte> data)
    {
        if (string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            try
            {
                tape.Load(name, data);
                MountedTapePath = name;
                return true;
            }
            catch (Exception ex) when (ex is InvalidDataException or ArgumentException)
            {
                LastError = ZxError.From(ex, name, "Zx_ErrorBadTape");
                return false;
            }
        }
    }

    public bool TapePlay()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape || !tape.HasTape)
            {
                return false;
            }

            tape.Play();
            return true;
        }
    }

    public bool TapeStop()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            tape.Stop();
            return true;
        }
    }

    public bool TapeRewind()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape || !tape.HasTape)
            {
                return false;
            }

            tape.Rewind();
            return true;
        }
    }

    public bool TapeEject()
    {
        lock (_sync)
        {
            LastError = null;
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return false;
            }

            tape.Eject();
            MountedTapePath = null;
            return true;
        }
    }

    public ZxTapeState GetTapeState()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("tape", out IDevice? dev) || dev is not ZxTapeDeck tape)
            {
                return default;
            }

            return new ZxTapeState(tape.HasTape, tape.IsPlaying, tape.TapeName, tape.ProgressPercent);
        }
    }

    public void TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is ZxKeyboard keyboard)
            {
                keyboard.TypeAscii(text);
            }
        }
    }

    public void SetKey(int row, int col, bool pressed)
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                return;
            }

            if (_built!.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is ZxKeyboard keyboard)
            {
                keyboard.SetKey(row, col, pressed);
            }
        }
    }

    public static string ReadScreenText() => string.Empty;

    private bool TryGetBusAndCpuUnsafe(out ZxBus? bus, out CpuZ80? cpu)
    {
        if (_built is not null
            && _built.Devices.TryGetValue("bus", out IDevice? dev)
            && dev is ZxBus zxBus
            && _built.Machine.Cpu is CpuZ80 z80)
        {
            bus = zxBus;
            cpu = z80;
            return true;
        }

        bus = null;
        cpu = null;
        return false;
    }

    private void SwitchModelIfNeededUnsafe(ZxSpectrumModel targetModel)
    {
        if (Equals(SelectedModel, targetModel))
        {
            return;
        }

        FlushTrdBeforeResetUnsafe();
        SelectedModel = targetModel;
        _built = null;
        Array.Clear(_floppyPaths);
        Array.Clear(_trdImages);
        Array.Clear(_trdVersions);
        MountedDiskPath = null;
        MountedTapePath = null;
        TotalCycles = 0;
        UpdateRomProbeStatus();
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        byte[]? romBytes = TryReadModelRom(SelectedModel);
        if (romBytes is null)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

        _built = ZxMachine.Create(SelectedModel, romBytes, SelectedModel.HasBetaDisk ? TryReadTrdosRom() : null);
        if (_built.Devices.TryGetValue("bus", out IDevice? builtDevice) && builtDevice is ZxBus builtBus)
        {
            builtBus.IsKempstonAttached = _isKempstonAttached;
            builtBus.IsMelodikAttached = _isMelodikAttached;
        }

        ApplyInterface1Unsafe();
        ApplySpectranetUnsafe();
        ApplyZxPrinterUnsafe();

        HasValidRoms = true;
        RomSourceDescription = SelectedModel.RomFileName;
        TotalCycles = 0;
        return true;
    }

    private void UpdateRomProbeStatus()
    {
        string? romPath = FindRomFile("zxspectrum", SelectedModel.RomFileName);
        if (IsValidRomFile(romPath, SelectedModel.RomSizeBytes))
        {
            HasValidRoms = true;
            RomSourceDescription = SelectedModel.RomFileName;
            return;
        }

        HasValidRoms = false;
        RomSourceDescription = "Missing ROMs";
    }

    private static byte[]? TryReadModelRom(ZxSpectrumModel model)
    {
        string? path = FindRomFile("zxspectrum", model.RomFileName);
        if (!IsValidRomFile(path, model.RomSizeBytes))
        {
            return null;
        }

        try
        {
            byte[] data = File.ReadAllBytes(path!);
            return data.Length == model.RomSizeBytes ? data : null;
        }
        catch (IOException)
        {
            return null;
        }
    }

    private static byte[]? TryReadTrdosRom()
    {
        string? path = FindRomFile("zxspectrum", "trdos.rom");
        return IsValidRomFile(path, ZxBetaDisk.RomLength) ? File.ReadAllBytes(path!) : null;
    }

    private static bool IsValidRomFile(string? path, int expectedSize)
    {
        if (string.IsNullOrEmpty(path) || !File.Exists(path))
        {
            return false;
        }

        return new FileInfo(path).Length == expectedSize;
    }

    private void PublishFrameUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not ZxBus bus)
        {
            return;
        }

        (int width, int height) = bus.FrameSize;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int pixelCount = width * height;
        if (_backBuffer.Length != pixelCount)
        {
            _backBuffer = new uint[pixelCount];
        }

        _ = bus.CopyFrameTo(_backBuffer);

        lock (_frameSwapLock)
        {
            (_frontBuffer, _backBuffer) = (_backBuffer, _frontBuffer);
            _frontWidth = width;
            _frontHeight = height;
            _publishedFrameVersion++;
        }
    }

    internal static string? FindRomFile(string subFolder, string fileName)
    {
        string? dir = AppContext.BaseDirectory;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "roms", subFolder, fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }

            dir = Directory.GetParent(dir)?.FullName;
        }

        return null;
    }

    public void Dispose()
    {
        _ = SetNetCableAttached(false);
        SaveTrdBeforeExit();
        SaveMicrodrivesBeforeExit();
        MediaLocks.Unregister(this);
        _spectranet?.Dispose();

        _wavRecorder.Dispose();
    }
}
