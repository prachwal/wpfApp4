using System.Buffers.Binary;
using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Network;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>
/// Magistrala IBM PC/AT 5170: pamięć (do 16 MiB gęsto, dalej stronicowana), BIOS 64 KiB lub 256 KiB z mapowaniem pod 4 GiB,
/// EGA lub CGA/MDA/Hercules, dwa PIC-i 8259 w kaskadzie (IRQ 8-15 przez slave), DMA 8237 x2 (kanały 0-3 i 4-7 z portami stron),
/// 8042 (klawiatura i mysz PS/2), CMOS RTC, kontroler WD1003 (dwa dyski), FDC 765 (tryb AT), PIT, PPI, COM1, AdLib/Sound Blaster.
/// ATAPI CD-ROM na drugim kanale IDE (opcjonalny, <see cref="CdController"/>). NE2000 (opcjonalna, <see cref="Ne2000"/>, backend net-none).
/// Zapis stanu jest dostępny dla bazowego profilu 5170 EGA. Brak: host PCI.
/// </summary>
// perf-reviewed 2026-12-03: In/Out/Read/Write/Advance bez alokacji i bez LINQ; obsługa portów to switch wzorców (bez Dictionary/foreach na IReadOnlyList),
// opcjonalne karty sprawdzane przez null; pamięć dense do 16 MiB, reszta w stronach 4 KiB alokowanych leniwie.
// perf-reviewed 2026-12-22: AtBusPerformanceTests Release, Advance best of 5: 6 MHz 415.6 -> 397.5 ms,
// 10 MHz 339.2 -> 327.7 ms, 10 MHz COM 416.6 -> 421.3 ms; all 0 B.
// perf-reviewed 2026-12-22: T30 Release Advance 6/10 MHz/10 MHz COM 389.5/323.6/392.5 -> 409.3/337.4/416.5 ms
// (best of five, 5M calls); Run 25.2/23.7/28.1 -> 25.0/24.3/24.4 ms, all 0 B. Idle timing varies by host load.
public sealed class AtBus : IDirectRamBus, IBus, IWordPortBus, IDevice, IDeviceAccessSync, IAudioStreamSource, IPendingInterruptSource, ICpuStallSource
{
    private const long MdaCharacterClockHz = 18_432 * 98;
    public const int MinRamBytes = 512 * 1024;
    public const int MaxRamBytes = 64 * 1024 * 1024;
    private const int DenseRamBytes = 16 * 1024 * 1024;
    private const int RamPageBytes = 4096;
    private const int PrefillSamples = AdLibOpl2.OutputSampleRate / 10; // 100 ms zapasu
    private readonly int _ramBytes;
    private readonly byte[] _ram;
    private readonly byte[]?[] _extendedRamPages;
    private readonly string _profileKey;
    private readonly byte[]? _bios;
    private readonly byte[]? _egaBios;
    private readonly long _cpuClockHz;
    private readonly long _refreshPeriod;
    private readonly bool _refreshStalls;
    private readonly bool _dmaStalls;
    private readonly bool _mdaAdapterPresent;
    private readonly bool _herculesAdapterPresent;
    private IPicInterruptTarget? _cpu;
    private ICoprocessor8087? _fpu;
    private readonly bool _systemControlPortAPresent;
    private readonly Cpu80386Model? _snapshotCpuModel;
    private readonly PcSerialDevices _serialDevices;
    private readonly IReadOnlyList<PortRange>? _adLibPorts; // Ports of these build a new list on every call; asked once, here
    private readonly SoundBlasterConfig? _soundBlasterConfiguration;
    private readonly IReadOnlyList<PortRange>? _com1Ports;
    private readonly IReadOnlyList<PortRange>? _com2Ports;
    private readonly IReadOnlyList<PortRange>? _lpt1Ports;
    private readonly int _lpt1Irq = PcBus.Lpt1Irq;
    private const int Ne2000DataOffset = 0x10;
    private readonly ushort _ne2000Base;
    private readonly int _ne2000Data = -1; // port of the remote DMA data register, or -1 without the card (one compare in InWord/OutWord)
    private byte _systemControlPortA;
    private byte _systemControlPortB;
    private byte _manufacturingStatus;
    private byte _cgaModeControl = 0x29;
    private byte _mdaModeControl = 0x29;
    private long _pcClockRemainder;
    private long _cgaClockRemainder;
    private long _mdaClockRemainder;
    private long _refreshStallCycles;
    private long _dmaStallCycles;
    private bool _audioPrimed;

