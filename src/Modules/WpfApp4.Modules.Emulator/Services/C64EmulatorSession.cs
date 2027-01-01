using WpfApp4.Emu.Devices.Console;
using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Serial;
using WpfApp4.Emu.Devices.MosTechnology;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Devices.Cia;
using WpfApp4.Emu.Cpu.Mos6502;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.Services;

namespace WpfApp4.Modules.Emulator.Services;

public readonly record struct C64CpuRegisters(ushort Pc, byte A, byte X, byte Y, byte Sp, byte P, long TotalCycles);

/// <summary>
/// Describes a selectable Commodore 64 ROM set (BASIC + KERNAL + CHARGEN, or built-in test ROM).
/// </summary>
public sealed record C64RomSetProfile(string Id, string DisplayName, string? BasicFile, string? KernalFile, string? ChargenFile);

/// <summary>
/// Thread-safe host wrapper around <see cref="C64CycleMachine"/> managing lazy ROM discovery,
/// background-thread frame stepping, double-buffered BGRA frame publishing, keyboard input, and peripherals.
/// </summary>
public sealed partial class C64EmulatorSession : IDisposable, IMediaHolder, IWavRecordingSession, IMachineDebugSession, IEmulatorPrinterNotifications
{
    /// <summary>Authentic Pepto / Colodore 16-color C64 palette (BGRA32 little-endian: 0xAARRGGBB).</summary>
    private static readonly uint[] C64PaletteBgra =
    [
        0xFF000000, // 0 Black
        0xFFFFFFFF, // 1 White
        0xFF68372B, // 2 Red
        0xFF70A4B2, // 3 Cyan
        0xFF6F3D86, // 4 Purple
        0xFF588D43, // 5 Green
        0xFF352879, // 6 Blue
        0xFFB8C76F, // 7 Yellow
        0xFF6F4F25, // 8 Orange
        0xFF433900, // 9 Brown
        0xFF9A6759, // 10 Light Red
        0xFF444444, // 11 Dark Grey
        0xFF6C6C6C, // 12 Grey
        0xFF9AD284, // 13 Light Green
        0xFF6C5EB5, // 14 Light Blue
        0xFF959595  // 15 Light Grey
    ];

    public static IReadOnlyList<C64RomSetProfile> AvailableRomSets { get; } =
    [
        .. C64Configurations.Catalog.Board("c64")!.RomSetList.Select(set => new C64RomSetProfile(set.Id, set.Label,
            set.Files.Count == 0 ? null : FileName(set.Files, "basic"),
            set.Files.Count == 0 ? null : FileName(set.Files, "kernal"),
            set.Files.Count == 0 ? null : FileName(set.Files, "chargen")))
    ];

    private static string FileName(IReadOnlyList<WpfApp4.Emu.Abstractions.Configuration.Machines.RomFileSpec> files, string role) =>
        Path.GetFileName(files.Single(file => file.Role == role).Paths[0]);

    private readonly object _sync = new();
    private readonly object _frameSwapLock = new();
    private readonly WavStreamRecorder _wavRecorder = new();
    private readonly HashSet<ushort> _breakpoints = [];
    private BuiltMachine? _built;
    private byte[] _rasterIndices = [];
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;

