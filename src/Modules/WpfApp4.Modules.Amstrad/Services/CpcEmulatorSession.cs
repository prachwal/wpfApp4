using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Ay;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Cpc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Amstrad.Services;

/// <summary>
/// Thread-safe host wrapper around <see cref="CpcMachine"/> managing lazy ROM discovery,
/// 50 Hz frame stepping, double-buffered BGRA frame publishing (with optional GT65 green phosphor filter),
/// AY-3-8912 audio streaming, floppy disk / cassette tape peripherals, keyboard input, and OCR screen readout.
/// </summary>
public sealed partial class CpcEmulatorSession : IMediaHolder, IDisposable, IWavRecordingSession, IMachineDebugSession
{
    public const int CyclesPer50HzFrame = 80_000;
    public const int FrameWidth = CpcGateArray.FrameWidth;
    public const int FrameHeight = CpcGateArray.FrameHeight;

    private const int RomSize32K = 0x8000;
    private const int AmsdosRomSize16K = 0x4000;

    private static readonly uint[] Gt65GreenLut = BuildGreenPhosphorLut();

    private readonly object _sync = new();
    private readonly object _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly CpcPrinter _printer = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private BuiltMachine? _built;
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;
    private volatile bool _greenMonitor;

    public CpcEmulatorSession()
    {
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinter, () => new LineEndingFilter());
        _printerHost.Changed += OnPrinterHostChanged;
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
        Model = CpcModel.Cpc6128;
        UpdateRomProbeStatus(Model);
    }

    public CpcModel Model { get; private set; }

    public bool HasValidRoms { get; private set; }

    public string RomSourceDescription { get; private set; } = "Missing ROMs";

    public long TotalCycles { get; private set; }

    public string? MountedDiskPath { get; private set; }

    public string? MountedTapePath { get; private set; }

    public string? LastError { get; private set; }

    public bool BreakpointHit { get; private set; }

    public bool GreenMonitor
    {
        get => _greenMonitor;
        set
        {
            if (_greenMonitor != value)
            {
                _greenMonitor = value;
                RepublishFrame();
            }
        }
    }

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

                return Ay38910.SampleRateHz;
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

    public void Reconfigure(CpcModel model)
    {
        ArgumentNullException.ThrowIfNull(model);

        lock (_sync)
        {
            Model = model;
            _built = null;
            MountedDiskPath = null;
            MountedTapePath = null;
            LastError = null;
            BreakpointHit = false;
            TotalCycles = 0;

            _ = EnsureInitializedUnsafe();
            if (_built is not null)
            {
                PublishFrameUnsafe();
            }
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

    public bool StepAndPublishFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (_breakpoints.Count == 0)
            {
                RunResult result = _built!.Machine.Run(CyclesPer50HzFrame, CancellationToken.None);
                TotalCycles += result.CyclesExecuted;
                PublishFrameUnsafe();
                return result.Reason == StopReason.BreakpointHit;
            }

            long frameCycles = 0;
            ICpuCore cpu = _built!.Machine.Cpu;
            while (frameCycles < CyclesPer50HzFrame)
            {
                RunResult stepResult = _built.Machine.Run(1, CancellationToken.None);
                frameCycles += stepResult.CyclesExecuted;
                TotalCycles += stepResult.CyclesExecuted;

                if (_breakpoints.Contains((ushort)cpu.ProgramCounter))
                {
                    BreakpointHit = true;
                    break;
                }
            }

            PublishFrameUnsafe();
            return BreakpointHit;
        }
    }

    public CpuMonitorDefinition? MonitorDefinition => Z80Monitor.Instance;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            if (_built is null || _built.Machine.Cpu is not IDebuggableCpu cpu)
            {
                return [];
            }

            return
            [
                new("AF", unchecked((uint)cpu.GetRegister("AF")), 16),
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
                new("IM", unchecked((uint)cpu.GetRegister("IM")), 2),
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
            if (_built is null)
            {
                return [];
            }

            IBus bus = _built.Machine.Bus;
            byte[] buffer = new byte[length];
            for (int i = 0; i < length; i++)
            {
                buffer[i] = bus.Read(unchecked((ushort)(address + i)));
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
            if (_built is null)
            {
                return string.Empty;
            }

            IBus bus = _built.Machine.Bus;
            return DisassemblerZ80.Disassemble(addr => bus.Read(addr), (ushort)address, instructionCount);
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

            RunResult result = _built!.Machine.Run(1, CancellationToken.None);
            TotalCycles += result.CyclesExecuted;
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

    public CpcSaveState CaptureSaveState()
    {
        lock (_sync)
        {
            if (!EnsureInitializedUnsafe())
            {
                throw new InvalidOperationException("CPC ROMs are not available.");
            }

            CpcBus bus = (_built!.Devices["bus"] as CpcBus)
                ?? throw new InvalidOperationException("CPC bus does not support save states.");
            return CpcSaveState.Capture(Model, _built.Machine.Cpu, bus, TotalCycles);
        }
    }

    public void RestoreSaveState(CpcSaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        CpcModel targetModel = CpcModel.For(state.ModelId)
            ?? throw new InvalidDataException($"Unsupported CPC model '{state.ModelId}'.");

        lock (_sync)
        {
            if (_built is null || Model != targetModel)
            {
                Model = targetModel;
                _built = null;
                MountedDiskPath = null;
                MountedTapePath = null;
                LastError = null;
                if (!EnsureInitializedUnsafe())
                {
                    throw new InvalidOperationException("CPC ROMs are not available.");
                }
            }

            CpcBus bus = (_built!.Devices["bus"] as CpcBus)
                ?? throw new InvalidOperationException("CPC bus does not support save states.");
            state.RestoreTo(_built.Machine.Cpu, bus);
            BreakpointHit = false;
            TotalCycles = state.TotalCycles;
            PublishFrameUnsafe();
        }
    }

    public void RepublishFrame()
    {
        lock (_sync)
        {
            if (_built is not null)
            {
                PublishFrameUnsafe();
            }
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

    public bool TryCopyLatestFrame(ref uint[] destination, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_frontWidth <= 0 || _frontHeight <= 0)
            {
                width = 0;
                height = 0;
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
            return true;
        }
    }

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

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

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is CpcBus bus)
            {
                bus.SetJoystick(port, buttons);
            }
        }
    }

    public JoystickButtons GetJoystick(int port)
    {
        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is CpcBus bus
                ? bus.GetJoystick(port)
                : JoystickButtons.None;
        }
    }

    public bool InsertDisk(string path, int driveIndex = 0)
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

            if (!_built!.Devices.TryGetValue("floppy", out IDevice? dev)
                || dev is not FloppyDriveSet set
                || driveIndex < 0
                || driveIndex >= set.Drives.Count)
            {
                LastError = "No floppy drive available on this CPC model.";
                return false;
            }

            try
            {
                MediaLocks.Claim(this, $"disk-{driveIndex}", path, writable: false);
                set.Drives[driveIndex].Insert(path, writable: false);
                MountedDiskPath = set.Drives.Select(static d => d.ImagePath).FirstOrDefault(static p => p is not null);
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

    public (string? Path, bool Writable) ReadDisk(int driveIndex)
    {
        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("floppy", out IDevice? dev)
                && dev is FloppyDriveSet set && driveIndex >= 0 && driveIndex < set.Drives.Count
                && set.Drives[driveIndex] is CpcFloppyDrive drive
                ? (drive.ImagePath, drive.IsWritable) : (null, false);
        }
    }

    public bool SetDiskWritable(int driveIndex, bool writable)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            LastError = null;
            if (_built is null || !_built.Devices.TryGetValue("floppy", out IDevice? dev)
                || dev is not FloppyDriveSet set || driveIndex < 0 || driveIndex >= set.Drives.Count
                || set.Drives[driveIndex] is not CpcFloppyDrive drive || drive.ImagePath is not { } path)
                return false;
            if (drive.IsWritable == writable) return true;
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
        lock (_sync)
        {
            LastError = null;
            if (_built is null
                || !_built.Devices.TryGetValue("floppy", out IDevice? dev)
                || dev is not FloppyDriveSet set
                || driveIndex < 0
                || driveIndex >= set.Drives.Count)
            {
                return false;
            }

            set.Drives[driveIndex].Eject();
            MountedDiskPath = set.Drives.Select(static d => d.ImagePath).FirstOrDefault(static p => p is not null);
            return true;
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

            if (!_built!.Devices.TryGetValue("cassette", out IDevice? dev) || dev is not ICassetteDeck deck)
            {
                return false;
            }

            try
            {
                MediaLocks.Claim(this, "tape", path, writable: false);
                deck.Insert(path, writable: false);
                MountedTapePath = path;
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

    public bool PlayTape() => WithCassette(deck => deck.Play());

    public bool StopTape() => WithCassette(deck => deck.Stop());

    public bool RewindTape() => WithCassette(deck => deck.Rewind());

    public bool EjectTape()
    {
        lock (_sync)
        {
            LastError = null;
            if (_built is null || !_built.Devices.TryGetValue("cassette", out IDevice? dev) || dev is not ICassetteDeck deck)
            {
                return false;
            }

            deck.Eject();
            MountedTapePath = null;
            return true;
        }
    }

    public TResult WithCassette<TResult>(Func<ICassetteDeck?, TResult> action)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_sync)
        {
            ICassetteDeck? deck = _built is not null && _built.Devices.TryGetValue("cassette", out IDevice? dev)
                ? dev as ICassetteDeck
                : null;
            return action(deck);
        }
    }

    public TResult WithFloppyDrive<TResult>(Func<IFloppyDrive?, TResult> action, int driveIndex = 0)
    {
        ArgumentNullException.ThrowIfNull(action);

        lock (_sync)
        {
            IFloppyDrive? drive = _built is not null
                && _built.Devices.TryGetValue("floppy", out IDevice? dev)
                && dev is FloppyDriveSet set
                && driveIndex >= 0
                && driveIndex < set.Drives.Count
                ? set.Drives[driveIndex]
                : null;
            return action(drive);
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
            return !EnsureInitializedUnsafe() || !_built!.Devices.TryGetValue("keyboard", out IDevice? dev) || dev is not CpcKeyboard keyboard ||
                keyboard.TryEnqueueText([.. text.Select(static ch => ch == '\n' ? (byte)'\r' : (byte)(ch & 0x7F))]);
        }
    }

    public string? ReadDisplayMode()
    {
        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is CpcBus bus
                ? $"{bus.Columns}x{bus.Rows}" : null;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not CpcBus bus)
            {
                return string.Empty;
            }

            int cols = bus.Columns;
            int rows = bus.Rows;
            if (cols <= 0 || rows <= 0)
            {
                return string.Empty;
            }

            char[] buf = new char[cols * rows];
            bus.CopyDisplayTextTo(buf);

            List<string> lines = new(rows);
            char[] rowChars = new char[cols];
            for (int r = 0; r < rows; r++)
            {
                int rowOffset = r * cols;
                for (int c = 0; c < cols; c++)
                {
                    rowChars[c] = buf[rowOffset + c];
                }

                string line = new string(rowChars).TrimEnd();
                if (line.Length > 0)
                {
                    lines.Add(line);
                }
            }

            return string.Join('\n', lines);
        }
    }

    private bool WithCassette(Action<ICassetteDeck> action)
    {
        lock (_sync)
        {
            LastError = null;
            if (!EnsureInitializedUnsafe())
            {
                return false;
            }

            if (!_built!.Devices.TryGetValue("cassette", out IDevice? dev) || dev is not ICassetteDeck deck)
            {
                return false;
            }

            action(deck);
            return true;
        }
    }

    private bool EnsureInitializedUnsafe()
    {
        if (_built is not null)
        {
            return true;
        }

        string romFileName = "cpc6128.rom";
        if (Model == CpcModel.Cpc464)
        {
            romFileName = "cpc464.rom";
        }
        else if (Model == CpcModel.Cpc664)
        {
            romFileName = FindRomFile("amstrad-cpc", "cpc664.rom") is not null ? "cpc664.rom" : "cpc6128.rom";
        }
        string? romPath = FindRomFile("amstrad-cpc", romFileName);
        if (romPath is null)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

        byte[] rom32k;
        try
        {
            rom32k = File.ReadAllBytes(romPath);
        }
        catch (IOException)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

        if (rom32k.Length != RomSize32K)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return false;
        }

        byte[]? amsdos = null;
        string romDesc = romFileName;
        if (Model.HasFloppy)
        {
            string? amsdosPath = FindRomFile("amstrad-cpc", "amsdos.rom");
            if (amsdosPath is not null)
            {
                try
                {
                    byte[] amsdosBytes = File.ReadAllBytes(amsdosPath);
                    if (amsdosBytes.Length == AmsdosRomSize16K)
                    {
                        amsdos = amsdosBytes;
                        romDesc = $"{romFileName} + amsdos.rom";
                    }
                }
                catch (IOException)
                {
                    amsdos = null;
                }
            }
        }

        _built = CpcMachine.Create(Model, rom32k, amsdos, fiftyHz: true, ddi1: false, drives: 2, printer: _printer);
        HasValidRoms = true;
        RomSourceDescription = romDesc;
        TotalCycles = 0;
        return true;
    }

    private void UpdateRomProbeStatus(CpcModel model)
    {
        string romFileName = "cpc6128.rom";
        if (model == CpcModel.Cpc464)
        {
            romFileName = "cpc464.rom";
        }
        else if (model == CpcModel.Cpc664)
        {
            romFileName = FindRomFile("amstrad-cpc", "cpc664.rom") is not null ? "cpc664.rom" : "cpc6128.rom";
        }
        string? romPath = FindRomFile("amstrad-cpc", romFileName);
        if (romPath is null)
        {
            HasValidRoms = false;
            RomSourceDescription = "Missing ROMs";
            return;
        }

        HasValidRoms = true;
        if (model.HasFloppy && FindRomFile("amstrad-cpc", "amsdos.rom") is not null)
        {
            RomSourceDescription = $"{romFileName} + amsdos.rom";
        }
        else
        {
            RomSourceDescription = romFileName;
        }
    }

    private void PublishFrameUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not CpcBus bus)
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

        if (_greenMonitor)
        {
            ApplyGreenMonitorFilter(_backBuffer);
        }

        lock (_frameSwapLock)
        {
            (_frontBuffer, _backBuffer) = (_backBuffer, _frontBuffer);
            _frontWidth = width;
            _frontHeight = height;
            _publishedFrameVersion++;
        }
    }

    internal static void ApplyGreenMonitorFilter(Span<uint> pixels)
    {
        uint[] lut = Gt65GreenLut;
        for (int i = 0; i < pixels.Length; i++)
        {
            uint bgra = pixels[i];
            uint b = bgra & 0xFFu;
            uint g = (bgra >> 8) & 0xFFu;
            uint r = (bgra >> 16) & 0xFFu;
            uint luma = (r * 77u + g * 150u + b * 29u) >> 8;
            pixels[i] = lut[luma];
        }
    }

    private static uint[] BuildGreenPhosphorLut()
    {
        const byte bgR = 0x00, bgG = 0x0E, bgB = 0x05;
        const byte midR = 0x28, midG = 0xF0, midB = 0x58;
        const byte hiR = 0xC8, hiG = 0xFF, hiB = 0xD8;

        uint[] lut = new uint[256];
        for (int i = 0; i < 256; i++)
        {
            double t = i / 255.0;
            byte r;
            byte g;
            byte b;
            if (t <= 0.78)
            {
                double u = t / 0.78;
                r = (byte)(bgR + (midR - bgR) * u);
                g = (byte)(bgG + (midG - bgG) * u);
                b = (byte)(bgB + (midB - bgB) * u);
            }
            else
            {
                double u = (t - 0.78) / 0.22;
                r = (byte)(midR + (hiR - midR) * u);
                g = (byte)(midG + (hiG - midG) * u);
                b = (byte)(midB + (hiB - midB) * u);
            }

            lut[i] = 0xFF000000u | ((uint)r << 16) | ((uint)g << 8) | b;
        }

        return lut;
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
                if (_built is not null && _built.Devices.TryGetValue("floppy", out IDevice? floppies) && floppies is FloppyDriveSet set)
                {
                    for (int i = 0; i < set.Drives.Count; i++)
                    {
                        if (set.Drives[i].ImagePath is { } disk)
                        {
                            media.Add(new MediaUse($"disk-{i}", disk, set.Drives[i].IsWritable));
                        }
                    }
                }

                if (_built is not null && _built.Devices.TryGetValue("cassette", out IDevice? cassette)
                    && cassette is ICassetteDeck { ImagePath: { } tape } deck)
                {
                    media.Add(new MediaUse("tape", tape, deck.IsWritable));
                }

                return media;
            }
        }
    }

    public void Dispose()
    {
        _printerHost.Changed -= OnPrinterHostChanged;
        _printerHost.Dispose();
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }
}
