using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Devices;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Machines.Commodore;
using WpfApp4.Emu.Machines.Options;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Modules.Emulator.Services;

/// <summary>
/// Thread-safe host wrapper around <see cref="C64CycleMachine"/> managing lazy ROM discovery,
/// background-thread frame stepping, double-buffered BGRA frame publishing, keyboard input, and peripherals.
/// </summary>
public sealed class C64EmulatorSession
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

    private readonly object _sync = new();
    private readonly object _frameSwapLock = new();
    private BuiltMachine? _built;
    private byte[] _rasterIndices = [];
    private uint[] _backBuffer = [];
    private uint[] _frontBuffer = [];
    private int _frontWidth;
    private int _frontHeight;
    private long _publishedFrameVersion;

    public C64EmulatorSession()
    {
        Region = TvStandard.Pal;
        SidModel = SidModel.Mos6581;
        DiskMode = DiskEmulationMode.Hle;
        RomSourceDescription = "Pending...";
    }

    public TvStandard Region { get; private set; }

    public SidModel SidModel { get; private set; }

    public DiskEmulationMode DiskMode { get; private set; }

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

        return source.ReadSamples(destination);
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

    public void EnsureInitialized()
    {
        lock (_sync)
        {
            if (_built is not null)
            {
                return;
            }

            _built = CreateMachine(Region, SidModel, DiskMode, out bool usingRealRoms, out string romSource);
            UsingRealRoms = usingRealRoms;
            RomSourceDescription = romSource;
            TotalCycles = 0;
        }
    }

    public void Reconfigure(TvStandard region, SidModel sidModel, DiskEmulationMode diskMode)
    {
        lock (_sync)
        {
            Region = region;
            SidModel = sidModel;
            DiskMode = diskMode;
            _built = CreateMachine(region, sidModel, diskMode, out bool usingRealRoms, out string romSource);
            UsingRealRoms = usingRealRoms;
            RomSourceDescription = romSource;
            TotalCycles = 0;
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

    public void StepFrame()
    {
        lock (_sync)
        {
            EnsureInitializedUnsafe();
            C64RegionTiming timing = C64RegionTiming.For(Region == TvStandard.Ntsc);
            _built!.Machine.Run(timing.FrameCycles, CancellationToken.None);
            TotalCycles += timing.FrameCycles;
        }
    }

    /// <summary>
    /// Steps one PAL/NTSC frame on the emulation thread and publishes the converted BGRA raster
    /// into the double-buffered front buffer so the UI thread never blocks on CPU execution.
    /// </summary>
    public void StepAndPublishFrame()
    {
        int width;
        int height;

        lock (_sync)
        {
            EnsureInitializedUnsafe();
            C64RegionTiming timing = C64RegionTiming.For(Region == TvStandard.Ntsc);
            _built!.Machine.Run(timing.FrameCycles, CancellationToken.None);
            TotalCycles += timing.FrameCycles;

            if (!_built.Devices.TryGetValue("bus", out IDevice? dev) || dev is not IC64MachineDisplay display)
            {
                return;
            }

            (width, height) = display.RasterSize;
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

    public void TypeAscii(string text)
    {
        if (string.IsNullOrEmpty(text))
        {
            return;
        }

        lock (_sync)
        {
            if (_built is not null && _built.Devices.TryGetValue("keyboard", out IDevice? dev) && dev is C64Keyboard keyboard)
            {
                foreach (char ch in text)
                {
                    byte b = ch == '\n' ? (byte)'\r' : (byte)(ch & 0x7F);
                    keyboard.TryEnqueueInput(b);
                }
            }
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
            _built = CreateMachine(Region, SidModel, DiskMode, out bool usingRealRoms, out string romSource);
            UsingRealRoms = usingRealRoms;
            RomSourceDescription = romSource;
            TotalCycles = 0;
        }
    }

    private static BuiltMachine CreateMachine(
        TvStandard region,
        SidModel sidModel,
        DiskEmulationMode diskMode,
        out bool usingRealRoms,
        out string romSource)
    {
        C64RomSet roms = LoadC64Roms(out usingRealRoms, out romSource);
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
            region: region);
        built.Machine.Reset();
        return built;
    }

    private static C64RomSet LoadC64Roms(out bool usingRealRoms, out string romSource)
    {
        string? basicPath = FindRomFile("c64", "c64-basic.bin") ?? FindRomFile("c64", "c64-basic-open.rom");
        string? kernalPath = FindRomFile("c64", "c64-kernal.bin") ?? FindRomFile("c64", "c64-kernal-open.rom");
        string? chargenPath = FindRomFile("c64", "chargen-901225-01.bin") ?? FindRomFile("c64", "c64-chargen-open.rom");

        if (basicPath is not null && kernalPath is not null && chargenPath is not null)
        {
            byte[] basic = File.ReadAllBytes(basicPath);
            byte[] kernal = File.ReadAllBytes(kernalPath);
            byte[] chargen = File.ReadAllBytes(chargenPath);
            if (basic.Length == C64RomSet.BasicSize && kernal.Length == C64RomSet.KernalSize && chargen.Length == C64RomSet.ChargenSize)
            {
                usingRealRoms = true;
                romSource = Path.GetFileName(kernalPath);
                return new C64RomSet(basic, kernal, chargen);
            }
        }

        usingRealRoms = false;
        romSource = "Built-in Test ROM";
        return C64Machine.CreateTestRoms();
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

    internal static uint[] Palette => C64PaletteBgra;
}
