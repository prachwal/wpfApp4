using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Crtc;
using WpfApp4.Emu.Devices.Fdc;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Machines.Pc;

/// <summary>State of the fixed IBM PC/AT 5170 EGA baseline. Firmware and mounted floppy images remain external.</summary>
public sealed record AtBusSaveState(string ProfileKey, int RamBytes, long CpuClockHz, string BiosSha256, string? EgaBiosSha256,
    byte[] Ram, long PcClockRemainder, long CgaClockRemainder,
    long MdaClockRemainder, long RefreshCycles, byte SystemControlPortA, byte SystemControlPortB,
    byte ManufacturingStatus, byte CgaModeControl, byte MdaModeControl,
    PcVideoState Video, EgaAdapterState Ega, CascadedPic8259State Pic, AtDmaControllerState Dma,
    Kbc8042State KeyboardController, AtKeyboardConsoleState KeyboardInput, Cmos146818State Cmos, Wd1003ControllerState HardDiskController,
    Pit8253State Pit, Ppi8255State Ppi, Crtc6545State CgaCrtc, Crtc6545State MdaCrtc,
    Fdc765State Fdc, PostCodePortState Post);