    public AtBus(int ramBytes = 2 * 1024 * 1024, string? profile = null, string? cmosStorageDirectory = null, long cpuClockHz = 6_000_000,
        ReadOnlyMemory<byte>? bios = null, bool egaAdapter = true, ReadOnlyMemory<byte>? egaBios = null, bool adLib = false,
        bool soundBlaster = false, bool com1 = false, bool serialMouse = false, bool ps2Mouse = false, bool mdaAdapter = false, bool herculesAdapter = false,
        bool vgaAdapter = false, bool systemControlPortA = false, bool lpt1 = false, bool cdRom = false, Ne2000Config? ne2000 = null, SoundBlasterConfig? soundBlasterJumpers = null,
        PcPortConfig? com1Jumpers = null, PcPortConfig? lpt1Jumpers = null,
        bool com2 = false, PcPortConfig? com2Jumpers = null, bool serialMouseOnCom2 = false, bool virtMouse = false,
        Cpu80386Model? snapshotCpuModel = null, bool refreshStalls = false, bool timedStorage = false)
    {
        if (vgaAdapter && !egaAdapter) throw new ArgumentException("Karta VGA zastępuje EGA; wymaga egaAdapter.", nameof(vgaAdapter));
        ArgumentOutOfRangeException.ThrowIfLessThan(ramBytes, MinRamBytes);
        ArgumentOutOfRangeException.ThrowIfGreaterThan(ramBytes, MaxRamBytes);
        if (bios is { Length: not (0x10000 or 0x40000) }) throw new ArgumentException("PC BIOS must be exactly 64 KiB or 256 KiB.", nameof(bios));
        if (egaBios is { Length: < 512 or > 0xA000 }) throw new ArgumentException("Video option ROM must fit C0000h–C9FFFh.", nameof(egaBios));
        if (serialMouse && !(serialMouseOnCom2 ? com2 : com1))
            throw new ArgumentException(serialMouseOnCom2 ? "Mysz szeregowa wymaga COM2." : "Mysz szeregowa wymaga COM1.", nameof(serialMouse));
        _ramBytes = ramBytes;
        _systemControlPortAPresent = systemControlPortA;
        _snapshotCpuModel = snapshotCpuModel;
        _ram = new byte[Math.Min(ramBytes, DenseRamBytes)];
        _extendedRamPages = ramBytes > DenseRamBytes ? new byte[(ramBytes - DenseRamBytes + RamPageBytes - 1) / RamPageBytes][] : [];
        _profileKey = profile ?? "ibm-pc-at";
        _bios = bios?.ToArray();
        _egaBios = egaBios?.ToArray();
        _cpuClockHz = cpuClockHz;
        _refreshPeriod = cpuClockHz * 15_085L;
        _refreshStalls = refreshStalls;
        _dmaStalls = timedStorage;
        _mdaAdapterPresent = mdaAdapter;
        _herculesAdapterPresent = herculesAdapter;

        InterruptController = new CascadedPic8259();
        Dma = new AtDmaController();
        KeyboardController = new Kbc8042(() => InterruptController.RequestIrq(1), () => InterruptController.ClearIrq(1),
            () => InterruptController.RequestIrq(12), () => InterruptController.ClearIrq(12)) { MouseAttached = ps2Mouse };
        KeyboardInput = new AtKeyboardConsoleEndpoint(KeyboardController);
        Cmos = new Cmos146818(() => InterruptController.RequestIrq(8), cpuClockHz, profile, cmosStorageDirectory,
            installedRamBytes: ramBytes, clearIrq8: () => InterruptController.ClearIrq(8));
        Cmos.SetPointingDeviceInstalled(ps2Mouse);
        HardDiskController = new Wd1003Controller(() => InterruptController.RequestIrq(14), timedStorage, cpuClockHz);
        HardDriveC = new HardDrive(HardDiskController, "C");
        HardDriveD = new HardDrive(HardDiskController, "D", 1);

        Pit = new Pit8253();
        Ppi = new Ppi8255();
        Ppi.PortBInput = 0;
        Pit.SetGate(2, false);
        Speaker = new PcSpeaker(Pit, Ppi);
        SpeakerSound = new PcSpeakerSound(Speaker, PcMachine.ClockHz);
        SetTimer2Status(Pit.Channel2Output);
        Video = new PcVideo();
        Video.ConfigureHercules(herculesAdapter);
        if (mdaAdapter || herculesAdapter) Video.SelectAdapter(true);
        CgaCrtc = new Crtc6545(fixedVerticalSyncWidth: true);
        Video.AttachCgaCrtc(CgaCrtc);
        MdaCrtc = new Crtc6545();
        if (egaAdapter) Ega = vgaAdapter ? new VgaAdapter(ReadCgaStatus) : new EgaAdapter(ReadCgaStatus);
        Fdc = new Fdc765(new AtFloppyDma(this), () => InterruptController.RequestIrq(6), cpuClockHz, atCompatible: true, timedDrives: timedStorage);
        // Sound Blaster 2.0 zawiera OPL2, więc przy obu kartach działa jedna instancja (jak w PcBus).
        if (soundBlaster)
        {
            var sb = soundBlasterJumpers ?? new SoundBlasterConfig();
            _soundBlasterConfiguration = sb;
            var sbIrq = sb.Irq == 2 ? 9 : sb.Irq; // the AT redirects the XT's IRQ 2 pin to IRQ 9
            if (sb.Dma is < 0 or > 3 || sb.Dma16 is < 5 or > 7)
                throw new ArgumentOutOfRangeException(nameof(soundBlasterJumpers));
            SoundBlaster = new SoundBlaster(sb.BasePort, PcMachine.ClockHz, new AtSoundBlasterDma(this, sb.Dma, sb.Dma16),
                () => InterruptController.RequestIrq(sbIrq), sb.Model, sb.Irq, sb.Dma, sb.Dma16);
            AdLib = SoundBlaster;
        }
        else if (adLib) AdLib = new AdLibOpl2(PcMachine.ClockHz);
        Post = new PostCodePort();
        if (com1)
        {
            var comBase = (ushort)(com1Jumpers?.BasePort ?? PcBus.Com1BasePort);
            var comIrq = com1Jumpers?.Irq ?? PcBus.Com1Irq;
            Com1 = new Uart8250(() => InterruptController.RequestIrq(comIrq), PcMachine.ClockHz, comBase);
        }
        if (com2)
        {
            var com2Base = (ushort)(com2Jumpers?.BasePort ?? PcBus.Com2BasePort);
            var com2Irq = com2Jumpers?.Irq ?? PcBus.Com2Irq;
            Com2 = new Uart8250(() => InterruptController.RequestIrq(com2Irq), PcMachine.ClockHz, com2Base);
        }
        if (serialMouse)
        {
            var mousePort = serialMouseOnCom2 ? Com2! : Com1!;
            SerialMouse = new MicrosoftSerialMouse(mousePort, PcMachine.ClockHz);
            mousePort.FarSettings = MicrosoftSerialMouse.Format;
        }
        _serialDevices = new PcSerialDevices(Com1, com1Jumpers?.Irq ?? PcBus.Com1Irq,
            Com2, com2Jumpers?.Irq ?? PcBus.Com2Irq, SerialMouse, serialMouseOnCom2);

        if (virtMouse) VirtMouse = new VirtualAbsoluteMouse(() => InterruptController.RequestIrq(VirtualAbsoluteMouse.DefaultIrq));
        if (cdRom) CdController = new AtapiCdController(() => InterruptController.RequestIrq(15));
        if (ne2000 is not null)
        {
            var irq = ne2000.Irq;
            Ne2000 = new Ne2000(NetworkBackendFactory.Create(ne2000.BackendKind, null, ne2000.HubName), () => InterruptController.RequestIrq(irq), () => InterruptController.ClearIrq(irq),
                (ushort)ne2000.BasePort, irq, Ne2000.TryParseMacAddress(ne2000.MacAddress, out var mac) ? mac : default);
            _ne2000Base = (ushort)ne2000.BasePort;
            _ne2000Data = ne2000.BasePort + Ne2000DataOffset;
        }
        if (lpt1)
        {
            var lptBase = (ushort)(lpt1Jumpers?.BasePort ?? PcBus.Lpt1DataPort);
            var lptIrq = lpt1Jumpers?.Irq ?? PcBus.Lpt1Irq;
            _lpt1Irq = lptIrq;
            Lpt1 = new ParallelPort(() => InterruptController.RequestIrq(lptIrq), lptBase);
        }
        Pit.ChannelOutputChanged += OnTimerOutputChanged;
        Ppi.SetPortCInput(5, Pit.Channel2Output);
        ConfigureCrtc(CgaCrtc, false);
        ConfigureCrtc(MdaCrtc, true);
        KeyboardController.ResetRequested += OnResetRequested;
        _adLibPorts = AdLib?.Ports;
        _com1Ports = Com1?.Ports;
        _com2Ports = Com2?.Ports;
        _lpt1Ports = Lpt1?.Ports;
    }

    public string Name => "IBM PC/AT 5170 bus";
    public int RamBytes => _ramBytes;
    byte[] IDirectRamBus.DenseRam => _ram;
    uint IDirectRamBus.LowRamEnd => 0xA0000u;
    uint IDirectRamBus.HighRamStart => 0x100000u;

    bool IDirectRamBus.TryGetCodePage(uint physicalPage, out byte[] buffer, out int pageOffset)
    {
        physicalPage &= 0xFFFFF000u;
        var a20 = A20Enabled;
        if (!a20) physicalPage &= ~0x0010_0000u;
        if ((ulong)physicalPage + 0x1000UL <= 0xA0000UL && (ulong)physicalPage + 0x1000UL <= (uint)_ram.Length)
        {
            buffer = _ram;
            pageOffset = (int)physicalPage;
            return true;
        }
        if (_egaBios is not null && physicalPage >= 0xC0000u && (ulong)(physicalPage - 0xC0000u) + 0x1000UL <= (uint)_egaBios.Length)
        {
            buffer = _egaBios;
            pageOffset = (int)(physicalPage - 0xC0000u);
            return true;
        }
        if (_bios is not null && (uint)_bios.Length >= 0x1000u)
        {
            var lowBiosBase = 0x100000u - (uint)_bios.Length;
            if (physicalPage >= lowBiosBase && (ulong)(physicalPage - lowBiosBase) + 0x1000UL <= (uint)_bios.Length)
            {
                buffer = _bios;
                pageOffset = (int)(physicalPage - lowBiosBase);
                return true;
            }
            var highBiosBase = uint.MaxValue - (uint)_bios.Length + 1u;
            if (!a20) highBiosBase &= ~0x0010_0000u;
            if (physicalPage >= highBiosBase && (ulong)(physicalPage - highBiosBase) + 0x1000UL <= (uint)_bios.Length)
            {
                buffer = _bios;
                pageOffset = (int)(physicalPage - highBiosBase);
                return true;
            }
        }
        if (physicalPage >= 0x100000u && (ulong)physicalPage + 0x1000UL <= (uint)_ram.Length)
        {
            buffer = _ram;
            pageOffset = (int)physicalPage;
            return true;
        }
        if (physicalPage >= DenseRamBytes && (ulong)physicalPage + 0x1000UL <= (uint)_ramBytes)
        {
            var ext = _extendedRamPages[(physicalPage - DenseRamBytes) >> 12];
            if (ext is not null)
            {
                buffer = ext;
                pageOffset = 0;
                return true;
            }
        }
        buffer = null!;
        pageOffset = 0;
        return false;
    }
    public string MachineKey => _profileKey;

