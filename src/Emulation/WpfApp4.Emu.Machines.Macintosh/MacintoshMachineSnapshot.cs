using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Devices.Via6522;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Chips;

namespace WpfApp4.Emu.Machines.Macintosh;

public sealed record MacintoshMachineSnapshot(CpuSnapshot Cpu, byte[] Ram, Via6522State Via, bool Overlay, long FrameCycles, long ViaClockRemainder, uint[] Frame, short[] Audio, int AudioRead, int AudioCount, int RasterLine = 0, int RasterCycle = 0, Scc8530Snapshot? Scc = null, long Ca2ClockRemainder = 0, MacRtcSnapshot? Rtc = null, MacKeyboardSnapshot? Keyboard = null, MacMouseSnapshot? Mouse = null, MacIwmSnapshot? Iwm = null);
