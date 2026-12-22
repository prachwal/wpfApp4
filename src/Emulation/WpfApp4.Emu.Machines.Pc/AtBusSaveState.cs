using System.Text.Json.Serialization;
using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Cpu.I8086.Fpu;
using WpfApp4.Emu.Cpu.I80386;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;
using WpfApp4.Emu.Music.AdLib;
using WpfApp4.Emu.Devices.Network;

namespace WpfApp4.Emu.Machines.Pc;

public sealed record AtBusRamPage(int Index, byte[] Data);

/// <summary>State of an IBM PC/AT bus. Firmware and mounted images remain external.</summary>
public sealed record AtBusSaveState(string ProfileKey, int RamBytes, long CpuClockHz, string BiosSha256, string? EgaBiosSha256,
    byte[] Ram, long PcClockRemainder, long CgaClockRemainder,
    long MdaClockRemainder, long RefreshCycles, byte SystemControlPortA, byte SystemControlPortB,
    byte ManufacturingStatus, byte CgaModeControl, byte MdaModeControl,
    PcVideoState Video, [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] EgaAdapterState? Ega, CascadedPic8259State Pic, AtDmaControllerState Dma,
    Kbc8042State KeyboardController, AtKeyboardConsoleState KeyboardInput, Cmos146818State Cmos, Wd1003ControllerState HardDiskController,
    Pit8253State Pit, Ppi8255State Ppi, Crtc6545State CgaCrtc, Crtc6545State MdaCrtc,
    Fdc765State Fdc, PostCodePortState Post,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VgaAdapterState? Vga = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Fpu80287Snapshot? Fpu = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Cpu80386Model? CpuModel = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Fpu80387Snapshot? Fpu387 = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AtapiCdControllerState? Cd = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AtBusRamPage[]? ExtendedRamPages = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] AdLibOpl2State? AdLib = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SoundBlasterState? SoundBlaster = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] SoundBlasterConfig? SoundBlasterConfiguration = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcSerialBusState? Serial = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] Ne2000State? Ne2000 = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] VirtualAbsoluteMouseState? VirtMouse = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] ParallelPortState? Lpt1 = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] int? Lpt1Irq = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? SystemControlPortAPresent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] bool? MdaAdapterPresent = null,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long RefreshStallCycles = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingDefault)] long DmaStallCycles = 0,
    [property: JsonIgnore(Condition = JsonIgnoreCondition.WhenWritingNull)] PcSpeakerSoundState? SpeakerSound = null);