    // IBM 5170 system RAM uses 16-bit cycles with one wait state.
    internal bool HasSystemRamWaitState(uint address)
    {
        if (!A20Enabled) address &= ~0x0010_0000u;
        return (address < 0xA0000u || address >= 0x100000u) && address < (uint)_ramBytes;
    }

    public bool Is386Snapshot => _snapshotCpuModel is not null;

    public bool SaveStateSupported => _bios is { Length: 0x10000 or 0x40000 }
        && (_fpu is null || (Is386Snapshot ? _fpu is Fpu80387 : _fpu is Fpu80287))
        && (SoundBlaster is not null || AdLib is null || AdLib.GetType() == typeof(AdLibOpl2))
        && _serialDevices.CanCaptureState
        && (CdController is null || (Is386Snapshot && CdController.CanCaptureState))
        && (Ne2000 is null || Ne2000.CanCaptureState);

    public AtBusSaveState CaptureState()
    {
        if (!SaveStateSupported) throw new NotSupportedException("This AT configuration does not support save states.");
        if (Fdc.IsBusy) throw new InvalidOperationException("AT floppy controller is busy and cannot be captured.");
        return new AtBusSaveState(_profileKey, _ramBytes, _cpuClockHz, Convert.ToHexString(SHA256.HashData(_bios!)),
            _egaBios is null ? null : Convert.ToHexString(SHA256.HashData(_egaBios)),
            (byte[])_ram.Clone(), _pcClockRemainder, _cgaClockRemainder, _mdaClockRemainder,
            0, _systemControlPortA, _systemControlPortB, _manufacturingStatus, _cgaModeControl,
            _mdaModeControl, Video.CaptureState(), Ega is VgaAdapter ? null : Ega?.CaptureState(), InterruptController.CaptureState(), Dma.CaptureState(),
            KeyboardController.CaptureState(), KeyboardInput.CaptureState(), Cmos.CaptureState(), HardDiskController.CaptureState(), Pit.CaptureState(),
            Ppi.CaptureState(), CgaCrtc.CaptureState(), MdaCrtc.CaptureState(), Fdc.CaptureState(), Post.CaptureState(),
            (Ega as VgaAdapter)?.CaptureState(), (_fpu as Fpu80287)?.Capture80287Snapshot(),
            _snapshotCpuModel, (_fpu as Fpu80387)?.Capture80387Snapshot(), CdController?.CaptureState(), CaptureExtendedRam(),
            SoundBlaster is null ? AdLib?.CaptureState() : null, SoundBlaster?.CaptureState(), _soundBlasterConfiguration, _serialDevices.CaptureState(),
            Ne2000?.CaptureState(), VirtMouse?.CaptureState(), Lpt1?.CaptureState(), Lpt1 is null ? null : _lpt1Irq,
            _systemControlPortAPresent, _mdaAdapterPresent, _refreshStallCycles, _dmaStallCycles, SpeakerSound.CaptureState());
    }

    private AtBusRamPage[]? CaptureExtendedRam()
    {
        if (_extendedRamPages.Length == 0) return null;
        List<AtBusRamPage> pages = [];
        for (int i = 0; i < _extendedRamPages.Length; i++)
            if (_extendedRamPages[i] is { } page) pages.Add(new AtBusRamPage(i, (byte[])page.Clone()));
        return [.. pages];
    }

    private void ValidateExtendedRam(AtBusRamPage[]? pages)
    {
        if (_extendedRamPages.Length == 0)
        {
            if (pages is not null) throw new InvalidDataException("Unexpected extended RAM pages.");
            return;
        }
        if (pages is null || pages.Length > _extendedRamPages.Length)
            throw new InvalidDataException("Invalid extended RAM page count.");
        var seen = new bool[_extendedRamPages.Length];
        foreach (var page in pages)
        {
            if (page is null || (uint)page.Index >= (uint)seen.Length || page.Data is not { Length: RamPageBytes } || seen[page.Index])
                throw new InvalidDataException("Invalid or duplicate extended RAM page.");
            seen[page.Index] = true;
        }
    }

    public void RestoreState(AtBusSaveState state)
    {
        if (!SaveStateSupported) throw new NotSupportedException("This AT configuration does not support save states.");
        if (Fdc.IsBusy) throw new InvalidOperationException("AT floppy controller is busy and cannot be restored.");
        ValidateState(state);
        state.Ram.CopyTo(_ram, 0);
        Array.Clear(_extendedRamPages);
        if (state.ExtendedRamPages is not null)
            foreach (var page in state.ExtendedRamPages) _extendedRamPages[page.Index] = (byte[])page.Data.Clone();
        _pcClockRemainder = state.PcClockRemainder;
        _cgaClockRemainder = state.CgaClockRemainder;
        _mdaClockRemainder = state.MdaClockRemainder;
        _refreshStallCycles = state.RefreshStallCycles;
        _dmaStallCycles = state.DmaStallCycles;
        _systemControlPortA = state.SystemControlPortA;
        _systemControlPortB = state.SystemControlPortB;
        _manufacturingStatus = state.ManufacturingStatus;
        _cgaModeControl = state.CgaModeControl;
        _mdaModeControl = state.MdaModeControl;

        Video.RestoreState(state.Video);
        if (Ega is VgaAdapter vga) vga.RestoreState(state.Vga!);
        else if (state.Ega is not null) Ega!.RestoreState(state.Ega);
        KeyboardController.RestoreState(state.KeyboardController);
        KeyboardInput.RestoreState(state.KeyboardInput);
        Cmos.RestoreState(state.Cmos);
        HardDiskController.RestoreState(state.HardDiskController);
        Pit.RestoreState(state.Pit);
        Ppi.RestoreState(state.Ppi);
        CgaCrtc.RestoreState(state.CgaCrtc);
        MdaCrtc.RestoreState(state.MdaCrtc);
        Fdc.RestoreState(state.Fdc);
        Post.RestoreState(state.Post);
        if (state.Fpu is not null) ((Fpu80287)_fpu!).Restore80287Snapshot(state.Fpu);
        if (state.Fpu387 is not null) ((Fpu80387)_fpu!).Restore80387Snapshot(state.Fpu387);
        if (state.Cd is not null) CdController!.RestoreState(state.Cd);
        if (state.AdLib is not null) AdLib!.RestoreState(state.AdLib);
        if (state.SoundBlaster is not null) SoundBlaster!.RestoreState(state.SoundBlaster);
        if (state.Ne2000 is not null) Ne2000!.RestoreState(state.Ne2000);
        if (state.VirtMouse is not null) VirtMouse!.RestoreState(state.VirtMouse);
        if (state.Lpt1 is not null) Lpt1!.RestoreState(state.Lpt1);
        if (state.SpeakerSound is not null) SpeakerSound.RestoreState(state.SpeakerSound);
        else SpeakerSound.Reset();
        _serialDevices.RestoreState(state.Serial);
        Dma.RestoreState(state.Dma);
        InterruptController.RestoreState(state.Pic);
    }

