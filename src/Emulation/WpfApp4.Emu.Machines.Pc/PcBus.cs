using WpfApp4.Emu.Abstractions;
using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Abstractions.Configuration.Machines;
using WpfApp4.Emu.Cpu.I8086;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Magistrala IBM PC/XT: RAM, BIOS, CGA lub MDA, PIC 8259, PIT 8253, PPI 8255, DMA 8237, FDC 765, port POST (80h),
/// głośniczek (dźwięk do hosta), AdLib, Sound Blaster 2.0, Covox na LPT1, LPT1 i port gier (201h).
/// Pozostałe karty (COM/mysz, XT-IDE w module, EGA/VGA/MCGA, RTC, magnetofon) - patrz docs/import/t11-core.md, t12-cards.md.
/// </summary>
// perf-reviewed 2026-12-02: Read/Write/In/Out/Advance bez alokacji i bez LINQ (zmierzono Release, 10 M taktów: PcBus.Advance 0,3-0,5 ms w HEAD -> 1,5-2,5 ms z próbkowaniem głośniczka, które jest domyślnie włączone, ok. 1,2 ms na 10 M taktów; karty wyłączone to tylko sprawdzenia null; karty włączone 114-192 ms, głównie synteza OPL2 z Emu.Music.AdLib; alokacje tylko przy wzroście bufora PcSpeakerSound).
// perf-todo: T12.01-03 dodały gałęzie Hercules/EGA/XT-IDE w ReadMemory/WriteMemory/In/Out/Advance (sprawdzenia null i bool przy każdym dostępie, zero alokacji). Przed/po nie zmierzono tym samym sposobem (brak działającego benchmarku w tym kroku); do zrobienia przy T12.07 testem PcBusPerformance w Release.
// perf-reviewed 2026-12-22: Release Advance(6) × 10 M, MCGA 8 MHz, best of 5: 432.6 ms, 0 B; previous recorded MCGA series 450.8–451.5 ms on a different run.
public sealed class PcBus : IBus, IPortBus, IDevice, IJoystickInput, IAudioStreamAvailability, ICpuStallSource
{
    /// <summary>Port LPT1 (dane), na którym siedzi Covox.</summary>
    public const ushort Lpt1DataPort = 0x378;
    /// <summary>Domyślne zworki Sound Blastera z katalogu PcCards (port 220h, IRQ 7, DMA 1).</summary>
    public const int SoundBlasterPort = 0x220;
    public const int SoundBlasterIrq = 7;
    public const int SoundBlasterDmaChannel = 1;
    public const int Lpt1Irq = 7;
    /// <summary>Vertical retrace interrupt of the MCGA (IBM PS/2 Model 25 TR 1-71: IRQ2).</summary>
    public const int McgaIrq = 2;
    /// <summary>COM1: UART 8250 pod 3F8h–3FFh, IRQ 4.</summary>
    public const ushort Com1BasePort = 0x3F8;
    public const int Com1Irq = 4;
    /// <summary>COM2: UART 8250 pod 2F8h–2FFh, IRQ 3.</summary>
    public const ushort Com2BasePort = 0x2F8;
    public const int Com2Irq = 3;
    private const long MdaCharacterClockHz = 18_432 * 98;
    public const uint VideoStart = 0xB8000;
    public const uint MonochromeVideoStart = 0xB0000;
    public const uint BiosStart = 0xF0000;
    public const uint ConventionalMemoryEnd = 0xA0000;
    /// <summary>Option ROM karty EGA (C0000h–C7FFFh, 32 KiB po dopełnieniu).</summary>
    public const uint EgaBiosStart = 0xC0000;

    private readonly byte[] _ram;
    private readonly byte[] _bios;
    private readonly PcVideo _video;
    private readonly Pic8259 _pic;
    private readonly Pit8253 _pit;
    private readonly Ppi8255 _ppi;
    private readonly bool _ps2Planar;
    private readonly Crtc6545 _cgaCrtc;
    private readonly Crtc6545 _mdaCrtc;
    private readonly Dma8237 _dma = new();
    private readonly byte[] _dmaPage = new byte[4];
    // Porty z własnym IPortMapped.Ports (FDC); reszta to jawny przełącznik w In/Out.
    private readonly Dictionary<ushort, IPortMapped> _portMap = [];
    private readonly bool _mdaAdapterPresent;
    private readonly bool _herculesAdapterPresent;
    private readonly bool _atCompatibleFdc;
    private readonly SoundBlasterConfig? _soundBlasterConfiguration;
    private readonly PcSerialDevices _serialDevices;
    private readonly PcmMixer _audioMixer;
    private readonly byte[]? _egaBiosRom;
    private readonly ushort _lpt1DataPort;
    private readonly int _lpt1Irq;
    private readonly byte[]? _xtIdeRom;
    private readonly uint _xtIdeRomAddress;
    private Cpu8086? _cpu;
    private ICoprocessor8087? _fpu;
    private bool _nmiEnabled;
    // Zegar CPU maszyny. Układy (PIT, PPI, CRTC, UART, karty dźwiękowe) liczą na zegarze bazowym IBM PC 4,77 MHz (PcMachine.ClockHz),
    // więc przy innym zegarze CPU (PS/2 25/30: 8 MHz) Advance przelicza takty wymierną skalą, jak AtBus. Przy 4,77 MHz skala jest wyłączona.
    private readonly long _cpuClockHz;
    private readonly bool _scaleClock;
    private readonly PcBusTiming? _timing;
    private long _pcClockRemainder;
    private long _cgaClockRemainder;
    private long _mdaClockRemainder;
    // CRTC są widoczne tylko przez porty, więc ich takty zbieramy i nadrabiamy przy dostępie CPU do portu.
    private long _cgaPendingClocks;
    private long _mdaPendingClocks;
    private byte _cgaModeControl = 0x29;
    private byte _mdaModeControl = 0x29;

