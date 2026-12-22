using System.IO;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.Z80;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Trs80;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Trs80.Services;

/// <summary>Contents of a <c>.trsstate</c> file. Tape, drives, disks and the disk controller are not part of it.</summary>
public sealed record Trs80SaveState(
    int Version, string ProfileId, long TotalCycles, CpuSnapshot Cpu, byte[] Ram, byte[] Video, byte CassetteLatch,
    string PendingKeys, bool ExpansionInterface = true);

/// <summary>State of the recorder or the disk drive for the screen and MCP.</summary>
public sealed record Trs80TapeStatus(string? Name, CassetteMode Mode, TimeSpan Position, TimeSpan Length, bool IsWritable);

public sealed record Trs80DiskStatus(string? Name, bool IsWritable, bool IsConnected);

/// <summary>
/// Thread-safe host of the TRS-80 Model I: ROMs from the ignored <c>roms/trs80-model-1</c> folder, 60 Hz stepping,
/// typing, the picture, cassette recorder, disk drive, debugger access and save states.
/// </summary>
public sealed partial class Trs80EmulatorSession : IRasterMachineSession, IDisposable, IMediaHolder
{
    public const int FramesPerSecond = 60;
    public const string Level2RomFile = "trs80-level2.rom";
    public const string CharacterRomFile = "TRS80-CG2.F12";
    private const int CharacterRomLength = 128 * 12;
    private const int SliceCycles = 256;
    private static readonly int[] RamWithoutInterface =
        [.. Trs80Machine.RamSizesKb.Where(kb => kb <= Trs80Machine.MaximumRamWithoutInterfaceKb)];
    private const int SaveStateVersion = 1;
    private const long MaxStateFileBytes = 1024 * 1024;
    private const long MaxTapeFileBytes = 256L * 1024 * 1024;
    private const uint Background = 0xFF000000;
    private const uint Foreground = 0xFFE4ECF4;

    private readonly Lock _sync = new();
    private readonly Func<string, string?> _findRom;
    private readonly HashSet<ushort> _breakpoints = [];
    private readonly Trs80CassettePort _cassette = new();
    private readonly Trs80Printer _printer = new();
    private readonly Trs80ExpansionInterface _disk;
    private readonly RasterGlyphFont _font;
    private Trs80Machine _machine;
    private long _version;

    public Trs80EmulatorSession()
        : this(FindLocalRom)
    {
    }