    private void ValidateState(AtBusSaveState state)
    {
        ArgumentNullException.ThrowIfNull(state);
        if (state.ProfileKey != _profileKey || state.RamBytes != _ramBytes || state.CpuClockHz != _cpuClockHz
            || (state.SystemControlPortAPresent ?? state.CpuModel is not null) != _systemControlPortAPresent
            || (state.MdaAdapterPresent ?? false) != _mdaAdapterPresent
            || !string.Equals(state.BiosSha256, Convert.ToHexString(SHA256.HashData(_bios!)), StringComparison.Ordinal)
            || !string.Equals(state.EgaBiosSha256, _egaBios is null ? null : Convert.ToHexString(SHA256.HashData(_egaBios)), StringComparison.Ordinal)
            || state.Ram is not { Length: var ramLength } || ramLength != _ram.Length
            || state.PcClockRemainder < 0 || state.PcClockRemainder >= _cpuClockHz
            || state.CgaClockRemainder is < 0 or > 15 || state.MdaClockRemainder < 0 || state.MdaClockRemainder >= PcMachine.ClockHz
            || state.RefreshCycles < 0 || state.RefreshCycles >= _refreshPeriod || state.RefreshStallCycles is < 0 or > 8
            || state.DmaStallCycles < 0
            || state.Video is null || state.Pic is null || state.Dma is null
            || state.KeyboardController is null || state.KeyboardInput is null || state.Cmos is null || state.HardDiskController is null
            || state.Pit is null || state.Ppi is null || state.CgaCrtc is null || state.MdaCrtc is null || state.Fdc is null || state.Post is null)
            throw new InvalidDataException("AT save state does not match the machine configuration.");
        ValidateExtendedRam(state.ExtendedRamPages);
        if (state.SpeakerSound is not null) PcSpeakerSound.ValidateState(state.SpeakerSound, PcMachine.ClockHz);
        _serialDevices.ValidateState(state.Serial);
        if ((Lpt1 is null) != (state.Lpt1 is null) || (Lpt1 is null && state.Lpt1Irq is not null)
            || (Lpt1 is not null && (state.Lpt1Irq ?? PcBus.Lpt1Irq) != _lpt1Irq))
            throw new InvalidDataException("AT save state does not match the parallel port configuration.");
        if (state.Lpt1 is not null) ParallelPort.ValidateState(state.Lpt1, Lpt1!.BasePort);
        if ((Ne2000 is null) != (state.Ne2000 is null) || (VirtMouse is null) != (state.VirtMouse is null))
            throw new InvalidDataException("AT save state does not match the network or virtual mouse configuration.");
        if (state.Ne2000 is not null)
            Ne2000.ValidateState(state.Ne2000, Ne2000!.BasePort, Ne2000.Irq, Ne2000.MacAddress);
        if (state.VirtMouse is not null) VirtualAbsoluteMouse.ValidateState(state.VirtMouse);
        if ((SoundBlaster is null && AdLib is not null) != (state.AdLib is not null)
            || (SoundBlaster is not null) != (state.SoundBlaster is not null)
            || state.SoundBlasterConfiguration != _soundBlasterConfiguration)
            throw new InvalidDataException("AT save state does not match the audio configuration.");
        if (state.AdLib is not null) AdLibOpl2.ValidateState(state.AdLib, PcMachine.ClockHz);
        if (state.SoundBlaster is not null)
            SoundBlaster.ValidateState(state.SoundBlaster, _soundBlasterConfiguration!.BasePort, PcMachine.ClockHz);
        if (state.CpuModel != _snapshotCpuModel || (_fpu is Fpu80287) != (state.Fpu is not null)
            || (_fpu is Fpu80387) != (state.Fpu387 is not null))
            throw new InvalidDataException("AT save state does not match the coprocessor configuration.");
        if (state.Fpu is not null) Fpu80287.Validate80287Snapshot(state.Fpu);
        if (state.Fpu387 is not null) Fpu80387.Validate80387Snapshot(state.Fpu387);
        if ((CdController is null) != (state.Cd is null))
            throw new InvalidDataException("AT save state does not match the optical drive configuration.");
        if (state.Cd is not null) CdController!.ValidateState(state.Cd);
        if (Ega is VgaAdapter)
        {
            if (state.Vga is null || state.Ega is not null)
                throw new InvalidDataException("AT save state does not contain a matching VGA state.");
            VgaAdapter.ValidateState(state.Vga);
        }
        else if (Ega is not null)
        {
            if (state.Ega is null || state.Vga is not null)
                throw new InvalidDataException("AT save state does not contain a matching EGA state.");
            EgaAdapter.ValidateState(state.Ega);
        }
        else if (state.Ega is not null || state.Vga is not null)
            throw new InvalidDataException("AT save state contains an unexpected EGA or VGA state.");
        if (state.Video.HerculesAdapter != _herculesAdapterPresent || state.Video.CgaMemory is not { Length: PcVideo.MemorySize }
            || state.Video.MonochromeMemory is not { Length: PcVideo.HerculesMemorySize }
            || state.CgaCrtc.Registers is not { Length: 18 } || state.MdaCrtc.Registers is not { Length: 18 }
            || state.Post.History is not { Length: 16 } || state.Post.Next is < 0 or >= 16 || state.Post.Count < 0)
            throw new InvalidDataException("AT save state contains an invalid video, CRTC or POST state.");
        if (state.KeyboardController.MouseAttached != KeyboardController.MouseAttached || state.Pit.Channels is not { Length: 3 }
            || state.Pit.Channels.Any(static channel => channel is null) || state.Ppi.Ports is not { Length: 3 }
            || state.Ppi.KeyboardScanCodes is null || state.Ppi.KeyboardScanCodes.Length > Ppi8255.KeyboardScanCodeCapacity
            || state.Fdc.Parameters is null || state.Fdc.Result is null || state.Fdc.PendingInterrupts is null
            || state.Fdc.PendingInterrupts.Any(static interrupt => interrupt is not { Length: 2 })
            || state.Fdc.Cylinders is not { Length: 4 } || state.Fdc.DiskChanged is not { Length: 4 }
            || state.Fdc.EightyTrack is not { Length: 4 } || state.Fdc.LastBusyClock is not { Length: 4 }
            || state.Fdc.LastBusyWrite is not { Length: 4 })
            throw new InvalidDataException("AT save state contains invalid timer, keyboard or floppy state.");
        AtDmaController.ValidateState(state.Dma);
        CascadedPic8259.ValidateState(state.Pic);
        Kbc8042.ValidateState(state.KeyboardController);
        AtKeyboardConsoleEndpoint.ValidateState(state.KeyboardInput);
        Cmos146818.ValidateState(state.Cmos, _cpuClockHz);
        HardDiskController.ValidateState(state.HardDiskController);
    }

    public bool A20Enabled => (_systemControlPortA & 2) != 0 || KeyboardController.A20Enabled;
    public Kbc8042 KeyboardController { get; }
    public AtKeyboardConsoleEndpoint KeyboardInput { get; }
    public CascadedPic8259 InterruptController { get; }

    bool IPendingInterruptSource.InterruptPending => InterruptController.UnmaskedRequestPending;

    /// <summary>Port szeregowy COM1 (null bez karty).</summary>
    public Uart8250? Com1 { get; }
    /// <summary>Drugi port szeregowy COM2 (null bez drugiej karty).</summary>
    public Uart8250? Com2 { get; }

    /// <summary>Port równoległy LPT1 (378h–37Ah, IRQ 7), bez urządzenia na złączu.</summary>
    public ParallelPort? Lpt1 { get; }

    /// <summary>Mysz Microsoft na COM1 (null bez portu szeregowego).</summary>
    public MicrosoftSerialMouse? SerialMouse { get; }

    /// <summary>Virtual absolute mouse (ports 310h–317h, IRQ 12); null when not fitted.</summary>
    public VirtualAbsoluteMouse? VirtMouse { get; }

    /// <summary>Wektor przerwania potwierdzony przez PIC i przekazany do CPU (diagnostyka i testy).</summary>
    public event Action<byte>? InterruptAcknowledged;
    public AtDmaController Dma { get; }
    public Cmos146818 Cmos { get; }
    public Wd1003Controller HardDiskController { get; }

    /// <summary>ATAPI CD-ROM on the secondary IDE channel (170h-177h, 376h, IRQ 15); null without the drive (the ports then read FFh as before).</summary>
    public AtapiCdController? CdController { get; }

    /// <summary>NE2000 network card (default 300h-31Fh, IRQ 10); null without the card (the ports then read FFh as before). Its backend is <c>net-none</c> so far.</summary>
    public Ne2000? Ne2000 { get; }
    /// <summary>Dysk C: (master) na WD1003; obraz montuje sesja maszyny.</summary>
    public HardDrive HardDriveC { get; }
    /// <summary>Dysk D: (slave) na tym samym kontrolerze.</summary>
    public HardDrive HardDriveD { get; }
    public Pit8253 Pit { get; }
    public Ppi8255 Ppi { get; }
    public Fdc765 Fdc { get; }
    public PcVideo Video { get; }
    public Crtc6545 CgaCrtc { get; }
    public Crtc6545 MdaCrtc { get; }
    public EgaAdapter? Ega { get; }
    public PostCodePort Post { get; }
    public bool NmiMasked => Cmos.NmiMasked;
    public event Action? ResetRequested;

