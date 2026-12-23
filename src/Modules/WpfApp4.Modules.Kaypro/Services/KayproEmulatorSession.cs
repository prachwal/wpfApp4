using WpfApp4.Emu.Devices.Console;
using System.IO;
using Microsoft.Extensions.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Kaypro;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Kaypro.Services;

/// <summary>
/// Thread-safe host wrapper around <see cref="KayproMachine"/> managing lazy ROM/font discovery,
/// 60 Hz frame stepping across Kaypro II / 4 profiles, double-buffered BGRA32 CRT rendering,
/// 1-bit bell PCM streaming, dual 5.25" CP/M floppy drives (A:/B:), and serial ASCII keyboard input.
/// </summary>
public sealed partial class KayproEmulatorSession : IMediaHolder, IDisposable, IWavRecordingSession, IMachineDebugSession, IEmulatorPrinterNotifications
{
    public const int FrameWidth = KayproVideo.FrameWidth;
    public const int FrameHeight = KayproVideo.FrameHeight;

    public static IReadOnlyList<KayproProfile> AvailableProfiles => KayproProfile.All;

    private readonly Lock _sync = new();
    private readonly Func<string, string?> _findRom;
    private readonly Lock _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly byte[] _fontBytes;
    private readonly string?[] _mountedDiskPaths = new string?[2];
    private BuiltMachine? _built;
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;

    public KayproEmulatorSession() : this(null)
    {
    }