    public Trs80EmulatorSession(IConfiguration configuration)
        : this(ConfiguredRomPaths.CreateFinder(configuration,
            new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [Level2RomFile] = "Trs80RomPath" }, FindLocalRom, "trs80-model-1"))
    {
    }

    /// <param name="findRom">Maps a ROM file name to its path, or null when the user does not have it.</param>
    public Trs80EmulatorSession(Func<string, string?> findRom)
    {
        ArgumentNullException.ThrowIfNull(findRom);
        _findRom = findRom;
        _disk = new Trs80ExpansionInterface(printer: _printer);
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinter, () => new LineEndingFilter());
        _printerHost.Changed += OnPrinterHostChanged;
        byte[]? characters = ReadRom(CharacterRomFile, CharacterRomLength);
        HasCharacterRom = characters is not null;
        _font = CreateFont(characters);

        byte[]? level2 = ReadRom(Level2RomFile, Trs80Machine.RomLength);
        SelectedProfile = Trs80Profile.All.Single(p => p.NeedsLevel2Rom == (level2 is not null));
        _machine = Trs80Machine.Create(level2 ?? Trs80DemoRom.Create(), RamKb, _cassette, _disk);
        // Register last: MediaLocks may ask MediaInUse from another thread as soon as we are listed, and it reads _disk.
        MediaLocks.Register(this); // asked about media only, which is empty until one is inserted
    }

    public Trs80Profile SelectedProfile { get; private set; }

    /// <summary>RAM from $4000. Changing it power cycles the machine.</summary>
    public int RamKb { get; private set; } = Trs80Machine.DefaultRamKb;

    /// <summary>Without it there are no drives, no 40 Hz clock and at most 16 KiB. Changing it power cycles.</summary>
    public bool HasExpansionInterface { get; private set; } = true;

    /// <summary>RAM sizes the current hardware can hold.</summary>
    public IReadOnlyList<int> AvailableRamSizes => HasExpansionInterface ? Trs80Machine.RamSizesKb : RamWithoutInterface;

    public bool HasCharacterRom { get; }

    /// <summary>True when the user's Level II ROM can be used.</summary>
    public bool HasLevel2Rom => ReadRom(Level2RomFile, Trs80Machine.RomLength) is not null;

    public int FrameWidth => 64 * _font.GlyphWidth;

    public int FrameHeight => Trs80Video.Rows * _font.GlyphHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public int ClockHz => Trs80Machine.ClockHz;

    public int AudioSampleRate => _cassette.SampleRate;

    public bool HasAudioStream => _cassette.HasAudioStream;

    public void SetAudioEnabled(bool enabled) => _cassette.SetAudioEnabled(enabled);

    public int ReadAudioSamples(Span<short> destination) => _cassette.ReadSamples(destination);

    public string CpuArchitecture => "Zilog Z80";

    public long TotalCycles { get; private set; }

    public bool BreakpointHit { get; private set; }

    public string SelectedProfileId => SelectedProfile.Id;

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. Trs80Profile.All.Select(p => new EmulatorProfileInfo(p.Id, p.DisplayName))];

    public bool SelectProfile(string profileId)
    {
        if (Trs80Profile.FindById(profileId) is not { } profile || LoadFirmware(profile) is not { } rom)
        {
            return false;
        }

        lock (_sync)
        {
            ReplaceUnsafe(profile, rom, RamKb);
        }

        return true;
    }

    public bool SetRamKb(int ramKb)
    {
        if (!AvailableRamSizes.Contains(ramKb) || LoadFirmware(SelectedProfile) is not { } rom)
        {
            return false;
        }

        lock (_sync)
        {
            ReplaceUnsafe(SelectedProfile, rom, ramKb);
        }

        return true;
    }

    public bool Configure(string profileId, int ramKb, bool expansion)
    {
        if (!Trs80Machine.RamSizesKb.Contains(ramKb) || (!expansion && ramKb > Trs80Machine.MaximumRamWithoutInterfaceKb)
            || Trs80Profile.FindById(profileId) is not { } profile || LoadFirmware(profile) is not { } rom) return false;
        lock (_sync)
        {
            if (SelectedProfile == profile && RamKb == ramKb && HasExpansionInterface == expansion) return true;
            HasExpansionInterface = expansion;
            ReplaceUnsafe(profile, rom, ramKb);
        }
        return true;
    }

    /// <summary>
    /// Connects or removes the Expansion Interface and power cycles. Removing it leaves at most 16 KiB; the drives
    /// and their disks stay with the interface.
    /// </summary>
    public bool SetExpansionInterface(bool present)
    {
        if (present == HasExpansionInterface)
        {
            return true;
        }

        if (LoadFirmware(SelectedProfile) is not { } rom)
        {
            return false;
        }

        lock (_sync)
        {
            HasExpansionInterface = present;
            ReplaceUnsafe(SelectedProfile, rom, present ? RamKb : Math.Min(RamKb, Trs80Machine.MaximumRamWithoutInterfaceKb));
        }

        return true;
    }

    /// <summary>Fits or removes the drive at position 0-3 and power cycles. A removed drive loses its disk.</summary>
    public bool SetDriveConnected(int drive, bool connected)
    {
        if (!IsDrive(drive) || !HasExpansionInterface)
        {
            return false;
        }

        if (_disk.IsConnected(drive) == connected)
        {
            return true;
        }

        if (LoadFirmware(SelectedProfile) is not { } rom)
        {
            return false;
        }

        lock (_sync)
        {
            _disk.SetConnected(drive, connected);
            ReplaceUnsafe(SelectedProfile, rom, RamKb);
        }

        return true;
    }

    public void PowerCycle()
    {
        // The ROM file may have disappeared since the profile was chosen; the running machine is kept then.
        if (LoadFirmware(SelectedProfile) is not { } rom)
        {
            Reset();
            return;
        }

        lock (_sync)
        {
            ReplaceUnsafe(SelectedProfile, rom, RamKb);
        }
    }

    /// <summary>The RESET button (NMI): RAM survives; keys not pressed yet are dropped.</summary>
    public void Reset()
    {
        lock (_sync)
        {
            _machine.Keyboard.Reset();
            _machine.PressResetButton();
            BreakpointHit = false;
            _version++;
        }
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
                long cycles = _breakpoints.Count > 0
                    ? _machine.Machine.RunInstruction()
                    : _machine.Machine.Run(Math.Min(SliceCycles, budget - executed), CancellationToken.None).CyclesExecuted;
                if (cycles <= 0)
                {
                    break;
                }

                executed += cycles;
                BreakpointHit = _breakpoints.Contains((ushort)_machine.Machine.Cpu.ProgramCounter);
            }

            TotalCycles += executed;
            _version++;
            return BreakpointHit;
        }
    }

    public void StepInstruction()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            TotalCycles += _machine.Machine.RunInstruction();
            _version++;
        }
    }

    /// <summary>
    /// Queues key presses. Return, backspace (left arrow), arrows, Escape (BREAK) and form feed (CLEAR) are keys;
    /// characters without a key are skipped. A text that does not fit is refused as a whole.
    /// </summary>
    public bool TypeText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        char[] keys = [.. text
            .Replace("\r\n", "\r", StringComparison.Ordinal)
            .Replace('\n', '\r')
            .Where(Trs80Keyboard.CanType)];
        lock (_sync)
        {
            if (keys.Length == 0 || _machine.Keyboard.Pending.Count + keys.Length > Trs80Keyboard.Capacity)
            {
                return false;
            }

            foreach (char key in keys)
            {
                _ = _machine.Keyboard.TryEnqueueInput(key);
            }

            return true;
        }
    }

    public string ReadScreenText()
    {
        lock (_sync)
        {
            return _machine.Video.ReadText();
        }
    }

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != FrameWidth * FrameHeight)
        {
            throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        }

        Span<byte> cells = stackalloc byte[64 * Trs80Video.Rows];
        int columns;
        lock (_sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            columns = _machine.Video.Columns;
            _machine.Video.CopyVisibleCells(cells[..(columns * Trs80Video.Rows)]);
        }

        Render(cells, columns, bgra);
        return true;
    }

    /// <summary>Puts a WAV tape into the recorder. With <paramref name="writable"/> a missing file is created.</summary>
    public void InsertTape(string path, bool writable)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (!string.Equals(Path.GetExtension(path), ".wav", StringComparison.OrdinalIgnoreCase))
        {
            throw new InvalidDataException("Only WAV tapes are supported.");
        }

        if (File.Exists(path) && new FileInfo(path).Length > MaxTapeFileBytes)
        {
            throw new InvalidDataException("The tape file is too large.");
        }

        lock (MediaLocks.Sync)
        lock (_sync)
        {
            MediaLocks.Claim(this, "tape", path, writable);
            _cassette.Deck.Stop();
            _cassette.Deck.Insert(path, writable);
        }
    }

    private static string DiskSlot(int drive) => string.Create(System.Globalization.CultureInfo.InvariantCulture, $"disk-{drive}");

    IReadOnlyList<MediaUse> IMediaHolder.MediaInUse
    {
        get
        {
            lock (_sync)
            {
                List<MediaUse> media = [];
                for (int drive = 0; drive < Trs80ExpansionInterface.DriveCount; drive++)
                {
                    if (_disk.Drives[drive].ImagePath is { } path)
                    {
                        media.Add(new MediaUse(DiskSlot(drive), path, _disk.Drives[drive].IsWritable));
                    }
                }

                if (_cassette.Deck.ImagePath is { } tape)
                {
                    media.Add(new MediaUse("tape", tape, _cassette.Deck.IsWritable));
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
    }

    /// <summary>play, record, stop, rewind or eject. False when there is no tape or the action is unknown.</summary>
    /// <exception cref="InvalidOperationException">Recording on a protected or foreign-format tape.</exception>
    public bool ControlTape(string action)
    {
        lock (_sync)
        {
            CassetteDeck deck = _cassette.Deck;
            if (!deck.HasTape)
            {
                return false;
            }

            switch (action?.ToUpperInvariant())
            {
                case "PLAY":
                    deck.Play();
                    return true;
                case "RECORD":
                    deck.Record();
                    return deck.Mode == CassetteMode.Recording;
                case "STOP":
                    deck.Stop();
                    return true;
                case "REWIND":
                    deck.Rewind();
                    return true;
                case "EJECT":
                    deck.Stop();
                    deck.Eject();
                    return true;
                default:
                    return false;
            }
        }
    }

    public Trs80TapeStatus ReadTapeStatus()
    {
        lock (_sync)
        {
            CassetteDeck deck = _cassette.Deck;
            return new Trs80TapeStatus(deck.ImageName, deck.Mode, deck.Position, deck.Length, deck.IsWritable);
        }
    }

    /// <summary>Inserts a JV1 or .dmk image, write protected.</summary>
    /// <exception cref="InvalidOperationException">There is no drive at that position.</exception>
    public void InsertDisk(string path, int drive)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (!IsDrive(drive) || !HasExpansionInterface)
            {
                throw new InvalidOperationException("There is no drive at that position.");
            }

            MediaLocks.Claim(this, DiskSlot(drive), path, writable: false); // inserted write protected
            _disk.Insert(path, drive);
        }
    }

    public bool EjectDisk(int drive)
    {
        lock (_sync)
        {
            if (!IsDrive(drive) || !HasExpansionInterface || !_disk.Drives[drive].HasDisk)
            {
                return false;
            }

            _disk.Drives[drive].Eject();
            return true;
        }
    }

    /// <summary>The write protect tab. False when there is no disk or the image cannot be written (DMK).</summary>
    public bool SetDiskWritable(int drive, bool writable)
    {
        lock (MediaLocks.Sync)
        lock (_sync)
        {
            if (writable && IsDrive(drive) && _disk.Drives[drive].ImagePath is { } path)
            {
                MediaLocks.Claim(this, DiskSlot(drive), path, writable: true);
            }

            return IsDrive(drive) && HasExpansionInterface && _disk.Drives[drive].HasDisk && _disk.Drives[drive].SetWritable(writable);
        }
    }

    /// <summary>What the computer sees at a drive position; without the interface there is nothing.</summary>
    public Trs80DiskStatus ReadDiskStatus(int drive)
    {
        lock (_sync)
        {
            return IsDrive(drive) && HasExpansionInterface && _disk.IsConnected(drive)
                ? new Trs80DiskStatus(_disk.Drives[drive].ImageName, _disk.Drives[drive].IsWritable, true)
                : new Trs80DiskStatus(null, false, false);
        }
    }

    private static bool IsDrive(int drive) => drive is >= 0 and < Trs80ExpansionInterface.DriveCount;

    public IReadOnlyList<CpuRegisterSnapshot> ReadRegisters()
    {
        lock (_sync)
        {
            return Z80Registers.Read(((IDebuggableCpu)_machine.Machine.Cpu).GetRegister);
        }
    }

    public string? FormatRegisters(IReadOnlyList<CpuRegisterSnapshot> registers) => Z80Registers.Format(registers);

    public byte[] ReadMemory(uint address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        lock (_sync)
        {
            byte[] data = new byte[length];
            for (int i = 0; i < length; i++)
            {
                data[i] = _machine.Peek(unchecked((ushort)(address + i)));
            }

            return data;
        }
    }

    public string DisassembleAt(uint address, int instructionCount)
    {
        lock (_sync)
        {
            return DisassemblerZ80.Disassemble(_machine.Peek, (ushort)address, instructionCount);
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
            return [.. _breakpoints.Order().Select(static address => (uint)address)];
        }
    }

    public byte[] SaveState()
    {
        lock (_sync)
        {
            byte[] ram = new byte[_machine.RamKb * 1024];
            for (int i = 0; i < ram.Length; i++)
            {
                ram[i] = _machine.Machine.Bus.Read((uint)(Trs80Machine.RamStart + i));
            }

            return JsonSerializer.SerializeToUtf8Bytes(new Trs80SaveState(
                SaveStateVersion, SelectedProfile.Id, TotalCycles, _machine.Machine.Cpu.Capture(), ram,
                _machine.Video.Memory.ToArray(), _cassette.Latch, new string([.. _machine.Keyboard.Pending]),
                _machine.HasExpansionInterface));
        }
    }

    /// <summary>Restores a state. The running machine is replaced only after the whole file was accepted.</summary>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        if (data.Length > MaxStateFileBytes)
        {
            throw new InvalidDataException("The save state file is too large.");
        }

        try
        {
            Trs80SaveState? state = JsonSerializer.Deserialize<Trs80SaveState>(data);
            if (state is not { Version: SaveStateVersion, Cpu: not null, PendingKeys: not null }
                || state.Video is not { Length: Trs80Video.MemoryLength }
                || state.Ram is null
                || !Trs80Machine.RamSizesKb.Any(kb => kb * 1024 == state.Ram.Length)
                || (!state.ExpansionInterface && state.Ram.Length > Trs80Machine.MaximumRamWithoutInterfaceKb * 1024)
                || state.PendingKeys.Length > Trs80Keyboard.Capacity
                || state.TotalCycles < 0
                || Trs80Profile.FindById(state.ProfileId) is not { } profile
                || LoadFirmware(profile) is not { } rom)
            {
                throw new InvalidDataException("Not a usable TRS-80 save state.");
            }

            // Restore into a throwaway machine first: creating one on the shared tape and disk would reset them.
            _ = Restore(state, rom, null, null);

            lock (_sync)
            {
                _machine = Restore(state, rom, _cassette, _disk);
                SelectedProfile = profile;
                RamKb = _machine.RamKb;
                HasExpansionInterface = _machine.HasExpansionInterface;
                TotalCycles = state.TotalCycles;
                BreakpointHit = false;
                _version++;
            }
        }
        catch (Exception ex) when (ex is JsonException or ArgumentException)
        {
            throw new InvalidDataException("Not a usable TRS-80 save state.", ex);
        }
    }

    private static Trs80Machine Restore(Trs80SaveState state, byte[] rom, Trs80CassettePort? cassette, Trs80ExpansionInterface? disk)
    {
        Trs80Machine machine = Trs80Machine.Create(rom, state.Ram.Length / 1024, cassette, disk, state.ExpansionInterface);
        for (int i = 0; i < state.Ram.Length; i++)
        {
            machine.Machine.Bus.Write((uint)(Trs80Machine.RamStart + i), state.Ram[i]);
        }

        machine.Video.Load(state.Video);
        machine.Cassette.Write(state.CassetteLatch);
        foreach (char key in state.PendingKeys)
        {
            _ = machine.Keyboard.TryEnqueueInput(key);
        }

        machine.Machine.Cpu.Restore(state.Cpu);
        return machine;
    }

    // Character generator: 128 glyphs of 8x12, leftmost dot in bit 0. Codes 128-255 are 2x3 block graphics made by
    // logic gates, not by the ROM, so they are generated here for either font.
    private static RasterGlyphFont CreateFont(byte[]? rom)
    {
        RasterGlyphFont fallback = BuiltInRetroFont.Instance;
        int height = rom is null ? fallback.GlyphHeight : 12;
        byte[] bitmap = new byte[256 * height];
        for (int code = 0; code < 256; code++)
        {
            for (int row = 0; row < height; row++)
            {
                int bits;
                if (code >= 128)
                {
                    int third = row * 3 / height;
                    bits = ((code & (1 << (third * 2))) != 0 ? 0xF0 : 0) | ((code & (2 << (third * 2))) != 0 ? 0x0F : 0);
                }
                else if (rom is null)
                {
                    bits = fallback.GetGlyphRows(code)[row];
                }
                else
                {
                    bits = 0;
                    for (int dot = 0; dot < 8; dot++)
                    {
                        bits |= (rom[(code * 12) + row] & (1 << dot)) != 0 ? 0x80 >> dot : 0;
                    }
                }

                bitmap[(code * height) + row] = (byte)bits;
            }
        }

        return new RasterGlyphFont("trs80-cg", "TRS-80 Model I", "8x12 character generator", CharacterRomFile, 8, height, 256, bitmap);
    }

    private static string? FindLocalRom(string fileName)
    {
        for (DirectoryInfo? directory = new(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            string candidate = Path.Combine(directory.FullName, "roms", "trs80-model-1", fileName);
            if (File.Exists(candidate))
            {
                return candidate;
            }
        }

        return null;
    }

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

    private byte[]? LoadFirmware(Trs80Profile profile)
    {
        var romSet = Trs80Configurations.RomSetFor(Trs80Configurations.For(profile, RamKb, HasExpansionInterface));
        return romSet.Files.Count == 0 ? Trs80DemoRom.Create() :
            ReadRom(System.IO.Path.GetFileName(romSet.Files[0].Paths[0]), Trs80Machine.RomLength);
    }

    private void ReplaceUnsafe(Trs80Profile profile, byte[] rom, int ramKb)
    {
        // Pulling the plug ends a recording; what was recorded goes to the file.
        try
        {
            _cassette.Deck.Stop();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // The file cannot be written right now. The recorder keeps the recording, so Stop can be retried.
        }

        var configuration = Trs80Configurations.For(profile, ramKb, HasExpansionInterface);
        _machine = Trs80Machine.Create(configuration, rom, _cassette, _disk);
        SelectedProfile = profile;
        RamKb = ramKb;
        TotalCycles = 0;
        BreakpointHit = false;
        _version++;
    }

    // A 32 column picture uses the same glyphs at double width.
    private void Render(ReadOnlySpan<byte> cells, int columns, Span<uint> bgra)
    {
        int width = FrameWidth;
        int scale = 64 / columns;
        for (int cell = 0; cell < columns * Trs80Video.Rows; cell++)
        {
            ReadOnlySpan<byte> glyph = _font.GetGlyphRows(cells[cell]);
            int left = cell % columns * _font.GlyphWidth * scale;
            int top = cell / columns * _font.GlyphHeight;
            for (int y = 0; y < _font.GlyphHeight; y++)
            {
                int offset = ((top + y) * width) + left;
                for (int x = 0; x < _font.GlyphWidth * scale; x++)
                {
                    bgra[offset + x] = (glyph[y] & (0x80 >> (x / scale))) != 0 ? Foreground : Background;
                }
            }
        }
    }
}