    public PcBus(ReadOnlySpan<byte> bios, PcVideo video, Pic8259 pic, Pit8253 pit, Ppi8255 ppi,
        Crtc6545 cgaCrtc, Crtc6545 mdaCrtc, int ramBytes, bool mdaAdapterPresent, bool herculesAdapterPresent = false,
        bool egaAdapterPresent = false, ReadOnlySpan<byte> egaBiosRom = default, bool xtIdePresent = false,
        ReadOnlySpan<byte> xtIdeRom = default, int xtIdeRomAddress = 0xC8000, bool adLibPresent = false, bool soundBlasterPresent = false,
        bool covoxPresent = false, bool lpt1Present = false, bool gameJoystickPresent = false, bool com1Present = false, bool serialMousePresent = false,
        bool lptPrinterPresent = false, bool vgaAdapterPresent = false, long cpuClockHz = PcMachine.ClockHz, bool atCompatibleFdc = false, bool mcgaPresent = false,
        SoundBlasterConfig? soundBlasterJumpers = null, PcPortConfig? com1Jumpers = null, PcPortConfig? lpt1Jumpers = null,
        bool com2Present = false, PcPortConfig? com2Jumpers = null, bool serialMouseOnCom2 = false, bool virtMousePresent = false, BoardTiming? timing = null,
        bool ps2Planar = false)
    {
        if (mcgaPresent && (egaAdapterPresent || mdaAdapterPresent || herculesAdapterPresent))
            throw new ArgumentException("MCGA (PS/2 25/30) is the only video adapter; it excludes EGA, VGA, MDA and Hercules.", nameof(mcgaPresent));
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(cpuClockHz);
        if (vgaAdapterPresent && !egaAdapterPresent) throw new ArgumentException("Karta VGA zastępuje EGA; wymaga egaAdapterPresent.", nameof(vgaAdapterPresent));
        if (covoxPresent && lptPrinterPresent) throw new ArgumentException("Covox i drukarka LPT1 dzielą jeden port 378h; wybierz jedno.");
        if (serialMousePresent && !(serialMouseOnCom2 ? com2Present : com1Present))
            throw new ArgumentException(serialMouseOnCom2 ? "Mysz szeregowa wymaga COM2." : "Mysz szeregowa wymaga COM1.", nameof(serialMousePresent));
        ArgumentOutOfRangeException.ThrowIfLessThan(ramBytes, 16 * 1024);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ramBytes, (int)ConventionalMemoryEnd);
        if (bios.Length != 0x10000) throw new ArgumentException("BIOS PC musi mieć 64 KiB.", nameof(bios));
        if (!egaBiosRom.IsEmpty)
        {
            if (!egaAdapterPresent && !mcgaPresent) throw new ArgumentException("Option ROM EGA wymaga karty EGA.", nameof(egaBiosRom));
            if (egaBiosRom.Length != 0x8000) throw new ArgumentException("Option ROM EGA musi mieć 32 KiB (po dopełnieniu).", nameof(egaBiosRom));
            _egaBiosRom = egaBiosRom.ToArray();
        }
        _cpuClockHz = cpuClockHz;
        _scaleClock = cpuClockHz != PcMachine.ClockHz;
        _timing = timing is null ? null : new PcBusTiming(timing, cpuClockHz);
        _ram = new byte[ramBytes];
        _bios = bios.ToArray();
        _video = video;
        _pic = pic;
        _pit = pit;
        _ppi = ppi;
        _ps2Planar = ps2Planar;
        _cgaCrtc = cgaCrtc;
        _video.AttachCgaCrtc(cgaCrtc);
        _mdaCrtc = mdaCrtc;
        _mdaAdapterPresent = mdaAdapterPresent;
        _herculesAdapterPresent = herculesAdapterPresent;
        _atCompatibleFdc = atCompatibleFdc;
        _soundBlasterConfiguration = soundBlasterPresent ? soundBlasterJumpers ?? new SoundBlasterConfig() : null;
        if (_soundBlasterConfiguration?.Model == SoundBlasterModel.Sb16)
            throw new ArgumentException("Sound Blaster 16 requires an AT DMA controller.", nameof(soundBlasterJumpers));
        Post = new PostCodePort();
        Fdc = new Fdc765(new FloppyDma(this, 2), () => _pic.RequestIrq(6), cpuClockHz, atCompatibleFdc);
        MapPorts(Fdc);
        _video.ConfigureHercules(herculesAdapterPresent);
        if (mdaAdapterPresent || herculesAdapterPresent) _video.SelectAdapter(true);
        if (egaAdapterPresent)
        {
            Ega = vgaAdapterPresent ? new VgaAdapter(ReadCgaStatus) : new EgaAdapter(ReadCgaStatus);
            MapPorts(Ega);
        }
        if (mcgaPresent)
        {
            Mcga = new McgaAdapter(() => _pic.RequestIrq(McgaIrq));
            MapPorts(Mcga);
        }
        _noMdaPorts = egaAdapterPresent || mcgaPresent;
        if (xtIdePresent)
        {
            XtIde = new XtIdeController(PcMachine.ClockHz);
            MapPorts(XtIde);
        }
        if (!xtIdeRom.IsEmpty)
        {
            if (!xtIdePresent) throw new ArgumentException("Option ROM XT-IDE wymaga karty XT-IDE.", nameof(xtIdeRom));
            // Okno zworki „rom” (PcCards.Hdc): 8 KiB, wyrównane do 2 KiB, w C8000h–E0000h; BIOS skanuje sloty co 2 KiB.
            if (xtIdeRomAddress is < 0xC8000 or > 0xE0000 || xtIdeRomAddress % 0x800 != 0)
                throw new ArgumentOutOfRangeException(nameof(xtIdeRomAddress), "Option ROM XT-IDE musi zaczynać się w C8000h–E0000h, wyrównany do 2 KiB.");
            if (xtIdeRom.Length > 0x2000) throw new ArgumentException("Option ROM XT-IDE mieści się w oknie 8 KiB.", nameof(xtIdeRom));
            _xtIdeRom = xtIdeRom.ToArray();
            _xtIdeRomAddress = (uint)xtIdeRomAddress;
        }

        var lptBase = (ushort)(lpt1Jumpers?.BasePort ?? Lpt1DataPort);
        var lptIrq = lpt1Jumpers?.Irq ?? Lpt1Irq;
        _lpt1Irq = lptIrq;
        _lpt1DataPort = lptBase;
        var comBase = (ushort)(com1Jumpers?.BasePort ?? Com1BasePort);
        var comIrq = com1Jumpers?.Irq ?? Com1Irq;
        var com2Base = (ushort)(com2Jumpers?.BasePort ?? Com2BasePort);
        var com2Irq = com2Jumpers?.Irq ?? Com2Irq;

        Speaker = new PcSpeaker(pit, ppi);
        SpeakerSound = new PcSpeakerSound(Speaker, PcMachine.ClockHz);
        if (soundBlasterPresent)
        {
            var sb = _soundBlasterConfiguration!;
            SoundBlaster = new SoundBlaster(sb.BasePort, PcMachine.ClockHz, new SoundBlasterDma(this, sb.Dma),
                () => _pic.RequestIrq(sb.Irq));
            MapPorts(SoundBlaster);
            AdLib = SoundBlaster; // SB 2.0 zawiera OPL2 pod 388h, więc drugiej karty AdLib nie ma
        }
        else if (adLibPresent)
        {
            AdLib = new AdLibOpl2(PcMachine.ClockHz);
            MapPorts(AdLib);
        }
        if (covoxPresent || lpt1Present || lptPrinterPresent)
        {
            Lpt1 = new ParallelPort(() => _pic.RequestIrq(lptIrq), lptBase);
            MapPorts(Lpt1);
        }
        if (covoxPresent) Covox = new Covox(PcMachine.ClockHz); // Covox leży na LPT1 i podsłuchuje zatrzask danych
        _audioMixer = new PcmMixer(0, SpeakerSound, AdLib, Covox);
        if (lptPrinterPresent) LptPrinter = new PcLptPrinter(Lpt1!);
        if (com1Present)
        {
            Com1 = new Uart8250(() => _pic.RequestIrq(comIrq), PcMachine.ClockHz, comBase);
            MapPorts(Com1);
        }
        if (com2Present)
        {
            Com2 = new Uart8250(() => _pic.RequestIrq(com2Irq), PcMachine.ClockHz, com2Base);
            MapPorts(Com2);
        }
        if (serialMousePresent)
        {
            var mousePort = serialMouseOnCom2 ? Com2! : Com1!;
            // The mouse is the far end of its port's cable: it talks at its own fixed format, 1200 7N1.
            SerialMouse = new MicrosoftSerialMouse(mousePort, PcMachine.ClockHz);
            mousePort.FarSettings = MicrosoftSerialMouse.Format;
        }
        _serialDevices = new PcSerialDevices(Com1, comIrq, Com2, com2Irq, SerialMouse, serialMouseOnCom2);
        if (gameJoystickPresent)
        {
            GamePort = new PcGamePort(PcMachine.ClockHz);
            MapPorts(GamePort);
        }
        if (virtMousePresent)
        {
            VirtMouse = new VirtualAbsoluteMouse();
            MapPorts(VirtMouse);
        }