    /// <summary>Układ FM (OPL2) pod 388h/389h: osobna karta AdLib albo - gdy jest Sound Blaster - ta sama instancja co <see cref="SoundBlaster"/>.</summary>
    public AdLibOpl2? AdLib { get; }
    public PcSpeaker Speaker { get; }
    public PcSpeakerSound SpeakerSound { get; }
    public SoundBlaster? SoundBlaster { get; }
    public int SampleRate => AdLib?.SampleRate ?? AdLibOpl2.OutputSampleRate;
    /// <summary>Ile razy odbiorca AdLiba musiał czekać na nowy zapas.</summary>
    public long AudioUnderruns { get; private set; }

    /// <summary>Wywoływane przed każdym dostępem CPU do urządzenia; maszyna podpina tu synchronizację partii taktów.</summary>
    public Action? BeforeDeviceAccess { get; set; }

    /// <summary>Próbki głośniczka i kart dźwiękowych.</summary>
    public int ReadSamples(Span<short> destination)
    {
        var count = destination.Length;
        destination.Clear();
        if (AdLib is not null)
        {
            var buffered = AdLib.AudioStats.Buffered;
            if (_audioPrimed && buffered < destination.Length) { _audioPrimed = false; AudioUnderruns++; }
            if (!_audioPrimed && buffered >= PrefillSamples) _audioPrimed = true;
            count = _audioPrimed ? AdLib.ReadSamples(destination) : 0;
        }
        return Math.Max(AdLib is null ? 0 : count, SpeakerSound.MixInto(destination));
    }

    public void AttachCpu(IPicInterruptTarget cpu) => _cpu = cpu ?? throw new ArgumentNullException(nameof(cpu));

    /// <summary>Koprocesor x87: jego ERROR# idzie na IRQ13 (wejście 5 slave); F0h zdejmuje to żądanie, F1h resetuje układ.</summary>
    public void AttachCoprocessor(ICoprocessor8087 fpu)
    {
        _fpu = fpu ?? throw new ArgumentNullException(nameof(fpu));
        fpu.UnmaskedErrorRaised += () =>
        {
            if (_cpu is not Cpu80386 cpu || !cpu.NativeFpuErrorsEnabled)
                InterruptController.RequestIrq(13);
        };
    }

    public byte Read(uint address)
    {
        var a20Enabled = A20Enabled;
        if (!a20Enabled) address &= ~0x0010_0000u;
        if (address < (uint)_ram.Length && address - 0xA0000u >= 0x60000u) return _ram[address];
        if (address >= 0xC0000u)
        {
            if (_egaBios is not null && address - 0xC0000u < (uint)_egaBios.Length) return _egaBios[address - 0xC0000u];
            if (_bios is not null)
            {
                var biosBase = uint.MaxValue - (uint)_bios.Length + 1;
                if (address >= 0x100000u - (uint)_bios.Length && address < 0x100000u)
                    return _bios[address - (0x100000u - (uint)_bios.Length)];
                if (!a20Enabled) biosBase &= ~0x0010_0000u;
                if (address >= biosBase) return _bios[address - biosBase];
            }
            if (address < (uint)_ram.Length) return _ram[address];
            if (address >= DenseRamBytes && address < (uint)_ramBytes)
            {
                var offset = (int)(address - DenseRamBytes);
                var page = _extendedRamPages[offset >> 12];
                return page is not null ? page[offset & 0xFFF] : (byte)0;
            }
            return 0xFF;
        }
        if (address >= 0xA0000u)
        {
            // Pamięć wideo bywa zależna od stanu urządzeń: dosynchronizuj zaległe takty.
            BeforeDeviceAccess?.Invoke();
            if (Ega is not null && address is >= EgaAdapter.ApertureStart and < EgaAdapter.ApertureEnd) return Ega.ReadMemory(address);
            if (_herculesAdapterPresent && address is >= 0xB0000 and < 0xB8000) return Video.ReadHerculesMemory(address - 0xB0000);
            if (address is >= 0xB0000 and < 0xB1000) return Video.ReadMonochrome(address - 0xB0000);
            if (address is >= 0xB8000 and < 0xBC000 && !_mdaAdapterPresent && !_herculesAdapterPresent) return Video.Read(address - 0xB8000);
            if ((_mdaAdapterPresent || _herculesAdapterPresent) && address is >= 0xB1000 and < 0xC0000) return 0xFF;
            if (address < (uint)_ram.Length) return _ram[address];
        }
        return 0xFF;
    }

    public ushort ReadWord(uint address)
    {
        var a20Enabled = A20Enabled;
        if (!a20Enabled) address &= ~0x0010_0000u;
        if ((address < 0x9FFFFu || (a20Enabled && address >= 0x100000u)) && address + 1 < (uint)_ram.Length)
            return BinaryPrimitives.ReadUInt16LittleEndian(_ram.AsSpan((int)address, 2));
        if (_bios is not null)
        {
            var lowBiosBase = 0x100000u - (uint)_bios.Length;
            if (address >= lowBiosBase && address + 1 < 0x100000u)
                return BinaryPrimitives.ReadUInt16LittleEndian(_bios.AsSpan((int)(address - lowBiosBase), 2));
            var highBiosBase = uint.MaxValue - (uint)_bios.Length + 1;
            if (!a20Enabled) highBiosBase &= ~0x0010_0000u;
            if (address >= highBiosBase && address <= uint.MaxValue - 1)
                return BinaryPrimitives.ReadUInt16LittleEndian(_bios.AsSpan((int)(address - highBiosBase), 2));
        }
        return (ushort)(Read(address) | (Read(unchecked(address + 1)) << 8));
    }

    public uint ReadDword(uint address)
    {
        var a20Enabled = A20Enabled;
        if (!a20Enabled) address &= ~0x0010_0000u;
        if ((address <= 0x9FFFCu || (a20Enabled && address >= 0x100000u)) && address + 3 < (uint)_ram.Length)
            return BinaryPrimitives.ReadUInt32LittleEndian(_ram.AsSpan((int)address, 4));
        if (_bios is not null)
        {
            var lowBiosBase = 0x100000u - (uint)_bios.Length;
            if (address >= lowBiosBase && address + 3 < 0x100000u)
                return BinaryPrimitives.ReadUInt32LittleEndian(_bios.AsSpan((int)(address - lowBiosBase), 4));
            var highBiosBase = uint.MaxValue - (uint)_bios.Length + 1;
            if (!a20Enabled) highBiosBase &= ~0x0010_0000u;
            if (address >= highBiosBase && address <= uint.MaxValue - 3)
                return BinaryPrimitives.ReadUInt32LittleEndian(_bios.AsSpan((int)(address - highBiosBase), 4));
        }
        return (uint)(Read(address)
            | (Read(unchecked(address + 1)) << 8)
            | (Read(unchecked(address + 2)) << 16)
            | (Read(unchecked(address + 3)) << 24));
    }

