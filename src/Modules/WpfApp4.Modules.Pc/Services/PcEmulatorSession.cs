using System.IO;
using System.Text;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.I80286;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Devices.Printers;
using WpfApp4.Emu.Machines.Pc;
using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;

namespace WpfApp4.Modules.Pc.Services;

/// <summary>
/// Thread-safe host of the IBM PC/XT: the machine is built from the selected profile and the ROM in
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
    public const string XtIdeRomFile = "XTIDE_UNIVERSAL_BIOS_r625_XT_300H.ROM";
    public const string RomFolder = "ibm-pc-5150";
    public const string AtRomFolder = "ibm-pc-at-5170";
    /// <summary>Option ROM karty EGA (C0000h). Bez niego BIOS AT zgłasza 401 i 162: konfiguracja mówi EGA, a karty nie ma.</summary>
    public const string EgaOptionRomFile = "ibm-ega-option.rom";
    public const string EgaRomFolder = "ibm-ega";
    /// <summary>Option ROM karty VGA (C0000h): Bochs LGPL VGABIOS 0.8a, wariant 8086/286. Lokalny plik, nie w repozytorium (licencja LGPL-2.1).</summary>
    public const string VgaOptionRomFile = "vgabios-lgpl-8086.bin";
    public const string VgaRomFolder = "ibm-vga";
    /// <summary>Font 8x16 tekstu VGA (CP437, 4096 B). Bez pliku tekst rysuje wbudowany font.</summary>
    public const string VgaFontFile = "VGA9.F16";
    private const int VgaFontLength = 256 * 16;
    private const int RomLength = 0x2000;
    private const int AtRomLength = 0x10000;
    private const int SliceCycles = 1024;
    private const int FinishSliceCycles = 65_536;
    private const uint Background = 0xFF000000;

    /// <summary>Resource keys of the errors a session reports (the view model shows them in the user's language).</summary>
    public const string ErrorNoMachine = "Pc_Error_NoMachine";
    public const string ErrorNoHardDisk = "Pc_Error_NoHardDisk";
    public const string ErrorReadOnlyFile = "Pc_Error_ReadOnlyFile";
    public const string ErrorNoVgaBios = "Pc_Error_NoVgaBios";

    private readonly Lock _sync = new();
    private readonly Func<string, string?> _findRom;
    private readonly string? _cmosDirectory;
    private readonly HashSet<ushort> _breakpoints = [];
    private PcFrameRenderer _renderer = new(BuiltInRetroFont.Instance);
    private readonly string?[] _floppyPaths = new string?[2];
    private readonly bool[] _floppyWritable = new bool[2];
    private readonly WavStreamRecorder _wavRecorder = new();
    private string? _hardDiskPath;
    private bool _hardDiskWritable;
    private bool _adLib, _soundBlaster, _covox, _gameJoystick;
    // Stan drążka trzymany przez MCP: przeżywa przebudowę maszyny (reset po włożeniu karty).
    private JoystickButtons _joystick;
    private PcProfile _profile = PcProfiles.Find(PcProfiles.DefaultId)!;
    private PcBuild? _build;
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
    {
        _findRom = findRom ?? throw new ArgumentNullException(nameof(findRom));
        _cmosDirectory = cmosDirectory;
        _printerHost = new PrinterHost(PrinterTransport.Centronics, AttachPrinter);
        _printerHost.Changed += OnPrinterHostChangedInternal;
        MediaLocks.Register(this);
    }

    /// <summary>The last media error as a resource key or a message; null after one that worked.</summary>
    public string? LastError { get; private set; }

    public int FrameWidth => ScreenWidth;

    public int FrameHeight => ScreenHeight;

    int IRasterMachineSession.FramesPerSecond => FramesPerSecond;

    public int ClockHz => (int)(_profile.IsAt ? PcAtMachine.ClockHz : PcMachine.ClockHz);

    public string CpuArchitecture => _profile.IsAt ? "Intel 80286" : "Intel 8088";

    /// <summary>The selected profile is the IBM PC/AT 5170 (80286, WD1003 hard disk on the board).</summary>
    public bool IsAt => _profile.IsAt;

    /// <summary>A hard disk C: can be mounted: the XT-IDE card, or the AT's own WD1003.</summary>
    public bool HasHardDisk => HasXtIde || _profile.IsAt;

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

    public IReadOnlyList<EmulatorProfileInfo> Profiles { get; } =
        [.. PcProfiles.All.Select(profile => new EmulatorProfileInfo(profile.Id, profile.DisplayName))];

    public string SelectedProfileId => _profile.Id;

    /// <summary>The selected profile's card, for the screen (monochrome or colour).</summary>
    public bool IsMonochrome => _profile.IsMonochrome;

    /// <summary>The BIOS file of the selected profile (XT: 8 KiB; AT: 64 KiB).</summary>
    public string BiosFileName => _profile.IsAt ? AtBiosFile : BiosFile;

    /// <summary>The folder under <c>roms/</c> the selected profile reads its files from.</summary>
    public string RomFolderName => _profile.IsAt ? AtRomFolder : RomFolder;

    /// <summary>Where the BIOS file goes, relative to <c>roms/</c>, for the screen's message.</summary>
    public string BiosLocation => $"{RomFolderName}/{BiosFileName}";

    /// <summary>Where the VGA option ROM goes, relative to <c>roms/</c>, for the screen's message (profile VGA only).</summary>
    public static string VgaBiosLocation => $"{VgaRomFolder}/{VgaOptionRomFile}";

    /// <summary>Whether the BIOS file of the selected profile is in <c>roms/</c>; without it no machine can start.</summary>
    public bool HasBios => RomAvailable(BiosFileName, BiosLength);

    public bool XtIdeRomAvailable => RomAvailable(XtIdeRomFile, RomLength);

    private int BiosLength => _profile.IsAt ? AtRomLength : RomLength;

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

    public bool IsRecordingWav => _wavRecorder.IsRecording;

    public void StartWavRecording(string filePath) => _wavRecorder.Start(filePath, AudioSampleRate);

    public string? StopWavRecording() => _wavRecorder.Stop();

    /// <summary>Fits or removes the AdLib card; the machine takes it at the next reset (view model).</summary>
    public void SetAdLib(bool fitted) => SetCard(ref _adLib, fitted);

    public void SetSoundBlaster(bool fitted) => SetCard(ref _soundBlaster, fitted);

    public void SetCovox(bool fitted) => SetCard(ref _covox, fitted);

    public void SetGameJoystick(bool fitted)
    {
        SetCard(ref _gameJoystick, fitted);
        if (!fitted) SetJoystick(JoystickButtons.None);
    }

    private void SetCard(ref bool field, bool fitted)
    {
        lock (_sync)
        {
            if (field == fitted) return;
            field = fitted;
            DisposeBuildUnsafe(); // BIOS wykrywa kartę przy starcie; następny krok buduje maszynę od nowa
        }
    }

    /// <summary>Sound samples for the host, 16-bit mono at <see cref="AudioSampleRate"/>; silence while no machine exists.</summary>
    public int ReadAudioSamples(Span<short> destination)
    {
        PcBuild? build;
        lock (_sync)
        {
            build = _build;
        }

        if (build is null)
        {
            destination.Clear();
            return 0;
        }

        int read = build.ReadSamples(destination);
        if (_wavRecorder.IsRecording) _wavRecorder.WriteSamples(destination[..read]);
        return read;
    }

    /// <summary>Holds the joystick state (port 1 only) and applies it to the game port of the running machine.</summary>
    public void SetJoystick(JoystickButtons buttons)
    {
        lock (_sync)
        {
            _joystick = buttons;
            _build?.Bus?.SetJoystick(1, buttons); // the AT has no game port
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

    /// <summary>Switches profile and builds the machine again; media stay in their drives.</summary>
    public bool SelectProfile(string profileId)
    {
        if (PcProfiles.Find(profileId) is not { } profile)
        {
            return false;
        }

        lock (_sync)
        {
            _profile = profile;
            DisposeBuildUnsafe();
            _ = EnsureBuiltUnsafe();
        }

        return true;
    }

    /// <summary>Switching on: the machine starts from scratch, RAM included.</summary>
    public void PowerCycle()
    {
        lock (_sync)
        {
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
    public void SetXtIde(bool fitted)
    {
        lock (_sync)
        {
            if (HasXtIde == fitted)
            {
                return;
            }

            HasXtIde = fitted;
            // Disposing the build releases the image the drive still holds; ejecting first would leave it open.
            DisposeBuildUnsafe();
            if (!fitted)
            {
                EjectHardDiskUnsafe();
            }
        }
    }

    public bool StepFrame()
    {
        lock (_sync)
        {
            BreakpointHit = false;
            if (!EnsureBuiltUnsafe())
            {
                return false;
            }

            var machine = _build!.Built.Machine;
            long budget = ClockHz / FramesPerSecond;
            long executed = 0;
            while (executed < budget && !BreakpointHit)
            {
                long cycles = _breakpoints.Count > 0
                    ? machine.RunInstruction()
                    : machine.Run(Math.Min(SliceCycles, budget - executed), CancellationToken.None).CyclesExecuted;
                if (cycles <= 0)
                {
                    break;
                }

                executed += cycles;
                BreakpointHit = _breakpoints.Contains(_build.InstructionPointer);
            }

            _totalCycles += executed;
            ServeSerialUnsafe();
            _version++;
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

    /// <summary>Presses (<paramref name="down"/>) or releases a key by its set 1 scan code (e.g. F1 = 0x3B).</summary>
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

    public bool TryRender(ref long lastVersion, Span<uint> bgra)
    {
        if (bgra.Length != ScreenWidth * ScreenHeight)
        {
            throw new ArgumentException("The buffer must hold one frame.", nameof(bgra));
        }

        lock (_sync)
        {
            if (lastVersion == _version)
            {
                return false;
            }

            lastVersion = _version;
            if (_build is null)
            {
                bgra.Fill(Background);
            }
            else
            {
                _renderer.Render(_build.Video, _profile.IsMonochrome, bgra);
            }

            return true;
        }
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

    /// <summary>Bytes from the memory of the first 64 KB (physical addresses); the 8088 has no disassembler yet, so these are raw bytes.</summary>
    public byte[] ReadMemory(ushort address, int length)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(length);
        byte[] bytes = new byte[length];
        lock (_sync)
        {
            if (_build is null)
            {
                return bytes;
            }

            for (int i = 0; i < length; i++)
            {
                bytes[i] = _build.Memory.Read((uint)(address + i) & 0xFFFF);
            }
        }

        return bytes;
    }

    public string DisassembleAt(ushort address, int instructionCount)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(instructionCount);
        const int bytesPerLine = 16;
        byte[] bytes = ReadMemory(address, Math.Min(instructionCount * 4, 0x1000));
        StringBuilder text = new();
        for (int offset = 0; offset < bytes.Length; offset += bytesPerLine)
        {
            _ = text.Append((ushort)(address + offset)).Append(':');
            for (int i = offset; i < Math.Min(offset + bytesPerLine, bytes.Length); i++)
            {
                _ = text.Append(' ').Append(bytes[i].ToString("X2", System.Globalization.CultureInfo.InvariantCulture));
            }

            _ = text.AppendLine();
        }

        return text.ToString();
    }

    public bool ToggleBreakpoint(ushort address)
    {
        lock (_sync)
        {
            if (_breakpoints.Remove(address))
            {
                return false;
            }

            return _breakpoints.Add(address);
        }
    }

    public void ClearBreakpoints()
    {
        lock (_sync)
        {
            _breakpoints.Clear();
        }
    }

    /// <summary>Breakpoints match the instruction pointer (IP), in any segment.</summary>
    public IReadOnlyList<ushort> GetBreakpoints()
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
    /// <exception cref="NotSupportedException">Zestaw ma kartę, której stanu nie ma jeszcze migawki (EGA, XT-IDE, dźwięk, LPT, port gier).</exception>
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
            return PcSaveState.Capture(_profile.Id, _totalCycles, _build.Built).Serialize();
        }
    }

    /// <summary>Wczytuje stan zapisany przez <see cref="SaveState"/>. Profil z pliku zmienia maszynę; media zostają w napędach.</summary>
    /// <exception cref="InvalidDataException">Plik nie jest stanem IBM PC albo nie pasuje do sprzętu. Maszyna wtedy startuje od zera.</exception>
    public void LoadState(byte[] data)
    {
        ArgumentNullException.ThrowIfNull(data);
        PcSaveState state = PcSaveState.Deserialize(data);
        if (PcProfiles.Find(state.ProfileId) is not { } profile)
        {
            throw new InvalidDataException($"Nieznany profil IBM PC w stanie: {state.ProfileId}.");
        }

        lock (_sync)
        {
            if (profile.Id != _profile.Id)
            {
                _profile = profile;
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
        lock (_sync)
        {
            DisposeBuildUnsafe();
        }

        _printerHost.Dispose();
        _wavRecorder.Dispose();
    }

    private bool RomAvailable(string fileName, int length) => _findRom(fileName) is { } path && new FileInfo(path).Length == length;

    /// <summary>Builds the machine unless it exists. False when the BIOS is missing (the screen stays blank).</summary>
    private bool EnsureBuiltUnsafe()
    {
        if (_build is not null)
        {
            return true;
        }

        byte[]? bios = ReadRom(BiosFileName, BiosLength);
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
        if (_profile.IsAt)
        {
            PcAtHardware atHardware = PcProfiles.AtHardware(_profile) with { AdLib = _adLib, SoundBlaster = _soundBlaster, CmosDirectory = _cmosDirectory };
            // Dysk C w CMOS 12h dopiero po włożeniu obrazu (InsertHardDisk); bez obrazu BIOS czeka na dysk i wiesza się w POST.
            ReadOnlyMemory<byte>? videoRom = null;
            if (vgaRom is not null) videoRom = vgaRom;
            else if (atHardware.EgaAdapter && ReadEgaOptionRom() is { } ega) videoRom = ega;
            built = PcAtMachine.Create(PcProfiles.ToMachineProfile(_profile), bios, atHardware, videoRom);
        }
        else
        {
            ReadOnlyMemory<byte> xtIdeRom = HasXtIde && ReadRom(XtIdeRomFile, RomLength) is { } xtIde ? xtIde : default;
            PcHardware hardware = PcProfiles.Hardware(_profile, HasXtIde) with
            {
                AdLib = _adLib,
                SoundBlaster = _soundBlaster,
                Covox = _covox,
                GameJoystick = _gameJoystick,
                Com1 = _com1,
                SerialMouse = _serialMouse,
                LptPrinter = _lptPrinter,
                Cassette = _cassette,
            };
            ReadOnlyMemory<byte> videoRom = vgaRom ?? [];
            built = PcMachine.Create(PcProfiles.ToMachineProfile(_profile), bios, hardware, videoRom, xtIdeRom);
        }

        _build = new PcBuild(built);
        _build.Bus?.SetJoystick(1, _joystick);
        ReattachMediaUnsafe();
        SyncFixedDiskTypeUnsafe(); // po podpięciu obrazu: typ CMOS 12h liczy się z jego geometrii
        ReattachTapeUnsafe();
        AttachPrinterToBuildUnsafe();
        return true;
    }

    private void DisposeBuildUnsafe()
    {
        if (_build is null)
        {
            return;
        }

        _build.Dispose();
        _build = null;
    }

    private bool UsesVga => _profile.Video == PcVideoCard.Vga;

    /// <summary>Font tekstu: <see cref="VgaFontFile"/> w profilu VGA, a w pozostałych przypadkach (i bez pliku) wbudowany 8x16.</summary>
    private RasterGlyphFont TextFont()
    {
        if (!UsesVga || ReadRom(VgaFontFile, VgaFontLength) is not { } bytes)
        {
            return BuiltInRetroFont.Instance;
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
            foreach (string folder in (ReadOnlySpan<string>)[RomFolder, AtRomFolder, EgaRomFolder, VgaRomFolder])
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

        public PcBuild(BuiltMachine built)
        {
            Built = built;
            _cpu86 = built.Machine.Cpu as Cpu8086;
            _cpu286 = built.Machine.Cpu as Cpu80286;
            Bus = built.Devices["bus"] as PcBus;
            At = built.Devices["bus"] as AtBus;
            Video = built.Devices["video"];
            Floppy = (FloppyDriveSet)built.Devices["floppy"];
            Fdc = Bus?.Fdc ?? At!.Fdc;
            Xt = built.Devices.GetValueOrDefault("hdc") as XtIdeController;
            HardDisk = Xt?.Drive ?? At?.HardDriveC;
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

        public IReadOnlyList<RegisterValue> Registers => _cpu86?.Registers ?? _cpu286!.Registers;

        public bool Halted => _cpu86?.Halted ?? _cpu286!.Halted;

        public ushort InstructionPointer => _cpu86?.InstructionPointer ?? _cpu286!.InstructionPointer;

        /// <summary>The AT has no state snapshot yet (its cards are not in <see cref="PcSaveState"/>); the XT answers from its bus.</summary>
        public bool SaveStateSupported => Bus?.SaveStateSupported ?? false;

        /// <summary>False when the key was not accepted: the AT's 8042 refuses keys while the keyboard is disabled or scanning is off.</summary>
        public bool SetKey(byte scanCode, bool down)
        {
            if (Bus is not null)
            {
                Bus.SetKey(scanCode, down);
                return true;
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

        public void Dispose() => HardDisk?.Dispose();
    }
}