        _pit.ChannelOutputChanged += OnTimerOutputChanged;
        _ppi.ScanCodeConsumed += OnScanCodeConsumed;
        _ppi.KeyboardResetCompleted += OnScanCodeConsumed;
        _ppi.Timer2GateChanged += OnTimer2GateChanged;
        _ppi.SetPortCInput(5, _pit.Channel2Output);
        ConfigureCrtc(_cgaCrtc, mono: false);
        ConfigureCrtc(_mdaCrtc, mono: true);
    }

    public string Name => "IBM PC/XT bus";
    /// <summary>Zegar CPU w Hz (4 772 727 w IBM PC/XT, 8 MHz w PS/2 Model 25/30).</summary>
    public long CpuClockHz => _cpuClockHz;

    /// <summary>IBM 5150 routes the 8087 interrupt through the NMI gate (port A0h bit 7).</summary>
    public void AttachCoprocessor(ICoprocessor8087 fpu)
    {
        ArgumentNullException.ThrowIfNull(fpu);
        if (_fpu is not null) _fpu.UnmaskedErrorRaised -= OnFpuError;
        _fpu = fpu;
        fpu.UnmaskedErrorRaised += OnFpuError;
    }

    private void OnFpuError()
    {
        if (_nmiEnabled) _cpu?.RaiseNmi();
    }
    /// <summary>Kontroler dyskietek 765 (IRQ 6, DMA 2).</summary>
    public Fdc765 Fdc { get; }
    /// <summary>Karta EGA (null, gdy zainstalowano CGA/MDA/Hercules).</summary>
    public EgaAdapter? Ega { get; }

    /// <summary>Video subsystem of the PS/2 Model 25/30 (A0000h and B8000h windows, ports 3C6h-3C9h and 3D4h-3DFh); null on every other computer.</summary>
    public McgaAdapter? Mcga { get; }

    // EGA and MCGA have no MDA ports (3B4h/3B5h/3BAh read 0xFF).
    private readonly bool _noMdaPorts;
    /// <summary>Kontroler dysku twardego XT-IDE (null, gdy maszyna jej nie ma).</summary>
    public XtIdeController? XtIde { get; }
    /// <summary>Port diagnostyczny 80h (kody POST z BIOS-u).</summary>
    public PostCodePort Post { get; }
    /// <summary>Głośniczek 8253/8255 (stan dla hosta, <see cref="ISpeakerSource"/>).</summary>
    public PcSpeaker Speaker { get; }
    /// <summary>Głośniczek jako strumień PCM do hosta.</summary>
    public PcSpeakerSound SpeakerSound { get; }
    /// <summary>Układ FM (OPL2) pod 388h/389h: osobna karta AdLib albo - gdy jest Sound Blaster - ta sama instancja co <see cref="SoundBlaster"/>.</summary>
    public AdLibOpl2? AdLib { get; }
    /// <summary>Sound Blaster 2.0 (220h, IRQ 7, DMA 1); null, gdy karty nie ma.</summary>
    public SoundBlaster? SoundBlaster { get; }
    /// <summary>Covox Speech Thing na LPT1; null, gdy karta nie jest w komputerze.</summary>
    public Covox? Covox { get; }
    /// <summary>Karta szeregowa COM1 (3F8h, IRQ 4); null, gdy karty nie ma. Jej łącze obsługuje <see cref="Uart8250"/> jako <c>ISerialMachinePort</c>.</summary>
    public Uart8250? Com1 { get; }
    /// <summary>Druga karta szeregowa COM2 (2F8h, IRQ 3); null, gdy karty nie ma.</summary>
    public Uart8250? Com2 { get; }

    /// <summary>Mysz Microsoft na COM1; null, gdy nie jest podłączona.</summary>
    public MicrosoftSerialMouse? SerialMouse { get; }

    /// <summary>Drukarka na LPT1; null, gdy nie jest podłączona.</summary>
    public PcLptPrinter? LptPrinter { get; }

    /// <summary>Magnetofon na złączu DIN; ustawia <see cref="PcMachine"/>, bo potrzebuje PPI i PIT.</summary>
    public CassetteDeck? Cassette { get; set; }

    /// <summary>Port równoległy LPT1 (378h, IRQ 7); null, gdy LPT1 nie jest w komputerze.</summary>
    public ParallelPort? Lpt1 { get; }
    /// <summary>Port gier (201h); null, gdy karty nie ma (odczyt wtedy zwraca 0xFF).</summary>
    public PcGamePort? GamePort { get; }
    /// <summary>Wirtualna mysz absolutna (310h–317h); null, gdy nie jest zamontowana.</summary>
    public VirtualAbsoluteMouse? VirtMouse { get; }

    /// <summary>Głośniczek zawsze jest w komputerze, więc strumień audio istnieje zawsze.</summary>
    public bool HasAudioStream => true;

    public int SampleRate => PcSpeakerSound.OutputSampleRate;

    /// <summary>Port gier (joystick 1) albo zero portów, gdy karty nie ma.</summary>
    public int JoystickPorts => GamePort is null ? 0 : 1;

    /// <summary>Miks wyjścia audio: AdLib (z DSP Sound Blastera) tyczy tempo, do niego dochodzi głośniczek i Covox.</summary>
    public int ReadSamples(Span<short> destination) => _audioMixer.ReadSamples(destination);

    public long AudioUnderruns => _audioMixer.Underruns;

    public void SetJoystick(int port, JoystickButtons buttons)
    {
        if (GamePort is null || port != 1) return;
        GamePort.SetAxes((buttons & JoystickButtons.Right) != 0 ? short.MaxValue : (buttons & JoystickButtons.Left) != 0 ? short.MinValue : (short)0,
            (buttons & JoystickButtons.Down) != 0 ? short.MaxValue : (buttons & JoystickButtons.Up) != 0 ? short.MinValue : (short)0, 0, 0);
        GamePort.SetButtons((byte)((buttons & JoystickButtons.Fire) != 0 ? 1 : 0));
    }

    public JoystickButtons GetJoystick(int port) => GamePort is null || port != 1 ? JoystickButtons.None : GamePort.GetJoystick();

    public void AttachCpu(Cpu8086 cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    private void MapPorts(IPortMapped device)
    {
        foreach (var range in device.Ports)
        {
            for (var port = (int)range.Start; port <= range.End; port++)
                _portMap.TryAdd((ushort)port, device);
        }
    }

    /// <summary>Odczyt przez CPU.</summary>
    public byte Read(uint address) => ReadMemory(address);

    /// <summary>Zapis przez CPU.</summary>
    public void Write(uint address, byte value) => WriteMemory(address, value);

    private byte ReadMemory(uint address, bool fromDma = false)
    {
        address &= 0xFFFFF;
        if (Ega is not null && address is >= EgaAdapter.ApertureStart and < EgaAdapter.ApertureEnd) return Ega.ReadMemory(address);
        if (Mcga is not null && McgaAdapter.Owns(address)) return Mcga.ReadMemory(address);
        if (_egaBiosRom is not null && address - EgaBiosStart < (uint)_egaBiosRom.Length) return _egaBiosRom[address - EgaBiosStart];
        if (_xtIdeRom is not null && address - _xtIdeRomAddress < (uint)_xtIdeRom.Length) return _xtIdeRom[address - _xtIdeRomAddress];
        if (address is >= VideoStart and < VideoStart + PcVideo.MemorySize)
        {
            if (_mdaAdapterPresent || _herculesAdapterPresent) return 0xFF;
            if (!fromDma) _timing?.CgaAccess();
            return _video.Read(address - VideoStart);
        }
        if (_herculesAdapterPresent && address is >= MonochromeVideoStart and < MonochromeVideoStart + PcVideo.HerculesMemorySize)
            return _video.ReadHerculesMemory(address - MonochromeVideoStart);
        if (address is >= MonochromeVideoStart and < MonochromeVideoStart + PcVideo.MonochromeMemorySize)
            return _video.ReadMonochrome(address - MonochromeVideoStart);
        if (address >= BiosStart) return _bios[address - BiosStart];
        return address < _ram.Length ? _ram[address] : (byte)0xFF; // powyżej zainstalowanej pamięci magistrala jest pusta
    }

    private void WriteMemory(uint address, byte value, bool fromDma = false)
    {
        address &= 0xFFFFF;
        if (Ega is not null && address is >= EgaAdapter.ApertureStart and < EgaAdapter.ApertureEnd)
        {
            Ega.WriteMemory(address, value);
        }
        else if (Mcga is not null && McgaAdapter.Owns(address))
        {
            Mcga.WriteMemory(address, value);
        }
        else if (_egaBiosRom is not null && address - EgaBiosStart < (uint)_egaBiosRom.Length)
        {
            // Option ROM jest tylko do odczytu.
        }
        else if (address is >= VideoStart and < VideoStart + PcVideo.MemorySize && !_mdaAdapterPresent && !_herculesAdapterPresent && Ega is null)
        {
            if (!fromDma) _timing?.CgaAccess();
            _video.SelectAdapter(false, _cgaCrtc.StartAddress);
            _video.Write(address - VideoStart, value);
        }
        else if (_herculesAdapterPresent && address is >= MonochromeVideoStart and < MonochromeVideoStart + PcVideo.HerculesMemorySize)
        {
            _video.SelectAdapter(true, _mdaCrtc.StartAddress);
            _video.WriteHerculesMemory(address - MonochromeVideoStart, value);
        }
        else if (address is >= MonochromeVideoStart and < MonochromeVideoStart + PcVideo.MonochromeMemorySize)
        {
            _video.SelectAdapter(true, _mdaCrtc.StartAddress);
            _video.WriteMonochrome(address - MonochromeVideoStart, value);
        }
        else if (address < _ram.Length) _ram[address] = value;
    }

    public byte In(ushort port)
    {
        if ((_mdaAdapterPresent || _herculesAdapterPresent) && port is >= 0x3D0 and <= 0x3DF) return 0xFF;
        if (_portMap.TryGetValue(port, out var device)) return device.In(port);
        return port switch
        {
            <= 0x0F => _dma.In(port),
            >= 0x40 and <= 0x43 => _pit.In(port),
            0x20 or 0x21 => _pic.In(port),
            0x62 when _ps2Planar => (byte)((_pit.Channel2Output ? 0x20 : 0) | (XtIde is null ? 0x04 : 0) | (_fpu is not null ? 0x02 : 0)),
            0x63 when _ps2Planar => 0xFF,
            >= 0x60 and <= 0x63 => _ppi.In(port),
            0x80 => Post.In(port),
            0x81 => _dmaPage[2],
            0x82 => _dmaPage[3],
            0x83 => _dmaPage[1],
            0x87 => _dmaPage[0],
            // EGA nie ma portów MDA (3B4h/3B5h/3BAh): odczyt zwraca 0xFF (wpf-app PcBus.cs:378); MCGA też nie. Przed gałęziami MDA, żeby `when` wygrywało.
            0x3B4 or 0x3B5 or 0x3BA when _noMdaPorts => 0xFF,
            0x3D4 => SyncedCga().SelectedRegister,
            0x3B4 => SyncedMda().SelectedRegister,
            0x3D5 => SyncedCga().In(1),
            0x3B5 => SyncedMda().In(1),
            0x3DA => ReadCgaStatus(),
            // Hercules: bit 7 = 0 w czasie pionowego wygaszania (wpf-app PcBus.cs:379).
            0x3BA when _herculesAdapterPresent => (byte)(ReadMdaStatus() | (SyncedMda().VSync ? 0 : 0x80)),
            0x3BA => ReadMdaStatus(),
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        if ((_mdaAdapterPresent || _herculesAdapterPresent) && port is >= 0x3D0 and <= 0x3DF) return;
        if (Covox is not null && port == _lpt1DataPort) Covox.Write(value); // Covox podsłuchuje zatrzask danych LPT1 (zapis trafia też do LPT1)
        if (_portMap.TryGetValue(port, out var device))
        {
            device.Out(port, value);
            return;
        }
        switch (port)
        {
            case <= 0x0F: _dma.Out(port, value); break;
            case >= 0x40 and <= 0x43:
                _pit.Out(port, value);
                if ((port & 3) is 2 or 3) _ppi.SetPortCInput(5, _pit.Channel2Output);
                break;
            case 0x20 or 0x21: _pic.Out(port, value); break;
            case 0x60 or 0x62 or 0x63 when _ps2Planar: break;
            case 0x61 when _ps2Planar: _ppi.Out(port, (byte)(value & 0x33)); break;
            case >= 0x60 and <= 0x63: _ppi.Out(port, value); break;
            case 0x80: Post.Out(port, value); break;
            case 0xA0:
                var enabled = (value & 0x80) != 0;
                if (enabled && !_nmiEnabled && _fpu?.InterruptRequested == true) _cpu?.RaiseNmi();
                _nmiEnabled = enabled;
                break;
            case 0x81: _dmaPage[2] = (byte)(value & 0x0F); break;
            case 0x82: _dmaPage[3] = (byte)(value & 0x0F); break;
            case 0x83: _dmaPage[1] = (byte)(value & 0x0F); break;
            case 0x87: _dmaPage[0] = (byte)(value & 0x0F); break;
            case 0x3D8:
                SyncedCga();
                _cgaModeControl = (byte)(value & 0x3F);
                if ((_cgaModeControl & 1) != 0 && _cgaClockRemainder >= 8)
                {
                    _cgaCrtc.Advance(1);
                    _cgaClockRemainder -= 8;
                }
                _video.SetCgaMode(value);
                _video.SetCgaBlinkEnabled((_cgaModeControl & 0x20) != 0);
                _video.SetVideoEnabled(false, (_cgaModeControl & 0x08) != 0);
                break;
            case 0x3D9: _video.SetCgaColorSelect(value); break;
            // 3BFh: konfiguracja Hercules (bit 0 = grafika, bit 1 = strona 1), wpf-app PcBus.cs:424.
            case 0x3B4 or 0x3B5 or 0x3B8 when _noMdaPorts: break;
            case 0x3BF when _herculesAdapterPresent: _video.SetHerculesConfiguration(value); break;
            case 0x3B8:
                _mdaModeControl = (byte)(value & (_herculesAdapterPresent ? 0x2F : 0x2D));
                _video.SetHerculesMode(_herculesAdapterPresent && (_mdaModeControl & 0x02) != 0);
                _video.SelectAdapter(true, _mdaCrtc.StartAddress);
                _video.SetMonochromeBlinkEnabled((_mdaModeControl & 0x20) != 0);
                _video.SetVideoEnabled(true, (_mdaModeControl & 0x08) != 0);
                break;
            case 0x3D4 or 0x3D5:
                SyncedCga();
                _video.SelectAdapter(false);
                _cgaCrtc.Out((ushort)(port - 0x3D4), value);
                _video.SetStartAddress(_cgaCrtc.StartAddress);
                break;
            case 0x3B4 or 0x3B5:
                SyncedMda();
                _video.SelectAdapter(true);
                _mdaCrtc.Out((ushort)(port - 0x3B4), value);
                _video.SetStartAddress(_mdaCrtc.StartAddress);
                break;
        }
    }

    private Crtc6545 SyncedCga()
    {
        if (_cgaPendingClocks > 0) { var clocks = _cgaPendingClocks; _cgaPendingClocks = 0; _cgaCrtc.Advance(clocks); }
        return _cgaCrtc;
    }

    private Crtc6545 SyncedMda()
    {
        if (_mdaPendingClocks > 0) { var clocks = _mdaPendingClocks; _mdaPendingClocks = 0; _mdaCrtc.Advance(clocks); }
        return _mdaCrtc;
    }

    private byte ReadCgaStatus()
    {
        var crtc = SyncedCga();
        return (byte)(((_cgaModeControl & 0x08) == 0 || !crtc.DisplayEnable ? 0x01 : 0) | (crtc.VSync ? 0x08 : 0) | 0x04);
    }

    private byte ReadMdaStatus()
    {
        var crtc = SyncedMda();
        return (byte)((crtc.HSync ? 0x01 : 0) | ((_mdaModeControl & 0x08) != 0 && crtc.DisplayEnable ? 0x08 : 0));
    }

    /// <summary>Whether the installed devices can be captured without external side effects.</summary>
    public bool SaveStateSupported => (Ega is null || Ega.GetType() == typeof(EgaAdapter) || Ega.GetType() == typeof(VgaAdapter))
        && (SoundBlaster is not null
            ? SoundBlaster.GetType() == typeof(SoundBlaster)
            : AdLib is null || AdLib.GetType() == typeof(AdLibOpl2))
        && (_fpu is null || _fpu.GetType() == typeof(Fpu8087))
        && (LptPrinter is null || Covox is null)
        && _serialDevices.CanCaptureState;

    /// <summary>Migawka magistrali i wszystkich układów na niej (bez CPU). Wymaga bezczynnego FDC.</summary>
    public PcBusState CaptureState()
    {
        if (!SaveStateSupported) throw new NotSupportedException("Zestaw z AT FDC/80287/387, Sound Blaster, plikiem wyjściowym drukarki albo nieobsługiwanym zegarem nie ma jeszcze zapisu stanu.");
        return new PcBusState(_mdaAdapterPresent, (byte[])_ram.Clone(), (byte[])_dmaPage.Clone(), _cgaModeControl, _mdaModeControl,
            _cgaClockRemainder, _mdaClockRemainder, _cgaPendingClocks, _mdaPendingClocks,
            _video.CaptureState(), _pic.CaptureState(), _pit.CaptureState(), _ppi.CaptureState(), _dma.CaptureState(),
            _cgaCrtc.CaptureState(), _mdaCrtc.CaptureState(), Fdc.CaptureState(), Post.CaptureState(), XtIde?.CaptureState(),
            GamePort?.CaptureState(), Mcga?.CaptureState(), _pcClockRemainder, _cpuClockHz, Ega is VgaAdapter ? null : Ega?.CaptureState(), Covox?.CaptureState(), _lpt1DataPort, Lpt1?.CaptureState(),
            SoundBlaster is null ? AdLib?.CaptureState() : null, SoundBlaster?.CaptureState(), _soundBlasterConfiguration,
            Ega is VgaAdapter vga ? vga.CaptureState() : null, LptPrinter?.CaptureState(), (_fpu as Fpu8087)?.CaptureSnapshot(), _serialDevices.CaptureState(),
            VirtMouse?.CaptureState(), Lpt1 is null ? null : _lpt1Irq, Cassette?.CaptureState(), _atCompatibleFdc, CaptureFirmware(), SpeakerSound.CaptureState(), _timing?.CaptureState(), _nmiEnabled, _ps2Planar);
    }

    private PcFirmwareState CaptureFirmware() => new(HashRom(_bios)!, HashRom(_egaBiosRom), HashRom(_xtIdeRom),
        _xtIdeRomAddress, _mdaAdapterPresent, _herculesAdapterPresent);

    private static string? HashRom(byte[]? rom) => rom is null ? null : Convert.ToHexString(SHA256.HashData(rom));

    /// <summary>Przywraca stan z <see cref="CaptureState"/>. Zła konfiguracja lub długość RAM zgłasza <see cref="InvalidDataException"/>.</summary>
    public void RestoreState(PcBusState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (!SaveStateSupported) throw new NotSupportedException("Zestaw z AT FDC/80287/387, Sound Blaster, plikiem wyjściowym drukarki albo nieobsługiwanym zegarem nie ma jeszcze zapisu stanu.");
        if ((_timing is null) != (state.Timing is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji czasu magistrali.");
        if (state.Timing is not null) _timing!.ValidateState(state.Timing);
        if (state.Firmware is not null && state.Firmware != CaptureFirmware())
            throw new InvalidDataException("Stan pochodzi z innej konfiguracji BIOS-u lub karty wideo.");
        if (state.SpeakerSound is not null) PcSpeakerSound.ValidateState(state.SpeakerSound, PcMachine.ClockHz);
        if (state.Ps2Planar != _ps2Planar || (state.CpuClockHz == 0 ? PcMachine.ClockHz : state.CpuClockHz) != _cpuClockHz
            || (state.AtCompatibleFdc ?? false) != _atCompatibleFdc
            || state.PcClockRemainder < 0 || state.PcClockRemainder >= _cpuClockHz
            || (!_scaleClock && state.PcClockRemainder != 0))
            throw new InvalidDataException("Stan pochodzi z innej konfiguracji zegara lub kontrolera dyskietek.");
        _serialDevices.ValidateState(state.Serial);
        if ((Cassette is null) != (state.Cassette is null))
            throw new InvalidDataException("Stan pochodzi z innej konfiguracji magnetofonu.");
        if (state.Cassette is not null) Cassette!.ValidateState(state.Cassette);
        if ((VirtMouse is null) != (state.VirtMouse is null))
            throw new InvalidDataException("Stan pochodzi z innej konfiguracji myszy absolutnej.");
        if (state.VirtMouse is not null) VirtualAbsoluteMouse.ValidateState(state.VirtMouse);
        if (state.MdaAdapter != _mdaAdapterPresent) throw new InvalidDataException("Stan pochodzi z innej karty wideo (CGA/MDA).");
        if ((XtIde is null) != (state.XtIde is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji XT-IDE.");
        if ((GamePort is null) != (state.GamePort is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji portu gier.");
        if ((Mcga is null) != (state.Mcga is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji MCGA.");
        if ((Ega is EgaAdapter and not VgaAdapter) != (state.Ega is not null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji EGA.");
        if ((Ega is VgaAdapter) != (state.Vga is not null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji VGA.");
        if (state.Ega is not null) EgaAdapter.ValidateState(state.Ega);
        if (state.Vga is not null)
        {
            if (state.CpuClockHz != _cpuClockHz) throw new InvalidDataException("Stan VGA pochodzi z innego zegara CPU.");
            VgaAdapter.ValidateState(state.Vga);
        }
        if ((Covox is null) != (state.Covox is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji Covox.");
        if ((SoundBlaster is null && AdLib is not null) != (state.AdLib is not null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji AdLib.");
        if (state.AdLib is not null)
        {
            if (state.CpuClockHz != _cpuClockHz) throw new InvalidDataException("Stan YM3812 pochodzi z innego zegara CPU.");
            AdLibOpl2.ValidateState(state.AdLib, PcMachine.ClockHz);
        }
        if ((SoundBlaster is null) != (state.SoundBlaster is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji Sound Blastera.");
        if (state.SoundBlasterConfiguration != _soundBlasterConfiguration) throw new InvalidDataException("Stan pochodzi z innej konfiguracji zworek Sound Blastera.");
        if (state.SoundBlaster is not null)
        {
            if (state.SoundBlasterConfiguration != _soundBlasterConfiguration || state.CpuClockHz != _cpuClockHz)
                throw new InvalidDataException("Stan Sound Blastera pochodzi z innej konfiguracji lub zegara CPU.");
            SoundBlaster.ValidateState(state.SoundBlaster, _soundBlasterConfiguration!.BasePort, PcMachine.ClockHz);
        }
        if ((Lpt1 is null) != (state.Lpt1 is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji LPT.");
        if ((Lpt1 is null && state.Lpt1Irq is not null) || (Lpt1 is not null && (state.Lpt1Irq ?? Lpt1Irq) != _lpt1Irq))
            throw new InvalidDataException("Stan pochodzi z innej konfiguracji IRQ LPT.");
        if (state.Lpt1 is not null) ParallelPort.ValidateState(state.Lpt1, _lpt1DataPort);
        if ((LptPrinter is null) != (state.LptPrinter is null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji drukarki LPT.");
        if (state.LptPrinter is not null) PcLptPrinter.ValidateState(state.LptPrinter, LptPrinter!.CaptureBuffer is not null);
        if ((_fpu is Fpu8087) != (state.Fpu is not null)) throw new InvalidDataException("Stan pochodzi z innej konfiguracji koprocesora.");
        if (state.Fpu is not null)
        {
            if (state.CpuClockHz != _cpuClockHz) throw new InvalidDataException("Stan 8087 pochodzi z innego zegara CPU.");
            Fpu8087.ValidateSnapshot(state.Fpu);
        }
        if (state.Covox is not null)
        {
            if (state.CovoxDataPort != _lpt1DataPort || state.CpuClockHz != _cpuClockHz) throw new InvalidDataException("Stan Covox pochodzi z innej konfiguracji portu lub zegara.");
            Covox.ValidateState(state.Covox, PcMachine.ClockHz);
        }
        if (state.Mcga is not null)
        {
            if (state.CpuClockHz != _cpuClockHz) throw new InvalidDataException("Stan MCGA pochodzi z innego zegara CPU.");
            if (state.PcClockRemainder < 0 || state.PcClockRemainder >= _cpuClockHz || (!_scaleClock && state.PcClockRemainder != 0))
                throw new InvalidDataException("Stan MCGA ma nieprawidłową resztę zegara CPU.");
            McgaAdapter.ValidateState(state.Mcga);
        }
        if (state.Ram.Length != _ram.Length) throw new InvalidDataException("Stan ma inną wielkość pamięci RAM.");
        if (state.DmaPage.Length != _dmaPage.Length) throw new InvalidDataException("Stan DMA ma złą liczbę stron pamięci.");

        _video.RestoreState(state.Video); // sprawdza kartę (Hercules) przed zmianą czegokolwiek innego
        state.Ram.CopyTo(_ram, 0);
        state.DmaPage.CopyTo(_dmaPage, 0);
        _cgaModeControl = state.CgaModeControl;
        _mdaModeControl = state.MdaModeControl;
        _cgaClockRemainder = state.CgaClockRemainder;
        _mdaClockRemainder = state.MdaClockRemainder;
        _cgaPendingClocks = state.CgaPendingClocks;
        _mdaPendingClocks = state.MdaPendingClocks;
        _pit.RestoreState(state.Pit);
        _ppi.RestoreState(state.Ppi);
        _dma.RestoreState(state.Dma);
        _cgaCrtc.RestoreState(state.CgaCrtc);
        _mdaCrtc.RestoreState(state.MdaCrtc);
        Fdc.RestoreState(state.Fdc);
        Post.RestoreState(state.Post);
        if (state.XtIde is not null) XtIde!.RestoreState(state.XtIde);
        if (state.GamePort is not null) GamePort!.RestoreState(state.GamePort);
        _pcClockRemainder = state.PcClockRemainder;
        if (state.Timing is not null) _timing!.RestoreState(state.Timing);
        if (state.Mcga is not null) Mcga!.RestoreState(state.Mcga);
        if (state.Ega is not null) Ega!.RestoreState(state.Ega);
        if (state.Vga is not null) ((VgaAdapter)Ega!).RestoreState(state.Vga);
        if (state.Covox is not null)
        {
            Covox!.RestoreState(state.Covox);
        }
        if (state.Lpt1 is not null) Lpt1!.RestoreState(state.Lpt1);
        if (state.LptPrinter is not null) LptPrinter!.RestoreState(state.LptPrinter);
        if (state.Fpu is not null) ((Fpu8087)_fpu!).RestoreSnapshot(state.Fpu);
        if (state.AdLib is not null) AdLib!.RestoreState(state.AdLib);
        if (state.SoundBlaster is not null) SoundBlaster!.RestoreState(state.SoundBlaster);
        _serialDevices.RestoreState(state.Serial);
        if (state.VirtMouse is not null) VirtMouse!.RestoreState(state.VirtMouse);
        if (state.Cassette is not null) Cassette!.RestoreState(state.Cassette);
        if (state.SpeakerSound is not null) SpeakerSound.RestoreState(state.SpeakerSound);
        else SpeakerSound.Reset();
        _audioMixer.Reset();
        _pic.RestoreState(state.Pic);
        _nmiEnabled = state.NmiEnabled;
    }

    public void Reset()
    {
        _timing?.Reset();
        Array.Clear(_ram);
        _video.Reset();
        _video.ConfigureHercules(_herculesAdapterPresent);
        if (_mdaAdapterPresent || _herculesAdapterPresent) _video.SelectAdapter(true);
        _pic.Reset();
        _pit.Reset();
        _ppi.Reset();
        if (_ps2Planar)
        {
            _ppi.Out(3, 0x99);
            _ppi.PortAInput = 0;
        }
        _ppi.SetPortCInput(5, _pit.Channel2Output);
        _dma.Reset();
        Array.Clear(_dmaPage);
        Fdc.Reset();
        Ega?.Reset();
        Mcga?.Reset();
        XtIde?.Reset();
        Post.Reset();
        _pcClockRemainder = 0;
        _nmiEnabled = false;
        _fpu?.Reset();
        SpeakerSound.Reset();
        _audioMixer.Reset();
        AdLib?.Reset(); // SB: także DSP (SoundBlaster.Reset)
        Covox?.Reset();
        Lpt1?.Reset();
        Com1?.Reset();
        Com2?.Reset();
        SerialMouse?.Reset();
        LptPrinter?.Reset();
        GamePort?.Reset();
        VirtMouse?.Reset();
        _cgaCrtc.Reset();
        _mdaCrtc.Reset();
        _cgaClockRemainder = 0;
        _mdaClockRemainder = 0;
        _cgaPendingClocks = _mdaPendingClocks = 0;
        _cgaModeControl = 0x29;
        _mdaModeControl = 0x29;
        ConfigureCrtc(_cgaCrtc, mono: false);
        ConfigureCrtc(_mdaCrtc, mono: true);
    }

    /// <summary>Przesuwa urządzenia o <paramref name="cycles"/> taktów zegara CPU (4,77 MHz w 5150; inny zegar jest skalowany do zegara bazowego 4,77 MHz).</summary>
    // perf-reviewed 2026-12-04: MCGA (T15 stage 1b) adds one null check in Advance and in ReadMemory/WriteMemory when off. PcBusTests.Advance_ShouldNotAllocate_WhenCalledInSmallSteps
    // T-04, Release, Advance(6) x 10 M: 312.1 -> 314.3 ms at 4.77 MHz, 440.2 -> 457.5 ms at 8 MHz, 0 B.
    // (Release, Advance(6) x 10 M, best of 5, 3 series each): before 4,77 MHz 305,7-320,4 ms, 8 MHz 435,1-451,2 ms; after 4,77 MHz 310,6-333,8 ms, 8 MHz 440,7-450,3 ms (same noise band); 0 B allocated.
    // perf-reviewed 2026-12-04: zegar CPU inny niż 4,77 MHz (PS/2 25/30, 8 MHz) dodaje jedną gałąź na readonly bool; przy 4,77 MHz skala jest pominięta, przy 8 MHz to jedno
    // mnożenie i dzielenie long, bez alokacji. Pomiar (Release, PcBusTests.Advance_ShouldNotAllocate_WhenCalledInSmallSteps, Advance(6) x 10 M, najlepszy z 5 serii x 5 przebiegów):
    // 4,77 MHz 336,9 -> 305,9 ms (bez różnicy w granicach szumu), 8 MHz 436,8 ms (nowa ścieżka); Machine.Run 5 M taktów HLT 89,2 -> 91,3 ms (szum 89-95 ms w obu seriach).
    // perf-reviewed 2026-12-22: CGA clock selection, Release Advance(6) × 5 M, best of 5 × 3: 195–210 -> 195–199 ms fast, 192–206 -> 190–215 ms exact; 0 B.
    public void Advance(long cycles)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(cycles);
        var deviceCycles = cycles;
        if (_scaleClock)
        {
            var scaled = cycles * PcMachine.ClockHz + _pcClockRemainder;
            deviceCycles = scaled / _cpuClockHz;
            _pcClockRemainder = scaled % _cpuClockHz;
        }

        _pit.Advance(deviceCycles, SpeakerSound);
        _ppi.Advance(deviceCycles);
        Fdc.Advance(cycles); // FDC dostał zegar CPU w konstruktorze
        Ega?.Advance(deviceCycles);
        Mcga?.Advance(deviceCycles);
        XtIde?.Advance(deviceCycles);
        AdLib?.Advance(deviceCycles); // SB jest tym samym obiektem
        Covox?.Advance(deviceCycles);
        GamePort?.Advance(deviceCycles);
        // perf-reviewed 2026-12-03: COM1, mysz i magnetofon to trzy gałęzie null, gdy wyłączone; PcSoundCardsTests (Release, 10 M taktów, karty wyłączone): 1,0 ms / 40 B przed i po.
        // perf-reviewed 2026-12-05: COM2 off is a single null check in Advance, 0 B allocated.
        Com1?.Advance(deviceCycles);
        Com2?.Advance(deviceCycles);
        SerialMouse?.Advance(deviceCycles);
        Cassette?.Advance(deviceCycles);
        // perf-reviewed 2026-12-06: single null check when off
        VirtMouse?.Advance(deviceCycles);
        // Zegar znaku CGA: 8 kropek w tekście 80-kolumnowym, 16 w pozostałych trybach.
        long cgaClocks;
        if ((_cgaModeControl & 1) != 0)
        {
            cgaClocks = deviceCycles / 8 * 3;
            var remainder = _cgaClockRemainder + deviceCycles % 8 * 3;
            cgaClocks += remainder / 8;
            _cgaClockRemainder = remainder % 8;
        }
        else
        {
            cgaClocks = deviceCycles / 16 * 3;
            var remainder = _cgaClockRemainder + deviceCycles % 16 * 3;
            cgaClocks += remainder / 16;
            _cgaClockRemainder = remainder % 16;
        }
        _cgaPendingClocks += cgaClocks;

        var mdaClocks = deviceCycles / PcMachine.ClockHz * MdaCharacterClockHz;
        var mdaRemainder = _mdaClockRemainder + deviceCycles % PcMachine.ClockHz * MdaCharacterClockHz;
        mdaClocks += mdaRemainder / PcMachine.ClockHz;
        _mdaClockRemainder = mdaRemainder % PcMachine.ClockHz;
        _mdaPendingClocks += mdaClocks;
        if (_cpu is { CanAcceptMaskableInterrupt: true } cpu && _pic.TryAcknowledge(out var vector))
            cpu.RaiseInterrupt(vector);
    }

    public long TakeStallCycles(long cpuCycles) => _timing?.TakeStallCycles(cpuCycles) ?? 0;

    /// <summary>
    /// Klawisz XT z kodem skanowania set 1 (np. F1 = 3Bh): wciśnięcie wysyła kod „make”, puszczenie kod „break” (kod | 80h),
    /// tak jak klawiatura 83-klawiszowa (IBM PC Technical Reference, tabela kodów skanowania). Kod trafia do kolejki PPI, a BIOS
    /// czyta go w procedurze INT 09h.
    /// </summary>
    public void SetKey(byte scanCode, bool down)
    {
        if (scanCode is 0 or 0xFF) return;
        _ppi.TryEnqueueKeyScanCodes([down ? scanCode : (byte)(scanCode | 0x80)]);
    }

    /// <summary>Wpisuje znak z hosta jako klawisz XT (kody skanowania przez PPI; Ctrl+litera jako Ctrl+klawisz).</summary>
    public void TypeCharacter(byte value)
    {
        if (value == 0x7F) { EnqueueKey(0x53, false); return; } // Delete
        if (value is >= 1 and <= 26 and not (0x08 or 0x09 or 0x0A or 0x0D))
        {
            var (letter, _) = MapKey((byte)(value + 0x40)); // Ctrl+litera
            if (letter == 0xFF) return;
            _ppi.TryEnqueueKeyScanCodes([0x1D, letter, (byte)(letter | 0x80), 0x9D]);
            return;
        }
        var (scanCode, shifted) = MapKey(value);
        if (scanCode != 0xFF) EnqueueKey(scanCode, shifted);
    }

    private void OnTimerOutputChanged(int channel, bool output)
    {
        if (channel == 0 && output) _pic.RequestIrq(0);
        if (channel == 1 && output && !_ps2Planar && _dma.TryNextAddress(0, out _, out _)) _timing?.Refresh();
        if (channel == 2) _ppi.SetPortCInput(5, output);
    }

    private void OnTimer2GateChanged(bool enabled) => _pit.SetGate(2, enabled);

    private void OnScanCodeConsumed() => _pic.RequestIrq(1);

    private void EnqueueKey(byte scanCode, bool shifted)
    {
        Span<byte> scanCodes = stackalloc byte[4];
        var count = 0;
        if (shifted) scanCodes[count++] = 0x2A;
        scanCodes[count++] = scanCode;
        scanCodes[count++] = (byte)(scanCode | 0x80);
        if (shifted) scanCodes[count++] = 0xAA;
        _ppi.TryEnqueueKeyScanCodes(scanCodes[..count]);
    }

    private static void ConfigureCrtc(Crtc6545 crtc, bool mono)
    {
        ReadOnlySpan<byte> registers = mono
            ? [0x61, 0x50, 0x52, 0x0F, 0x19, 0x06, 0x19, 0x19, 0x02, 0x0D, 0x0B, 0x0C, 0, 0, 0, 0]
            : [0x71, 0x50, 0x5A, 0x0A, 0x1F, 0x06, 0x19, 0x1C, 0x02, 0x07, 0x06, 0x07, 0, 0, 0, 0];
        for (var index = 0; index < registers.Length; index++)
        {
            crtc.Out(0, (byte)index);
            crtc.Out(1, registers[index]);
        }
    }

    private static (byte ScanCode, bool Shift) MapKey(byte value)
    {
        var character = (char)value;
        var upper = char.ToUpperInvariant(character);
        var letter = upper switch
        {
            'A' => (byte)0x1E, 'B' => (byte)0x30, 'C' => (byte)0x2E, 'D' => (byte)0x20, 'E' => (byte)0x12,
            'F' => (byte)0x21, 'G' => (byte)0x22, 'H' => (byte)0x23, 'I' => (byte)0x17, 'J' => (byte)0x24,
            'K' => (byte)0x25, 'L' => (byte)0x26, 'M' => (byte)0x32, 'N' => (byte)0x31, 'O' => (byte)0x18,
            'P' => (byte)0x19, 'Q' => (byte)0x10, 'R' => (byte)0x13, 'S' => (byte)0x1F, 'T' => (byte)0x14,
            'U' => (byte)0x16, 'V' => (byte)0x2F, 'W' => (byte)0x11, 'X' => (byte)0x2D, 'Y' => (byte)0x15,
            'Z' => (byte)0x2C, _ => (byte)0xFF
        };
        if (letter != 0xFF) return (letter, char.IsUpper(character));

        return character switch
        {
            '1' => (0x02, false), '!' => (0x02, true), '2' => (0x03, false), '@' => (0x03, true),
            '3' => (0x04, false), '#' => (0x04, true), '4' => (0x05, false), '$' => (0x05, true),
            '5' => (0x06, false), '%' => (0x06, true), '6' => (0x07, false), '^' => (0x07, true),
            '7' => (0x08, false), '&' => (0x08, true), '8' => (0x09, false), '*' => (0x09, true),
            '9' => (0x0A, false), '(' => (0x0A, true), '0' => (0x0B, false), ')' => (0x0B, true),
            '-' => (0x0C, false), '_' => (0x0C, true), '=' => (0x0D, false), '+' => (0x0D, true),
            '\b' => (0x0E, false), '\t' => (0x0F, false), '[' => (0x1A, false), '{' => (0x1A, true),
            ']' => (0x1B, false), '}' => (0x1B, true), '\r' or '\n' => (0x1C, false),
            ';' => (0x27, false), ':' => (0x27, true), '\'' => (0x28, false), '"' => (0x28, true),
            '`' => (0x29, false), '~' => (0x29, true), '\\' => (0x2B, false), '|' => (0x2B, true),
            ',' => (0x33, false), '<' => (0x33, true), '.' => (0x34, false), '>' => (0x34, true),
            '/' => (0x35, false), '?' => (0x35, true), ' ' => (0x39, false), '\u001B' => (0x01, false),
            _ => ((byte)0xFF, false)
        };
    }

    /// <summary>Kanał DMA 2 (FDC): bajt do/z pamięci pod adresem strony z portu 81h i adresem z 8237.</summary>
    /// <summary>Kanał DMA Sound Blastera (1): bajt z/do pamięci pod adresem strony z portu 83h, adres i licznik jak w 8237 (wpf-app PcBus.cs:666).</summary>
    private sealed class SoundBlasterDma(PcBus bus, int channel) : ISoundBlasterDma
    {
        public bool ReadByte(out byte value, out bool terminalCount)
        {
            value = 0;
            if (!bus._dma.TryNextAddress(channel, out var address, out terminalCount)) return false;
            value = bus.ReadMemory((uint)(bus._dmaPage[channel] << 16 | address), fromDma: true);
            return true;
        }

        public bool WriteByte(byte value, out bool terminalCount)
        {
            if (!bus._dma.TryNextAddress(channel, out var address, out terminalCount)) return false;
            bus.WriteMemory((uint)(bus._dmaPage[channel] << 16 | address), value, fromDma: true);
            return true;
        }
    }

    private sealed class FloppyDma(PcBus bus, int channel) : IFdcDma
    {
        public bool Write(byte value, out bool terminalCount)
        {
            if (!bus._dma.TryNextAddress(channel, out var address, out terminalCount)) return false;
            bus.WriteMemory((uint)(bus._dmaPage[channel] << 16 | address), value, fromDma: true);
            return true;
        }

        public bool Read(out byte value, out bool terminalCount)
        {
            value = 0;
            if (!bus._dma.TryNextAddress(channel, out var address, out terminalCount)) return false;
            value = bus.ReadMemory((uint)(bus._dmaPage[channel] << 16 | address), fromDma: true);
            return true;
        }
    }
}