    public void Write(uint address, byte value)
    {
        var a20Enabled = A20Enabled;
        if (!a20Enabled) address &= ~0x0010_0000u;
        if (address < (uint)_ram.Length && address - 0xA0000u >= 0x60000u) { _ram[address] = value; return; }
        if (address is >= 0xA0000 and < 0xC0000) BeforeDeviceAccess?.Invoke();
        if (Ega is not null && address is >= EgaAdapter.ApertureStart and < EgaAdapter.ApertureEnd) { Ega.WriteMemory(address, value); return; }
        if (_egaBios is not null && address >= 0xC0000 && address - 0xC0000 < _egaBios.Length) return;
        if ((_mdaAdapterPresent || _herculesAdapterPresent) && address is >= 0xB8000u and < 0xC0000u) return;
        if (_mdaAdapterPresent && !_herculesAdapterPresent && address is >= 0xB1000u and < 0xB8000u) return;
        if (_herculesAdapterPresent && address is >= 0xB0000 and < 0xB8000) { Video.SelectAdapter(true, MdaCrtc.StartAddress); Video.WriteHerculesMemory(address - 0xB0000, value); return; }
        if (address is >= 0xB0000 and < 0xB1000) { Video.SelectAdapter(true, MdaCrtc.StartAddress); Video.WriteMonochrome(address - 0xB0000, value); return; }
        if (address is >= 0xB8000 and < 0xBC000 && !_mdaAdapterPresent && !_herculesAdapterPresent) { Video.Write(address - 0xB8000, value); return; }
        if (_bios is not null)
        {
            var biosBase = uint.MaxValue - (uint)_bios.Length + 1;
            if (address >= 0x100000u - (uint)_bios.Length && address < 0x100000u) return;
            if (!a20Enabled) biosBase &= ~0x0010_0000u;
            if (address >= biosBase) return;
        }
        if (address < (uint)_ram.Length) { _ram[address] = value; return; }
        if (address >= DenseRamBytes && address < (uint)_ramBytes)
        {
            var offset = (int)(address - DenseRamBytes);
            var page = _extendedRamPages[offset >> 12] ??= new byte[RamPageBytes];
            page[offset & 0xFFF] = value;
        }
    }

