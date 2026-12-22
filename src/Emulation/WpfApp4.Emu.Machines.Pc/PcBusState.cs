using System.Text.Json.Serialization;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Devices.Cassette;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Music.AdLib;

namespace WpfApp4.Emu.Machines.Pc;

public sealed record PcFirmwareState(string BiosSha256, string? EgaSha256, string? XtIdeSha256,
    uint XtIdeRomAddress, bool MdaAdapter, bool HerculesAdapter);

/// <summary>
/// Migawka całej magistrali IBM PC/XT: RAM, układy (PIC, PIT, PPI, DMA, FDC, POST), karta wideo i CRTC, rejestry trybu
/// i reszta zegarów przeliczeń. CPU jest osobno (<see cref="PcSaveState"/>). Konfiguracja (MDA, Hercules, ROM-y) musi się zgadzać.
/// </summary>
public sealed record PcBusState(
    bool MdaAdapter,
    byte[] Ram,
    byte[] DmaPage,
    byte CgaModeControl,
    byte MdaModeControl,
    long CgaClockRemainder,
    long MdaClockRemainder,
    long CgaPendingClocks,
    long MdaPendingClocks,
    PcVideoState Video,
    Pic8259State Pic,
    Pit8253State Pit,
    Ppi8255State Ppi,
    Dma8237State Dma,
    Crtc6545State CgaCrtc,
    Crtc6545State MdaCrtc,
    Fdc765State Fdc,
    PostCodePortState Post,
    XtIdeControllerState? XtIde = null,
    PcGamePortState? GamePort = null,
    McgaAdapterState? Mcga = null,
    long PcClockRemainder = 0,
    long CpuClockHz = 0,
    EgaAdapterState? Ega = null,
    CovoxState? Covox = null,
    ushort CovoxDataPort = 0,
    ParallelPortState? Lpt1 = null,
    AdLibOpl2State? AdLib = null,
    SoundBlasterState? SoundBlaster = null,
    SoundBlasterConfig? SoundBlasterConfiguration = null,
    VgaAdapterState? Vga = null,
    PcLptPrinterState? LptPrinter = null,
    Fpu8087Snapshot? Fpu = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcSerialBusState? Serial = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VirtualAbsoluteMouseState? VirtMouse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Lpt1Irq = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] CassetteDeckState? Cassette = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? AtCompatibleFdc = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcFirmwareState? Firmware = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcSpeakerSoundState? SpeakerSound = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcBusTimingState? Timing = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool NmiEnabled = false,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] bool Ps2Planar = false);