    public KayproEmulatorSession(IConfiguration? configuration)
    {
        static string? FindLocal(string file) => FindRomFile("kaypro", file) ?? FindRomFile("kaypro-ii", file);
        _findRom = configuration is null ? FindLocal : ConfiguredRomPaths.CreateFinder(configuration,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
            {
                ["kaypro-81-149c.bin"] = "KayproRomPath", ["kaypro-81-232.bin"] = "KayproRomPath"
            }, FindLocal, "kaypro", "kaypro-ii");
        if (bool.TryParse(configuration?["Emulation:Kaypro4Model"], out bool kaypro4) && kaypro4)
            SelectedProfile = KayproProfile.Kaypro4Rom;
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinterFromHost);
        _printerHost.Changed += OnPrinterHostChanged;
        _printerHost.SetPrinter("fx80");
        _fontBytes = KayproFont.LoadFontOrFallback(out string fontDesc, out bool externalFont);
        FontSourceDescription = fontDesc;
        HasExternalFont = externalFont;
        UpdateRomProbeStatus();
    }

    public KayproProfile SelectedProfile { get; private set; } = AvailableProfiles[0];

    public bool HasValidRoms { get; private set; } = true;

    public string RomSourceDescription { get; private set; } = "Built-in Boot ROM";

    public string FontSourceDescription { get; }

    public bool HasExternalFont { get; }

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string? MountedDiskPathA => _mountedDiskPaths[0];

    public string? MountedDiskPathB => _mountedDiskPaths[1];

    public string? MountedDiskPath => _mountedDiskPaths[0] ?? _mountedDiskPaths[1];

    public string? LastError { get; private set; }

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

                return 44_100;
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

    public void Reconfigure(KayproProfile profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        lock (_sync)
        {
            SelectedProfile = profile;
            LastError = null;
            _built = null;
            _mountedDiskPaths[0] = null;
            _mountedDiskPaths[1] = null;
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

    public IReadOnlyList<string> MissingRoms(string profileId)
    {
        var profile = AvailableProfiles.FirstOrDefault(item => item.Id == profileId);
        if (profile is null) return [];
        var set = KayproConfigurations.RomSetFor(KayproConfigurations.For(profile));
        if (set.Files.Count == 0) return [];
        string file = Path.GetFileName(set.Files[0].Paths[0]);
        return IsValidRomFile(_findRom(file), RomSizeFor(profile)) ? [] : [file];
    }

    private static int RomSizeFor(KayproProfile profile) => profile.Kaypro4Model ? KayproMachine.Kaypro4RomSize : KayproMachine.RomSize;

    /// <summary>The computer's end of the virtual RS-232 cable.</summary>
    public SerialSocket SerialSocket { get; } = new();

    private void ServeSerialUnsafe()
    {
        IConsoleEndpoint? port = _built?.Devices.GetValueOrDefault("rs232") as IConsoleEndpoint;
        SerialSocket.Serve(
            port,
            received =>
            {
                port!.OutputByte += received;
                return () => port.OutputByte -= received;
            },
            value => port!.TryEnqueueInput(value));
    }

    public bool StepAndPublishFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            ServeSerialUnsafe();
            if (_breakpoints.Count == 0)
            {
                RunResult result = _built!.Machine.Run(SelectedProfile.FrameCycles, CancellationToken.None);
                TotalCycles = _built.Machine.TotalCpuCycles;
                PublishFrameUnsafe();
                return result.Reason == StopReason.BreakpointHit;
            }

            if (!TryGetBusAndCpuUnsafe(out _, out CpuZ80? cpu))
            {
                return false;
            }

            long frameCycles = 0;
            long frameBudget = SelectedProfile.FrameCycles;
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
            if (!TryGetBusAndCpuUnsafe(out KayproBus? bus, out _))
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
            if (!TryGetBusAndCpuUnsafe(out KayproBus? bus, out _))
            {
                return string.Empty;
            }

            return DisassemblerZ80.Disassemble(addr => bus!.Read(addr), (ushort)address, instructionCount);
        }
    }

    public void StepInstruction()
    {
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
            if (!EnsureInitializedUnsafe() || !TryGetFloppySetUnsafe(out FloppyDriveSet? floppy) || driveIndex >= floppy!.Drives.Count)
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, $"disk-{driveIndex}", filePath, writable: false);
                floppy.Drives[driveIndex].Insert(filePath, writable: false);
                _mountedDiskPaths[driveIndex] = Path.GetFullPath(filePath);
                return true;
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
                return false;
            }
        }
    }

    internal bool AttachDiskImage(int driveIndex, IDiskImage image, string name, FloppyFormat? format = null)
    {
        if (driveIndex is < 0 or > 1 || image is null || string.IsNullOrWhiteSpace(name))
        {
            return false;
        }

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe()
                || !TryGetFloppySetUnsafe(out FloppyDriveSet? floppy)
                || driveIndex >= floppy!.Drives.Count
                || floppy.Drives[driveIndex] is not FloppyDrive concreteDrive)
            {
                return false;
            }

            concreteDrive.Attach(image, name, format);
            _mountedDiskPaths[driveIndex] = name;
            return true;
        }
    }

    public (string? Path, bool Writable) ReadDisk(int driveIndex)
    {
        lock (_sync)
        {
            return _built is not null && TryGetFloppySetUnsafe(out FloppyDriveSet? set)
                && driveIndex >= 0 && driveIndex < set!.Drives.Count
                ? (set.Drives[driveIndex].ImagePath, set.Drives[driveIndex].IsWritable) : (null, false);
        }
    }

    public bool SetDiskWritable(int driveIndex, bool writable)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (!TryGetFloppySetUnsafe(out FloppyDriveSet? set) || driveIndex < 0 || driveIndex >= set!.Drives.Count
                || set.Drives[driveIndex] is not FloppyDrive drive || drive.ImagePath is not { } path) return false;
            try
            {
                if (writable && new FileInfo(path).IsReadOnly) throw new UnauthorizedAccessException("The disk image is read-only.");
                if (writable) MediaLocks.Claim(this, $"disk-{driveIndex}", path, writable: true);
                return drive.SetWritable(writable);
            }
            catch (MediaInUseException)
            {
                LastError = MediaInUseException.MessageKey;
                return false;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException or ArgumentException)
            {
                LastError = ex.Message;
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

        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe() || !TryGetFloppySetUnsafe(out FloppyDriveSet? floppy) || driveIndex >= floppy!.Drives.Count)
            {
                return false;
            }

            floppy.Drives[driveIndex].Eject();
            _mountedDiskPaths[driveIndex] = null;
            return true;
        }
    }

    public string? GetMountedDiskPath(int driveIndex) => driveIndex is 0 or 1 ? _mountedDiskPaths[driveIndex] : null;

    public DriveActivity GetDriveActivity(int driveIndex)
    {
        if (driveIndex is < 0 or > 1)
        {
            return DriveActivity.Idle;
        }

        lock (_sync)
        {
            if (!TryGetFloppySetUnsafe(out FloppyDriveSet? floppy) || driveIndex >= floppy!.Drives.Count)
            {
                return DriveActivity.Idle;
            }

            return floppy.Drives[driveIndex].Activity;
        }
    }

    /// <summary>False when the text does not fit the keyboard queue; nothing of it is typed then.</summary>
    public bool TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return true;
        }

        lock (_sync)
        {
            return !EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out KayproBus? bus, out _) || bus!.Keyboard.TypeAscii(text);
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (!TryGetBusAndCpuUnsafe(out KayproBus? bus, out _))
            {
                return string.Empty;
            }

            return bus!.Video.ReadScreenText();
        }
    }

    public KayproSaveState CaptureSaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out KayproBus? bus, out CpuZ80? cpu))
            {
                throw new InvalidOperationException("Kaypro machine is not initialized.");
            }

            return KayproSaveState.Capture(bus!, cpu!, SelectedProfile.Id, TotalCycles);
        }
    }

    public void RestoreSaveState(KayproSaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);

        lock (_sync)
        {
            LastError = null;
            KayproProfile targetProfile = KayproProfile.FindById(state.ProfileId)
                ?? throw new InvalidDataException($"Unknown Kaypro profile '{state.ProfileId}'.");
            KayproProfile previousProfile = SelectedProfile;
            BuiltMachine? previousBuilt = _built;
            string? previousDiskA = _mountedDiskPaths[0];
            string? previousDiskB = _mountedDiskPaths[1];
            long previousCycles = TotalCycles;
            try
            {
                SwitchProfileIfNeededUnsafe(targetProfile);

                if (!EnsureInitializedUnsafe() || !TryGetBusAndCpuUnsafe(out KayproBus? bus, out CpuZ80? cpu))
                {
                    throw new InvalidOperationException("Kaypro machine could not be initialized.");
                }

                state.Restore(bus!, cpu!);
                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                PublishFrameUnsafe();
            }
            catch
            {
                // A rejected snapshot must leave the running machine and its media untouched.
                SelectedProfile = previousProfile;
                _built = previousBuilt;
                _mountedDiskPaths[0] = previousDiskA;
                _mountedDiskPaths[1] = previousDiskB;
                TotalCycles = previousCycles;
                UpdateRomProbeStatus();
                throw;
            }
        }
    }

    public byte[] SaveStateToBytes() => CaptureSaveState().Serialize();

    public void LoadStateFromBytes(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        KayproSaveState state = KayproSaveState.Deserialize(data);
        RestoreSaveState(state);
    }

    private bool TryGetBusAndCpuUnsafe(out KayproBus? bus, out CpuZ80? cpu)
    {
        if (_built is not null
            && _built.Devices.TryGetValue("bus", out IDevice? dev)
            && dev is KayproBus kayproBus
            && _built.Machine.Cpu is CpuZ80 z80)
        {
            bus = kayproBus;
            cpu = z80;
            return true;
        }

        bus = null;
        cpu = null;
        return false;
    }

    private bool TryGetFloppySetUnsafe(out FloppyDriveSet? floppy)
    {
        if (_built is not null
            && _built.Devices.TryGetValue("floppy", out IDevice? dev)
            && dev is FloppyDriveSet driveSet)
        {
            floppy = driveSet;
            return true;
        }

        floppy = null;
        return false;
    }

    private void SwitchProfileIfNeededUnsafe(KayproProfile targetProfile)
    {
        if (Equals(SelectedProfile, targetProfile))
        {
            return;
        }

        SelectedProfile = targetProfile;
        _built = null;
        _mountedDiskPaths[0] = null;
        _mountedDiskPaths[1] = null;
        TotalCycles = 0;
        UpdateRomProbeStatus();
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        byte[] romBytes = ResolveProfileRom(SelectedProfile, out string romDesc);
        _built = KayproMachine.Create(KayproConfigurations.For(SelectedProfile), bootRom: romBytes);
        AttachPrinterUnsafe();
        HasValidRoms = true;
        RomSourceDescription = romDesc;
        TotalCycles = 0;
        PublishFrameUnsafe();
        return true;
    }

    private void UpdateRomProbeStatus()
    {
        _ = ResolveProfileRom(SelectedProfile, out string romDesc);
        HasValidRoms = true;
        RomSourceDescription = romDesc;
    }

    private byte[] ResolveProfileRom(KayproProfile profile, out string description)
    {
        var romSet = KayproConfigurations.RomSetFor(KayproConfigurations.For(profile));
        if (romSet.Files.Count != 0)
        {
            string fileName = System.IO.Path.GetFileName(romSet.Files[0].Paths[0]);
            string? path = _findRom(fileName);
            int romSize = RomSizeFor(profile);
            if (IsValidRomFile(path, romSize))
            {
                try
                {
                    byte[] data = File.ReadAllBytes(path!);
                    if (data.Length == romSize)
                    {
                        description = fileName;
                        return data;
                    }
                }
                catch (IOException)
                {
                }
                catch (UnauthorizedAccessException)
                {
                }
            }

            description = $"Built-in Fallback ({fileName})";
            return KayproMachine.CreateBootRom(romSize);
        }

        description = "Built-in Boot ROM";
        return KayproMachine.CreateBootRom();
    }

    private static bool IsValidRomFile(string? path, int expectedSize) =>
        !string.IsNullOrEmpty(path) && File.Exists(path) && new FileInfo(path).Length == expectedSize;

    private void PublishFrameUnsafe()
    {
        if (!TryGetBusAndCpuUnsafe(out KayproBus? bus, out _))
        {
            return;
        }

        int pixelCount = FrameWidth * FrameHeight;
        if (_backBuffer.Length != pixelCount)
        {
            _backBuffer = new uint[pixelCount];
        }

        _ = bus!.Video.RenderFrame(_backBuffer, _fontBytes);

        lock (_frameSwapLock)
        {
            (_frontBuffer, _backBuffer) = (_backBuffer, _frontBuffer);
            _frontWidth = FrameWidth;
            _frontHeight = FrameHeight;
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

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                if (TryGetFloppySetUnsafe(out FloppyDriveSet? set))
                {
                    for (int i = 0; i < set!.Drives.Count; i++)
                    {
                        if (set.Drives[i].ImagePath is { } disk)
                        {
                            media.Add(new MediaUse($"disk-{i}", disk, set.Drives[i].IsWritable));
                        }
                    }
                }

                return media;
            }
        }
    }

    public void Dispose()
    {
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