    public C64EmulatorSession()
    {
        _printerHost = new PrinterHost(PrinterTransport.Iec, AttachPrinterFromHost, render: RenderPrinterHost);
        _printerHost.Changed += OnPrinterHostChanged;
        Region = TvStandard.Pal;
        SidModel = SidModel.Mos6581;
        if (!CanLoadRomSet(SelectedRomSet)) SelectedRomSet = AvailableRomSets.Single(set => set.Id == "builtin");
        DiskMode = DiskEmulationMode.Hle;
        RomSourceDescription = "Pending...";
        MediaLocks.Register(this);
    }

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            List<MediaUse> media = [];
            WithDiskDrive(disk =>
            {
                if (disk.ImagePath is { } path)
                {
                    media.Add(new MediaUse("disk", path, disk.IsWritable));
                }
            });
            WithCassette(deck =>
            {
                if (deck.ImagePath is { } path)
                {
                    media.Add(new MediaUse("tape", path, deck.IsWritable));
                }
            });
            return media;
        }
    }

    /// <summary>
    /// Puts a disk image into drive 8. SAVE writes to the file unless the file is read-only, which is also how one
    /// image can be in several machines at once.
    /// </summary>
    /// <exception cref="MediaInUseException">Another drive has the image and one of the two would write to it.</exception>
    public void InsertDisk(string path)
    {
        // A .prg goes onto a made-up disk, so its file is only read.
        bool isProgram = string.Equals(Path.GetExtension(path), ".prg", StringComparison.OrdinalIgnoreCase);
        bool writable = !isProgram && !(File.Exists(path) && new FileInfo(path).IsReadOnly);
        lock (MediaLocks.Sync)
        {
            MediaLocks.Claim(this, "disk", path, writable);
            WithDiskDrive(disk => disk.Insert(path, writable));
        }
    }

    /// <summary>
    /// Puts a PRG from memory on a made-up disk in drive 8. No host file is involved, so nothing is locked or written back.
    /// False when the machine has no drive yet (it is off).
    /// </summary>
    public bool InsertProgram(string name, byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        return WithDiskDrive((disk, _) =>
        {
            if (disk is null)
            {
                return false;
            }

            disk.InsertProgram(name, data);
            return true;
        });
    }

    public void InsertTape(string path)
    {
        lock (MediaLocks.Sync)
        {
            MediaLocks.Claim(this, "tape", path, writable: false);
            WithCassette(deck => deck.Insert(path, writable: false));
        }
    }

    public TvStandard Region { get; private set; }

    public SidModel SidModel { get; private set; }

    /// <summary>The CIA chip version of both CIAs (old 6526 or 6526A); kept across rebuilds.</summary>
    public Cia6526Revision CiaRevision { get; private set; }

    public DiskEmulationMode DiskMode { get; private set; }

    /// <summary>The serial interface the machine is built with; kept across rebuilds.</summary>
    public C64SerialInterface SerialInterface { get; private set; } = C64SerialInterface.UserPort;

    public bool WiC64Attached { get; private set; }

    public WiC64Status? WiC64Status
    {
        get
        {
            lock (_sync)
            {
                if (_built?.Devices.TryGetValue("userport", out IDevice? device) != true ||
                    device is not C64CycleUserPortAdapter { WiC64: { } wiC64 }) return null;
                return new WiC64Status(wiC64.LastCommand, wiC64.LastAddress, wiC64.LastStatus, wiC64.IsBusy);
            }
        }
    }

    public bool SetWiC64Attached(bool attached)
    {
        lock (_sync)
        {
            if (attached && SerialInterface is C64SerialInterface.UserPort or C64SerialInterface.Up9600) return false;
            if (WiC64Attached == attached) return true;
            EnsureInitializedUnsafe();
            ((C64CycleUserPortAdapter)_built!.Devices["userport"]).SetWiC64Attached(attached);
            WiC64Attached = attached;
            _built.Machine.Reset();
            TotalCycles = 0;
            return true;
        }
    }

    public bool RrNetAttached => InstalledCartridge is RrNetCartridge;

    public bool SetRrNetAttached(bool attached)
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            var port = (IC64ExpansionPort)_built!.Devices["bus"];
            if (attached)
            {
                if (port.Cartridge is RrNetCartridge) return true;
                if (port.Cartridge is not null) return false;
                port.Insert(RrNetCartridge.ConnectDefault());
            }
            else if (port.Cartridge is RrNetCartridge) port.Eject();
            return true;
        }
    }

    private void DetachNetworkDevicesUnsafe()
    {
        if (_built?.Devices.TryGetValue("bus", out IDevice? bus) == true && bus is IC64ExpansionPort { Cartridge: RrNetCartridge } expansion)
            expansion.Eject();
        if (_built?.Devices.TryGetValue("userport", out IDevice? device) == true && device is C64CycleUserPortAdapter port)
            port.SetWiC64Attached(false);
    }

    /// <summary>The cartridge in the expansion port, or null. A SwiftLink or Turbo232 interface shows up here too.</summary>
    public IC64Cartridge? InstalledCartridge => WithExpansionPort(port => port?.Cartridge);

    public C64RomSetProfile SelectedRomSet { get; private set; } = AvailableRomSets[0];

    public static bool CanLoadRomSet(C64RomSetProfile profile) => profile.Id == "builtin" || new C64RomProvider(FindRomDirectory(profile.Id)).CanLoad(profile.Id);

    public static IReadOnlyList<string> MissingRoms(string profileId)
    {
        var preset = C64Configurations.Catalog.Presets.Single(item => item.Id == profileId);
        string id = preset.Parameter("romSet")!;
        return id == "builtin" ? [] : new C64RomProvider(FindRomDirectory(id)).MissingRoms(id);
    }

    public bool UsingRealRoms { get; private set; }

    public string RomSourceDescription { get; private set; }

    public long TotalCycles { get; private set; }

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
                if (_built is not null && _built.Devices.TryGetValue("sid", out IDevice? dev) && dev is IAudioStreamSource source)
                {
                    return source.SampleRate;
                }

                return 44_100;
            }
        }
    }

    /// <summary>
    /// Reads 16-bit mono PCM samples from the emulated SID chip (lock-free w.r.t. CPU stepping;
    /// Mos6581Sid uses its own lightweight internal ring-buffer gate).
    /// </summary>
    public int ReadAudioSamples(Span<short> destination)
    {
        IAudioStreamSource? source;
        lock (_sync)
        {
            source = _built is not null && _built.Devices.TryGetValue("sid", out IDevice? dev)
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

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    public C64SaveState CaptureSaveState()
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            if (WiC64Attached) throw new InvalidOperationException("Nie można zapisać stanu z podłączonym WiC64.");
            if (RrNetAttached) throw new InvalidOperationException("Nie można zapisać stanu z podłączonym RR-Net.");
            CpuSnapshot cpu = _built!.Machine.Cpu.Capture();
            C64CycleBus bus = (_built.Devices["bus"] as C64CycleBus)
                ?? throw new InvalidOperationException("C64 bus does not support save states.");
            Mos6581SidState? sidState = _built.Devices.TryGetValue("sid", out IDevice? sidDev) && sidDev is Mos6581Sid sid
                ? sid.CaptureState()
                : null;
            Mos6581SidState? secondSidState = _built.Devices.TryGetValue("sid2", out IDevice? sid2Dev) && sid2Dev is Mos6581Sid sid2
                ? sid2.CaptureState()
                : null;
            ReuCartridgeState? reuState = bus.Cartridge is ReuCartridge reu
                ? reu.CaptureState()
                : null;

            return new C64SaveState(
                C64SaveState.CurrentVersion,
                Region,
                SidModel,
                TotalCycles,
                cpu,
                bus.CaptureState(),
                sidState,
                CiaRevision,
                SecondSidAddress,
                secondSidState,
                reuState);
        }
    }

    public void RestoreSaveState(C64SaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        lock (_sync)
        {
            if (WiC64Attached) throw new InvalidOperationException("Nie można wczytać stanu z podłączonym WiC64.");
            if (RrNetAttached) throw new InvalidOperationException("Nie można wczytać stanu z podłączonym RR-Net.");
            if (UsesExpansionPort(SerialInterface)) throw new InvalidOperationException("Nie można wczytać stanu z podłączonym interfejsem szeregowym.");
            if ((state.SecondSidAddress is null) != (state.SecondSid is null))
                throw new ArgumentException("Nieprawidłowy stan drugiego układu SID.", nameof(state));
            if (state.SecondSidAddress is { } secondAddress && secondAddress is not (0xD420 or 0xD500 or 0xDE00))
                throw new ArgumentOutOfRangeException(nameof(state), "Nieobsługiwany adres drugiego układu SID.");
            if (state.Reu is not null)
                ReuCartridge.ValidateStateSnapshot(state.Reu);
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? existingBusDev)
                && existingBusDev is C64CycleBus existingBus && existingBus.Cartridge is not null and not ReuCartridge)
                throw new InvalidOperationException("Najpierw wyjmij kartridż przed odtworzeniem migawki C64 cycle.");

            int? stateReuSizeKb = state.Reu?.SizeKb;
            if (_built is null || Region != state.Region || SidModel != state.SidModel || CiaRevision != state.CiaRevision
                || SecondSidAddress != state.SecondSidAddress || ReuSizeKb != stateReuSizeKb)
            {
                Region = state.Region;
                SidModel = state.SidModel;
                CiaRevision = state.CiaRevision;
                SecondSidAddress = state.SecondSidAddress;
                ReuSizeKb = stateReuSizeKb;
                _built = CreateMachine(Region, SidModel, DiskMode, SelectedRomSet, SerialInterface, WiC64Attached, SecondSidAddress, ReuSizeKb, CiaRevision, out bool usingRealRoms, out string romSource);
                AttachPrinterUnsafe();
                ApplyPointerStateUnsafe();
                UsingRealRoms = usingRealRoms;
                RomSourceDescription = romSource;
                SyncBreakpointObserverUnsafe();
            }

            if (_built.Devices["bus"] is C64CycleBus bus)
            {
                if (state.Reu is not null)
                {
                    if (bus.Cartridge is ReuCartridge reu && reu.SizeKb == state.Reu.SizeKb)
                    {
                        reu.RestoreState(state.Reu);
                    }
                    else
                    {
                        var reuCopy = new ReuCartridge(state.Reu.SizeKb);
                        reuCopy.RestoreState(state.Reu);
                        bus.Insert(reuCopy);
                    }
                }
                bus.RestoreState(state.Bus);
            }

            if (state.Sid is not null && _built.Devices.TryGetValue("sid", out IDevice? sidDev) && sidDev is Mos6581Sid sid)
            {
                sid.RestoreState(state.Sid);
            }

            if (state.SecondSid is not null && _built.Devices.TryGetValue("sid2", out IDevice? sid2Dev) && sid2Dev is Mos6581Sid sid2)
            {
                sid2.RestoreState(state.SecondSid);
            }

            _built.Machine.Cpu.Restore(state.Cpu);
            TotalCycles = state.TotalCycles;
            PublishRasterUnsafe();
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            IMachineObserver? prev = _built!.Machine.Observer;
            _built.Machine.Observer = null;
            try
            {
                _built.Machine.Run(1, CancellationToken.None);
                TotalCycles = _built.Machine.TotalCpuCycles;
            }
            finally
            {
                _built.Machine.Observer = prev;
            }

            PublishRasterUnsafe();
        }
    }

    public C64CpuRegisters ReadCpuRegisters()
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            ICpuCore cpu = _built!.Machine.Cpu;
            byte a = 0, x = 0, y = 0, sp = 0, p = 0;
            if (cpu is IDebuggableCpu dbg)
            {
                foreach (RegisterValue reg in dbg.Registers)
                {
                    switch (reg.Name)
                    {
                        case "A": a = (byte)reg.Value; break;
                        case "X": x = (byte)reg.Value; break;
                        case "Y": y = (byte)reg.Value; break;
                        case "SP": sp = (byte)reg.Value; break;
                        case "P": p = (byte)reg.Value; break;
                    }
                }
            }

            return new C64CpuRegisters((ushort)cpu.ProgramCounter, a, x, y, sp, p, TotalCycles);
        }
    }

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        byte[] result = new byte[length];
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            IBus bus = _built!.Machine.Bus;
            for (int i = 0; i < length; i++)
            {
                result[i] = bus.Read(unchecked((ushort)(address + i)));
            }
        }

        return result;
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            IBus bus = _built!.Machine.Bus;
            ushort pc = (ushort)_built.Machine.Cpu.ProgramCounter;
            return Disassembler6502.Disassemble((ushort)address, instructionCount, addr => bus.Read(addr), pc, _breakpoints);
        }
    }

    public bool ToggleBreakpoint(uint address)
    {
        lock (_sync)
        {
            bool added = _breakpoints.Add((ushort)address);
            if (!added) _breakpoints.Remove((ushort)address);
            SyncBreakpointObserverUnsafe();
            return added;
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
            SyncBreakpointObserverUnsafe();
        }
    }

    public IReadOnlyList<uint> GetBreakpoints()
    {
        lock (_sync)
        {
            return [.. _breakpoints.Order().Select(static address => (uint)address)];
        }
    }

    private void SyncBreakpointObserverUnsafe()
    {
        if (_built is null) return;
        _built.Machine.Observer = _breakpoints.Count > 0 ? new BreakpointObserver(_breakpoints) : null;
    }

    private sealed class BreakpointObserver(HashSet<ushort> breakpoints) : IMachineObserver
    {
        public bool ShouldBreak(uint pc) => breakpoints.Contains((ushort)pc);
        public void OnStep(in StepTrace trace) { }
    }

    public (int Width, int Height) RasterSize
    {
        get
        {
            lock (_sync)
            {
                if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IC64MachineDisplay display)
                {
                    (int w, int h) = display.RasterSize;
                    if (w > 0 && h > 0)
                    {
                        return (w, h);
                    }
                }

                return C64Geometry.RasterSize(Region);
            }
        }
    }

    // The debugger view asks for a bool; the machine is built by the void method above, so the answer is always true.
    bool IMachineDebugSession.EnsureInitialized()
    {
        EnsureInitialized();
        return true;
    }

    // The debugger shows the 6502 registers as a list; the list is built here, for the debugger alone.
    IReadOnlyList<CpuRegisterSnapshot> IMachineDebugSession.ReadRegisters()
    {
        C64CpuRegisters regs = ReadCpuRegisters();
        return
        [
            new("PC", regs.Pc, 16),
            new("A", regs.A, 8),
            new("X", regs.X, 8),
            new("Y", regs.Y, 8),
            new("SP", regs.Sp, 8),
            new("P", regs.P, 8)
        ];
    }

    public void EnsureInitialized()
    {
        lock (_sync) EnsureInitializedUnsafe();
    }

    public void Reconfigure(TvStandard region, SidModel sidModel, DiskEmulationMode diskMode, C64RomSetProfile? romSet = null, C64SerialInterface? serialInterface = null, Cia6526Revision? ciaRevision = null)
    {
        lock (_sync)
        {
            RebuildUnsafe(region, sidModel, diskMode, romSet ?? SelectedRomSet, serialInterface ?? SerialInterface, SecondSidAddress, ReuSizeKb, ciaRevision ?? CiaRevision);
        }
    }

    public void PowerOffNetworkDevices()
    {
        lock (_sync)
        {
            if (_built?.Devices.TryGetValue("userport", out IDevice? device) == true && device is C64CycleUserPortAdapter port)
                port.WiC64?.Reset();
            if (InstalledCartridge is RrNetCartridge card) card.Reset();
        }
    }

    public void Reset()
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            _built!.Machine.Reset();
            TotalCycles = 0;
        }
    }

    /// <summary>
    /// Chooses the serial interface and rebuilds the machine the same way a region or SID change does. A cartridge in
    /// the slot is lost, as it is on any rebuild.
    /// </summary>
    public void SelectSerialInterface(C64SerialInterface serialInterface)
    {
        if (!Enum.IsDefined(serialInterface)) throw new ArgumentOutOfRangeException(nameof(serialInterface));
        Reconfigure(Region, SidModel, DiskMode, serialInterface: serialInterface);
    }

    /// <summary>
    /// A game cartridge takes the expansion port, which removes a SwiftLink or Turbo232 from it. The choice then falls
    /// back to none; the machine is not rebuilt, and the dead ACIA is no longer served.
    /// </summary>
    /// <returns>True when the cartridge replaced a serial interface.</returns>
    public bool GameCartridgeInserted()
    {
        lock (_sync)
        {
            if (!UsesExpansionPort(SerialInterface))
            {
                return false;
            }

            SerialInterface = C64SerialInterface.None;
            return true;
        }
    }

    /// <summary>True for the interfaces that are cartridges (SwiftLink, Turbo232). Save states are refused while one is in.</summary>
    public static bool UsesExpansionPort(C64SerialInterface serialInterface) =>
        serialInterface is C64SerialInterface.SwiftLinkDe or C64SerialInterface.SwiftLinkDf
            or C64SerialInterface.Turbo232De or C64SerialInterface.Turbo232Df;

    /// <summary>The computer's end of the virtual RS-232 cable.</summary>
    public SerialSocket SerialSocket { get; } = new();

    /// <summary>True while the cable is served by the machine's serial port.</summary>
    public bool ServesSerialPort
    {
        get
        {
            lock (_sync)
            {
                return ServedSerialPortUnsafe() is not null;
            }
        }
    }

    private void ServeSerialUnsafe()
    {
        SerialSocket.Serve(ServedSerialPortUnsafe());
    }

    // A SwiftLink or Turbo232 ACIA is served only while its cartridge is still in the expansion port; a game cartridge
    // that replaced it leaves the ACIA on the machine's device list but off the bus.
    private ISerialMachinePort? ServedSerialPortUnsafe()
    {
        BuiltMachine? built = _built;
        if (built is null || built.Devices.GetValueOrDefault("serial-line") is not ISerialMachinePort port)
        {
            return null;
        }

        if (port is Mos6551 acia
            && !(built.Devices.GetValueOrDefault("bus") is C64CycleBus bus
                && bus.Cartridge is SwiftLinkCartridge { Acia: var installed }
                && ReferenceEquals(installed, acia)))
        {
            return null;
        }

        return port;
    }

    public void StepFrame()
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            C64RegionTiming timing = C64RegionTiming.For(Region == TvStandard.Ntsc);
            ServeSerialUnsafe();
            _built!.Machine.Run(timing.FrameCycles, CancellationToken.None);
            TotalCycles += timing.FrameCycles;
        }
    }

    /// <summary>
    /// Steps one PAL/NTSC frame on the emulation thread and publishes the converted BGRA raster
    /// into the double-buffered front buffer so the UI thread never blocks on CPU execution.
    /// </summary>
    public bool StepAndPublishFrame()
    {
        bool hitBreakpoint;
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            C64RegionTiming timing = C64RegionTiming.For(Region == TvStandard.Ntsc);
            ServeSerialUnsafe();
            RunResult result = _built!.Machine.Run(timing.FrameCycles, CancellationToken.None);
            TotalCycles += result.CyclesExecuted;
            hitBreakpoint = result.Reason == StopReason.BreakpointHit;
            PublishRasterUnsafe();
        }

        return hitBreakpoint;
    }

    private void PublishRasterUnsafe()
    {
        if (_built is null || !_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not IC64MachineDisplay display)
        {
            return;
        }

        (int width, int height) = display.RasterSize;
        if (width <= 0 || height <= 0)
        {
            return;
        }

        int pixelCount = width * height;
        if (_rasterIndices.Length != pixelCount)
        {
            _rasterIndices = new byte[pixelCount];
        }

        if (_backBuffer.Length != pixelCount)
        {
            _backBuffer = new uint[pixelCount];
        }

        display.CopyRasterTo(_rasterIndices);
        uint[] palette = C64PaletteBgra;
        byte[] indices = _rasterIndices;
        uint[] dest = _backBuffer;
        for (int i = 0; i < pixelCount; i++)
        {
            dest[i] = palette[indices[i] & 0x0F];
        }

        lock (_frameSwapLock)
        {
            (_frontBuffer, _backBuffer) = (_backBuffer, _frontBuffer);
            _frontWidth = width;
            _frontHeight = height;
            _publishedFrameVersion++;
        }
    }

    /// <summary>
    /// Non-blocking UI-thread consumer: copies the latest published frame only if newer than <paramref name="lastVersion"/>.
    /// </summary>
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

    public bool TryGetLatestFrame(out uint[] pixels, out int width, out int height)
    {
        lock (_frameSwapLock)
        {
            if (_frontWidth > 0 && _frontHeight > 0)
            {
                int pixelCount = _frontWidth * _frontHeight;
                pixels = new uint[pixelCount];
                Array.Copy(_frontBuffer, pixels, pixelCount);
                width = _frontWidth;
                height = _frontHeight;
                return true;
            }
        }

        uint[] fallback = [];
        (int w, int h, bool ok) = CopyFrameBgra(ref fallback);
        if (ok && w > 0 && h > 0)
        {
            pixels = fallback;
            width = w;
            height = h;
            return true;
        }

        pixels = [];
        width = 0;
        height = 0;
        return false;
    }

    public (int Width, int Height, bool Updated) CopyFrameBgra(ref uint[] targetBgra)
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            if (!_built!.Devices.TryGetValue("bus", out IDevice? dev) || dev is not IC64MachineDisplay display)
            {
                return (0, 0, false);
            }

            (int width, int height) = display.RasterSize;
            if (width <= 0 || height <= 0)
            {
                return (0, 0, false);
            }

            int pixelCount = width * height;
            if (_rasterIndices.Length != pixelCount)
            {
                _rasterIndices = new byte[pixelCount];
            }

            if (targetBgra.Length != pixelCount)
            {
                targetBgra = new uint[pixelCount];
            }

            display.CopyRasterTo(_rasterIndices);
            for (int i = 0; i < pixelCount; i++)
            {
                targetBgra[i] = C64PaletteBgra[_rasterIndices[i] & 0x0F];
            }

            return (width, height, true);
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
            return _built is null || !_built.Devices.TryGetValue("keyboard", out IDevice? dev) || dev is not C64Keyboard keyboard ||
                keyboard.TryEnqueueText([.. text.Select(static ch => ch == '\n' ? (byte)'\r' : (byte)(ch & 0x7F))]);
        }
    }

    public void SendKeyByte(byte value)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is C64Keyboard keyboard)
            {
                keyboard.TryEnqueueInput(value);
            }
        }
    }

    public void PressRunStop()
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is C64Keyboard keyboard)
            {
                keyboard.TryEnqueueInput(0x03);
            }
        }
    }

    /// <summary>Holds or releases one key of the C64 key matrix; a chord such as C= + RUN/STOP holds two keys at once.</summary>
    public void SetMatrixKey(int row, int column, bool pressed)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is C64Keyboard keyboard)
            {
                keyboard.SetKey(row, column, pressed);
            }
        }
    }

    public void PulseRestore()
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is C64Keyboard keyboard)
            {
                keyboard.SetRestore(true);
                _built.Machine.Run(4096, CancellationToken.None);
                keyboard.SetRestore(false);
            }
        }
    }

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IJoystickInput joy)
            {
                joy.SetJoystick(port, buttons);
            }
        }
    }

    internal JoystickButtons GetJoystick(int port)
    {
        lock (_sync)
        {
            return _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is C64CycleBus bus
                ? bus.GetJoystick(port)
                : JoystickButtons.None;
        }
    }

    public void SetPaddle(int port, PaddleState state)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IPaddleInput paddle)
            {
                paddle.SetPaddle(port, state);
            }
        }
    }

    public TResult WithCassette<TResult>(Func<ICassetteDeck?, TResult> action)
    {
        lock (_sync)
        {
            ICassetteDeck? deck = _built is not null && _built.Devices.TryGetValue("cassette", out IDevice? dev) ? dev as ICassetteDeck : null;
            return action(deck);
        }
    }

    public void WithCassette(Action<ICassetteDeck> action)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("cassette", out IDevice? dev) && dev is ICassetteDeck deck)
            {
                action(deck);
            }
        }
    }

    public TResult WithExpansionPort<TResult>(Func<IC64ExpansionPort?, TResult> action)
    {
        lock (_sync)
        {
            IC64ExpansionPort? port = _built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) ? dev as IC64ExpansionPort : null;
            return action(port);
        }
    }

    public void WithExpansionPort(Action<IC64ExpansionPort> action)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("bus", out IDevice? dev) && dev is IC64ExpansionPort port)
            {
                action(port);
            }
        }
    }

    public TResult WithDiskDrive<TResult>(Func<C64DiskDrive?, Cbm1541DriveMachine?, TResult> action)
    {
        lock (_sync)
        {
            C64DiskDrive? disk = _built is not null && _built.Devices.TryGetValue("floppy", out IDevice? dev) && dev is FloppyDriveSet set && set.Drives.Count > 0
                ? set.Drives[0] as C64DiskDrive
                : null;
            Cbm1541DriveMachine? exact = _built is not null && _built.Devices.TryGetValue("drive1541", out IDevice? d1541)
                ? d1541 as Cbm1541DriveMachine
                : null;
            return action(disk, exact);
        }
    }

    public void WithDiskDrive(Action<C64DiskDrive> action)
    {
        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("floppy", out IDevice? dev) && dev is FloppyDriveSet set && set.Drives.Count > 0 && set.Drives[0] is C64DiskDrive disk)
            {
                action(disk);
            }
        }
    }

    public static bool HasExact1541Rom() => FindRomFile("commodore-1541", "1541-dos-901229-03.rom") is not null;

    private void EnsureInitializedUnsafe()
    {
        if (_built is null)
        {
            _built = CreateMachine(Region, SidModel, DiskMode, SelectedRomSet, SerialInterface, WiC64Attached, SecondSidAddress, ReuSizeKb, CiaRevision, out bool usingRealRoms, out string romSource);
            AttachPrinterUnsafe();
            ApplyPointerStateUnsafe();
            UsingRealRoms = usingRealRoms;
            RomSourceDescription = romSource;
            TotalCycles = 0;
        }
    }

    private static BuiltMachine CreateMachine(
        TvStandard region,
        SidModel sidModel,
        DiskEmulationMode diskMode,
        C64RomSetProfile romSet,
        C64SerialInterface serialInterface,
        bool wiC64,
        ushort? secondSidAddress,
        int? reuSizeKb,
        Cia6526Revision ciaRevision,
        out bool usingRealRoms,
        out string romSource)
    {
        C64RomSet roms = LoadC64Roms(romSet, out usingRealRoms, out romSource);
        ReadOnlyMemory<byte> driveRom = default;
        DiskEmulationMode effectiveDiskMode = diskMode;

        if (diskMode == DiskEmulationMode.Exact1541)
        {
            string? driveRomPath = FindRomFile("commodore-1541", "1541-dos-901229-03.rom");
            if (driveRomPath is not null)
            {
                byte[] bytes = File.ReadAllBytes(driveRomPath);
                if (bytes.Length == Cbm1541DriveMachine.RomSize)
                {
                    driveRom = bytes;
                }
                else
                {
                    effectiveDiskMode = DiskEmulationMode.Hle;
                }
            }
            else
            {
                effectiveDiskMode = DiskEmulationMode.Hle;
            }
        }

        BuiltMachine built = C64CycleMachine.Create(
            roms,
            diskMode: effectiveDiskMode,
            driveRom: driveRom,
            sidModel: sidModel,
            region: region,
            serialInterface: serialInterface,
            wiC64: wiC64,
            secondSidAddress: secondSidAddress,
            ciaRevision: ciaRevision);
        // The REU goes in after the machine is built, as a cartridge would: fresh memory on every build (a power cycle).
        if (reuSizeKb is { } reuKb) ((IC64ExpansionPort)built.Devices["bus"]).Insert(new ReuCartridge(reuKb));
        built.Machine.Reset();
        return built;
    }

    private static C64RomSet LoadC64Roms(C64RomSetProfile romSet, out bool usingRealRoms, out string romSource)
    {
        if (romSet.Id != "builtin")
        {
            C64RomSet loaded = new C64RomProvider(FindRomDirectory(romSet.Id)).Load(romSet.Id);
            usingRealRoms = true;
            romSource = romSet.KernalFile!;
            return loaded;
        }

        usingRealRoms = false;
        romSource = "Built-in Test ROM";
        return C64CycleMachine.CreateTestRoms();
    }

    private static string FindRomDirectory(string romSetId)
    {
        string? dir = AppContext.BaseDirectory;
        string? fallback = null;
        for (int i = 0; i < 8 && !string.IsNullOrEmpty(dir); i++)
        {
            string candidate = Path.Combine(dir, "roms");
            if (Directory.Exists(Path.Combine(candidate, "c64")))
            {
                fallback ??= candidate;
                var provider = new C64RomProvider(candidate);
                if (provider.CanLoad(romSetId)) return candidate;
            }
            dir = Directory.GetParent(dir)?.FullName;
        }
        return fallback ?? Path.Combine(AppContext.BaseDirectory, "roms");
    }

    private static string? FindRomFile(string subFolder, string fileName)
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
        lock (_sync)
        {
            _printerHost.Dispose();
            DetachNetworkDevicesUnsafe();
        }
        MediaLocks.Unregister(this);
        _wavRecorder.Dispose();
    }

    internal static uint[] Palette => C64PaletteBgra;
}