    public void WriteWord(uint address, ushort value)
    {
        var a20Enabled = A20Enabled;
        if (!a20Enabled) address &= ~0x0010_0000u;
        if ((address < 0x9FFFFu || (a20Enabled && address >= 0x100000u)) && address + 1 < (uint)_ram.Length)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(_ram.AsSpan((int)address, 2), value);
            return;
        }
        Write(address, (byte)value);
        Write(unchecked(address + 1), (byte)(value >> 8));
    }

    public void WriteDword(uint address, uint value)
    {
        var a20Enabled = A20Enabled;
        if (!a20Enabled) address &= ~0x0010_0000u;
        if ((address <= 0x9FFFCu || (a20Enabled && address >= 0x100000u)) && address + 3 < (uint)_ram.Length)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(_ram.AsSpan((int)address, 4), value);
            return;
        }
        Write(address, (byte)value);
        Write(unchecked(address + 1), (byte)(value >> 8));
        Write(unchecked(address + 2), (byte)(value >> 16));
        Write(unchecked(address + 3), (byte)(value >> 24));
    }

    public byte In(ushort port)
    {
        BeforeDeviceAccess?.Invoke();
        return InCore(port);
    }

    private byte InCore(ushort port)
    {
        if ((_mdaAdapterPresent || _herculesAdapterPresent) && port is >= 0x3D0 and <= 0x3DF) return 0xFF;
        return port switch
        {
            0x60 or 0x64 => KeyboardController.In(port),
            0x70 or 0x71 => Cmos.In(port),
            0x80 => _manufacturingStatus,
            0x3B4 or 0x3B5 or 0x3BA when Ega is not null => Ega.In(port),
            0x3B4 => MdaCrtc.SelectedRegister,
            0x3B5 => MdaCrtc.In(1),
            0x3BA when _herculesAdapterPresent => (byte)(ReadMdaStatus() | (MdaCrtc.VSync ? 0 : 0x80)),
            0x3BA => ReadMdaStatus(),
            >= 0x1F0 and <= 0x1F7 or 0x3F6 => HardDiskController.In(port),
            0x3F4 or 0x3F5 or 0x3F7 => Fdc.In(port),
            >= 0x40 and <= 0x43 => Pit.In(port),
            0x61 => (byte)((_systemControlPortB & 0x0F) | (Ppi.PortBInput & 0xF0)),
            0x62 => Ppi.In(2),
            0x63 => Ppi.In(3),
            >= 0x3C0 and <= 0x3CF or 0x3D4 or 0x3D5 or 0x3DA when Ega is not null => Ega.In(port),
            0x3D4 => CgaCrtc.SelectedRegister,
            0x3D5 => CgaCrtc.In(1),
            0x3DA => ReadCgaStatus(),
            0x20 or 0x21 or 0xA0 or 0xA1 => InterruptController.In(port),
            <= 0x0F or >= 0x80 and <= 0x8F or >= 0xC0 and <= 0xDF => Dma.In(port),
            0x92 when _systemControlPortAPresent => _systemControlPortA,
            _ when _lpt1Ports is not null && Handles(_lpt1Ports, port) => Lpt1!.In(port),
            >= 0x170 and <= 0x177 or 0x376 when CdController is not null => CdController.In(port),
            _ when _adLibPorts is not null && Handles(_adLibPorts, port) => AdLib!.In(port),
            _ when _com1Ports is not null && Handles(_com1Ports, port) => Com1!.In(port),
            _ when _com2Ports is not null && Handles(_com2Ports, port) => Com2!.In(port),
            >= 0x310 and <= 0x317 when VirtMouse is not null => VirtMouse.In(port),
            _ when Ne2000 is not null && (ushort)(port - _ne2000Base) < 32 => Ne2000.In(port),
            _ => 0xFF
        };
    }

    public void Out(ushort port, byte value)
    {
        BeforeDeviceAccess?.Invoke();
        OutCore(port, value);
    }

    private void OutCore(ushort port, byte value)
    {
        if ((_mdaAdapterPresent || _herculesAdapterPresent) && port is >= 0x3D0 and <= 0x3DF) return;
        switch (port)
        {
            case 0x60 or 0x64: KeyboardController.Out(port, value); break;
            case 0x70 or 0x71: Cmos.Out(port, value); break;
            case 0x80:
                _manufacturingStatus = value;
                Post.Out(port, value);
                break;
            case 0xF0: InterruptController.ClearIrq(13); break; // kasuje zajętość/błąd 80287 (BIOS: OUT F0h,0 przed INT 2)
            case 0xF1: _fpu?.Reset(); InterruptController.ClearIrq(13); break; // RESET 80287
            case >= 0x1F0 and <= 0x1F7 or 0x3F6: HardDiskController.Out(port, value); break;
            case 0x3F2 or 0x3F4 or 0x3F5 or 0x3F7: Fdc.Out(port, value); break;
            case >= 0x40 and <= 0x43:
                Pit.Out(port, value);
                if ((port & 3) is 2 or 3) Ppi.SetPortCInput(5, Pit.Channel2Output);
                break;
            case 0x61:
                _systemControlPortB = (byte)(value & 0x0F);
                Ppi.Out(1, value);
                Pit.SetGate(2, (value & 0x01) != 0);
                break;
            case 0x62: Ppi.Out(2, value); break;
            case 0x63: Ppi.Out(3, value); break;
            case >= 0x3C0 and <= 0x3CF or 0x3B4 or 0x3B5 or 0x3BA or 0x3D4 or 0x3D5 or 0x3DA when Ega is not null: Ega.Out(port, value); break;
            case 0x3D4 or 0x3D5: CgaCrtc.Out((ushort)(port - 0x3D4), value); break;
            case 0x3D8 when _mdaAdapterPresent || _herculesAdapterPresent: break;
            case 0x3D9 when _mdaAdapterPresent || _herculesAdapterPresent: break;
            case 0x3D8:
                _cgaModeControl = value;
                if ((_cgaModeControl & 1) != 0 && _cgaClockRemainder >= 8)
                {
                    CgaCrtc.Advance(1);
                    _cgaClockRemainder -= 8;
                }
                Video.SetCgaMode(value);
                Video.SetCgaBlinkEnabled((value & 0x20) != 0);
                Video.SetVideoEnabled(false, (value & 0x08) != 0);
                break;
            case 0x3D9: Video.SetCgaColorSelect(value); break;
            case 0x3B4 or 0x3B5 or 0x3B8 when !_mdaAdapterPresent && !_herculesAdapterPresent && Ega is not null: break;
            case 0x3BF when _herculesAdapterPresent: Video.SetHerculesConfiguration(value); break;
            case 0x3B8:
                _mdaModeControl = (byte)(value & (_herculesAdapterPresent ? 0x2F : 0x2D));
                Video.SetHerculesMode(_herculesAdapterPresent && (_mdaModeControl & 0x02) != 0);
                Video.SelectAdapter(true, MdaCrtc.StartAddress);
                Video.SetMonochromeBlinkEnabled((value & 0x20) != 0);
                Video.SetVideoEnabled(true, (value & 0x08) != 0);
                break;
            case 0x3B4 or 0x3B5:
                Video.SelectAdapter(true, MdaCrtc.StartAddress);
                MdaCrtc.Out((ushort)(port - 0x3B4), value);
                Video.SetStartAddress(MdaCrtc.StartAddress);
                break;
            case 0x20 or 0x21 or 0xA0 or 0xA1: InterruptController.Out(port, value); break;
            case <= 0x0F or >= 0x80 and <= 0x8F or >= 0xC0 and <= 0xDF: Dma.Out(port, value); break;
            // IBM PS/2 Model 50 Technical Reference, System Control Port A (hex 0092), fig. 3-25; PS/2 boards only (the 5170 has no such port):
            // bits 7,6 = fixed-disk lights (latch, 0 after reset), bit 5 and 2 reserved (0), bit 4 = watchdog timeout (read only, not modelled: 0),
            // bit 3 = security lock latch (once set it is cleared only by a power-on reset, never by a write or by the hot reset),
            // bit 1 = alternate gate A20 (0 after reset; ORed here with the 8042 output port, see A20Enabled),
            // bit 0 = alternate hot reset: a 0->1 write pulses a CPU reset (only the CPU, the bus is not reset, so A20 is kept), the latch STAYS 1
            // after that reset and reads back (POST: 0 = cold start, 1 = return from protected mode); a system reset (Reset) or a write of 0 clears it.
            // The figure does not say whether the hot reset clears A20; the current behaviour (CPU-only reset, A20 kept) is retained.
            // Reset() cannot tell a power-on from a reset button, so it clears bit 3 too (documented gap).
            case 0x92 when _systemControlPortAPresent:
                var pulse = (value & 1) != 0 && (_systemControlPortA & 1) == 0;
                _systemControlPortA = (byte)((value & 0xC3) | (_systemControlPortA & 0x08) | (value & 0x08));
                if (pulse) ResetRequested?.Invoke();
                break;
            case var _ when _lpt1Ports is not null && Handles(_lpt1Ports, port): Lpt1!.Out(port, value); break;
            case >= 0x170 and <= 0x177 or 0x376 when CdController is not null: CdController.Out(port, value); break;
            case var _ when _adLibPorts is not null && Handles(_adLibPorts, port): AdLib!.Out(port, value); break;
            case var _ when _com1Ports is not null && Handles(_com1Ports, port): Com1!.Out(port, value); break;
            case var _ when _com2Ports is not null && Handles(_com2Ports, port): Com2!.Out(port, value); break;
            case >= 0x310 and <= 0x317 when VirtMouse is not null: VirtMouse.Out(port, value); break;
            case var _ when Ne2000 is not null && (ushort)(port - _ne2000Base) < 32: Ne2000.Out(port, value); break;
        }
    }

    /// <summary>Port należy do urządzenia? Indeksowa pętla: bez enumeratora (alokacji) na gorącej ścieżce.</summary>
    private static bool Handles(IReadOnlyList<PortRange> ranges, ushort port)
    {
        for (var index = 0; index < ranges.Count; index++)
        {
            if (ranges[index].Contains(port)) return true;
        }
        return false;
    }

    public ushort InWord(ushort port)
    {
        if (port == _ne2000Data)
        {
            BeforeDeviceAccess?.Invoke();
            return Ne2000!.InWord(port);
        }
        if (CdController is not null && port == 0x170)
        {
            BeforeDeviceAccess?.Invoke();
            return CdController.InWord(port);
        }
        if (port is >= 0x1F0 and <= 0x1F7)
        {
            BeforeDeviceAccess?.Invoke();
            return HardDiskController.InWord(port);
        }
        return (ushort)(In(port) | (In(unchecked((ushort)(port + 1))) << 8));
    }

    public void OutWord(ushort port, ushort value)
    {
        if (port == _ne2000Data)
        {
            BeforeDeviceAccess?.Invoke();
            Ne2000!.OutWord(port, value);
            return;
        }
        if (CdController is not null && port == 0x170)
        {
            BeforeDeviceAccess?.Invoke();
            CdController.OutWord(port, value);
            return;
        }
        if (port is >= 0x1F0 and <= 0x1F7)
        {
            BeforeDeviceAccess?.Invoke();
            HardDiskController.OutWord(port, value);
            return;
        }
        Out(port, (byte)value);
        Out(unchecked((ushort)(port + 1)), (byte)(value >> 8));
    }

    public void Reset()
    {
        _systemControlPortA = 0;
        _systemControlPortB = 0;
        _manufacturingStatus = 0;
        _mdaModeControl = 0x29;
        KeyboardController.Reset();
        KeyboardInput.Reset();
        Cmos.Reset();
        Cmos.SetMonochromeDisplay(_mdaAdapterPresent || _herculesAdapterPresent);
        HardDiskController.Reset();
        CdController?.Reset();
        Ne2000?.Reset();
        Pit.Reset();
        SpeakerSound.Reset();
        Ppi.Reset();
        Ppi.PortBInput = 0;
        Pit.SetGate(2, false);
        SetTimer2Status(Pit.Channel2Output);
        Fdc.Reset();
        Post.Reset();
        Video.Reset();
        Video.ConfigureHercules(_herculesAdapterPresent);
        if (_mdaAdapterPresent || _herculesAdapterPresent) Video.SelectAdapter(true);
        Ega?.Reset();
        CgaCrtc.Reset();
        MdaCrtc.Reset();
        _cgaModeControl = 0x29;
        _pcClockRemainder = _cgaClockRemainder = _mdaClockRemainder = 0;
        _refreshStallCycles = 0;
        _dmaStallCycles = 0;
        Ppi.SetPortCInput(5, Pit.Channel2Output);
        ConfigureCrtc(CgaCrtc, false);
        ConfigureCrtc(MdaCrtc, true);
        InterruptController.Reset();
        _fpu?.Reset();
        Dma.Reset();
        AdLib?.Reset();
        Com1?.Reset();
        Com2?.Reset();
        Lpt1?.Reset();
        SerialMouse?.Reset();
        VirtMouse?.Reset();
    }

    /// <summary>Przesuwa urządzenia o <paramref name="cycles"/> taktów zegara CPU (6 MHz); PIT, PPI i karty działają na zegarze PC 4,77 MHz.</summary>
    // perf-reviewed 2026-12-04: NE2000 (T16 stage 4) off = one null check in Advance, Reset and (last, only for unknown ports) In/Out, one int compare in InWord/OutWord (_ne2000Data == -1). Measured (Release, AtBusPerformanceTests, best of 5, 3 runs, before -> after): Advance(6) x 5 M @ 6 MHz 588-613 -> 589-600 ms, @ 10 MHz 449-456 -> 459-469 ms; In/Out unknown port x 5 M 55.3-57.1 -> 56.8-61.7 ms; Machine.Run 3 M cycles 26.7-30.3 -> 26.7-30.2 ms; 0 B allocated both. The ~2-3 % on the two micro loops is at the edge of run-to-run noise.
    // perf-reviewed 2026-12-04: COM1 i mysz dostają teraz takty zegara bazowego (pcCycles, już policzone), bez dodatkowej pracy; port 92h i LPT1 to jedna gałąź na readonly bool/null
    // w In/Out, a Handles(...) nie buduje już listy zakresów przy każdym nieznanym porcie z COM1/AdLib (było 120 MB / 15 M operacji). Pomiar (Release, AtBusPerformanceTests, najlepszy z 5):
    // Advance(6) x 5 M @ 6 MHz 629-755 -> 617-665 ms, @ 10 MHz 466-484 -> 471-480 ms (szum); In/Out port x 5 M 56-64 -> 54-58 ms, z COM1 114 ms/120 MB -> 97 ms/0 B; Machine.Run 3 M taktów 28-37 -> 27-32 ms.
    // perf-reviewed 2026-12-22: CGA clock selection, Release Advance(6) × 5 M at 6 MHz, best of 5: 564.34 -> 496.40 ms, 0 B; single paired run.
    public void Advance(long cycles)
    {
        var scaled = cycles * PcMachine.ClockHz + _pcClockRemainder;
        var pcCycles = scaled / _cpuClockHz;
        _pcClockRemainder = scaled % _cpuClockHz;
        KeyboardController.Advance(cycles);
        KeyboardInput.Advance(cycles);
        Cmos.Advance(cycles);
        HardDiskController.Advance(cycles);
        CdController?.Advance(cycles);
        Ne2000?.Advance(cycles);
        Pit.Advance(pcCycles, SpeakerSound);
        Ppi.Advance(pcCycles);
        if (pcCycles > 0)
        {
            Ega?.Advance(pcCycles);
            AdLib?.Advance(pcCycles); // SB jest tym samym obiektem
            Com1?.Advance(pcCycles); // UART and mouse count on the 4.77 MHz base clock they were built with (as in PcBus), not on CPU cycles
            Com2?.Advance(pcCycles);
            SerialMouse?.Advance(pcCycles);
            // perf-reviewed 2026-12-06: single null check when off
            VirtMouse?.Advance(pcCycles);
        }
        Fdc.Advance(cycles);
        InterruptController.Advance(cycles);
        Dma.Advance(cycles);
        if (_cpu is { CanAcceptMaskableInterrupt: true } cpu && InterruptController.TryAcknowledge(out var vector))
        {
            cpu.RaiseMaskableInterrupt(vector);
            InterruptAcknowledged?.Invoke(vector);
        }
        if (pcCycles > 0)
        {
            // Jeden znak trwa 8 kropek w tekście 80-kolumnowym, w pozostałych trybach 16.
            long cgaClocks;
            if ((_cgaModeControl & 1) != 0)
            {
                cgaClocks = pcCycles / 8 * 3;
                var remainder = _cgaClockRemainder + pcCycles % 8 * 3;
                cgaClocks += remainder / 8;
                _cgaClockRemainder = remainder % 8;
            }
            else
            {
                cgaClocks = pcCycles / 16 * 3;
                var remainder = _cgaClockRemainder + pcCycles % 16 * 3;
                cgaClocks += remainder / 16;
                _cgaClockRemainder = remainder % 16;
            }
            if (cgaClocks > 0) CgaCrtc.Advance(cgaClocks);

            if (_mdaAdapterPresent || _herculesAdapterPresent)
            {
                // MDA: znak 98 kropek przy 18,432 MHz.
                var mdaClocks = pcCycles / PcMachine.ClockHz * MdaCharacterClockHz;
                var mdaRemainder = _mdaClockRemainder + pcCycles % PcMachine.ClockHz * MdaCharacterClockHz;
                mdaClocks += mdaRemainder / PcMachine.ClockHz;
                _mdaClockRemainder = mdaRemainder % PcMachine.ClockHz;
                if (mdaClocks > 0) MdaCrtc.Advance(mdaClocks);
            }
        }
    }

    // Impuls resetu z 8042 (FEh) resetuje system; klawiatura po nim robi BAT i wysyła AAh (BIOS po AEh czeka na ten bajt).
    private void OnResetRequested()
    {
        KeyboardController.SignalKeyboardBat();
        ResetRequested?.Invoke();
    }

    private void OnTimerOutputChanged(int channel, bool output)
    {
        // 8259 w trybie zboczowym trzyma IRR tylko, dopóki linia IR jest wysoka: spadek OUT0 kasuje niezgłoszone jeszcze IRQ0.
        if (channel == 0)
        {
            if (output) InterruptController.RequestIrq(0);
            else InterruptController.ClearIrq(0);
        }
        // AT refresh logic owns the bus directly. It does not use DMA channel 0.
        // IBM 5170 Technical Reference, sections 1-7 and 1-22.
        if (channel == 1 && output)
        {
            Ppi.PortBInput ^= 0x10;
            // A pending refresh request is latched until the CPU yields the bus.
            if (_refreshStalls) _refreshStallCycles = 8;
        }
        if (channel == 2)
        {
            Ppi.SetPortCInput(5, output);
            SetTimer2Status(output);
        }
    }

    public long TakeStallCycles(long cpuCycles)
    {
        var cycles = _refreshStallCycles + _dmaStallCycles;
        _refreshStallCycles = 0;
        _dmaStallCycles = 0;
        return cycles;
    }

    // Five DMA clocks at half the CPU clock per byte or word; excludes arbitration and extra READY waits.
    private void RecordDmaTransfer()
    {
        if (_dmaStalls) _dmaStallCycles += 10;
    }

    private void SetTimer2Status(bool high) =>
        Ppi.PortBInput = (byte)((Ppi.PortBInput & ~0x20) | (high ? 0x20 : 0));

    private byte ReadCgaStatus() => (byte)(((_cgaModeControl & 0x08) == 0 || !CgaCrtc.DisplayEnable ? 0x01 : 0) | (CgaCrtc.VSync ? 0x08 : 0) | 0x04);

    private byte ReadMdaStatus() => (byte)((MdaCrtc.HSync ? 0x01 : 0) | ((_mdaModeControl & 0x08) != 0 && MdaCrtc.DisplayEnable ? 0x08 : 0));

    private static void ConfigureCrtc(Crtc6545 crtc, bool monochrome)
    {
        ReadOnlySpan<byte> registers = monochrome
            ? [0x61, 0x50, 0x52, 0x0F, 0x19, 0x06, 0x19, 0x19, 0x02, 0x0D, 0x0B, 0x0C, 0, 0, 0, 0]
            : [0x71, 0x50, 0x5A, 0x0A, 0x1F, 0x06, 0x19, 0x1C, 0x02, 0x07, 0x06, 0x07, 0, 0, 0, 0];
        for (var i = 0; i < registers.Length; i++) { crtc.Out(0, (byte)i); crtc.Out(1, registers[i]); }
    }

    /// <summary>Kanał DMA Sound Blastera (8-bitowy, domyślnie 1): transfer bajtu z lub do pamięci spod adresu kontrolera DMA AT.</summary>
    private sealed class AtSoundBlasterDma(AtBus bus, int channel, int wordChannel) : ISoundBlasterDma
    {
        public bool ReadByte(out byte value, out bool terminalCount)
        {
            value = 0;
            if (!bus.Dma.TryNextAddress(channel, out var address, out terminalCount)) return false;
            value = bus.Read(address);
            bus.RecordDmaTransfer();
            return true;
        }

        public bool WriteByte(byte value, out bool terminalCount)
        {
            if (!bus.Dma.TryNextAddress(channel, out var address, out terminalCount)) return false;
            bus.Write(address, value);
            bus.RecordDmaTransfer();
            return true;
        }

        public bool ReadWord(out ushort value, out bool terminalCount)
        {
            value = 0;
            if (!bus.Dma.TryNextAddress(wordChannel, out var address, out terminalCount)) return false;
            value = (ushort)(bus.Read(address) | bus.Read(address + 1) << 8);
            bus.RecordDmaTransfer();
            return true;
        }

        public bool WriteWord(ushort value, out bool terminalCount)
        {
            if (!bus.Dma.TryNextAddress(wordChannel, out var address, out terminalCount)) return false;
            bus.Write(address, (byte)value);
            bus.Write(address + 1, (byte)(value >> 8));
            bus.RecordDmaTransfer();
            return true;
        }
    }

    /// <summary>Kanał 2 DMA (FDC) w trybie AT: adres ze strony i licznika 8237.</summary>
    private sealed class AtFloppyDma(AtBus bus) : IFdcDma
    {
        public bool Write(byte value, out bool terminalCount)
        {
            if (!bus.Dma.TryNextAddress(2, out var address, out terminalCount)) return false;
            bus.Write(address, value);
            bus.RecordDmaTransfer();
            return true;
        }

        public bool Read(out byte value, out bool terminalCount)
        {
            if (!bus.Dma.TryNextAddress(2, out var address, out terminalCount)) { value = 0; return false; }
            value = bus.Read(address);
            bus.RecordDmaTransfer();
            return true;
        }
    }
}
