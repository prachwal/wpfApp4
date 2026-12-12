using System.Text;
using WpfApp4.Emu.Devices.Nes;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// blargg test ROMs that report through PRG-RAM: $6000 = $80 while running, 0 = passed, anything else = failure code;
/// $6001-$6003 = DE B0 61; text from $6004 (nesdev "Emulator tests"). ROMs live outside the repo in NESREF_DIR.
/// </summary>
internal static class BlarggRunner
{
    public const int EmulatedSeconds = 10;

    public static (int Status, string Text, double Seconds) Run(string relativePath, int emulatedSeconds = EmulatedSeconds) =>
        RunCartridge(File.ReadAllBytes(NesRef.Resolve(relativePath)), emulatedSeconds);

    /// <summary>
    /// Runs an iNES file on the NTSC profile for at most <paramref name="emulatedSeconds"/> of emulated time and reads the $6000 protocol: the
    /// status is read every 1024 instructions once $6001-$6003 hold DE B0 61, and the run ends when the status leaves $80 after it was seen.
    /// A ROM that never finishes returns its last status ($80 while running, -1 if the signature never appeared) instead of throwing.
    /// </summary>
    public static (int Status, string Text, double Seconds) RunCartridge(byte[] cartridgeFile, int emulatedSeconds = EmulatedSeconds)
    {
        var profile = NesProfile.All[0];
        var machine = NesMachine.Create(profile, cartridgeFile);
        var bus = machine.Bus;
        long limit = emulatedSeconds * profile.Timing.MasterClockHz;
        bool seenRunning = false;
        int status = -1;
        int steps = 0;
        while (bus.MasterClock < limit)
        {
            machine.Cpu.Step();
            if ((++steps & 0x3FF) != 0)
            {
                continue;
            }

            if (bus.Peek(0x6001) != 0xDE || bus.Peek(0x6002) != 0xB0 || bus.Peek(0x6003) != 0x61)
            {
                continue;
            }

            status = bus.Peek(0x6000);
            if (status == 0x80)
            {
                seenRunning = true;
            }
            else if (seenRunning)
            {
                break;
            }
        }

        var text = new StringBuilder();
        for (ushort address = 0x6004; address < 0x7000; address++)
        {
            byte b = bus.Peek(address);
            if (b == 0)
            {
                break;
            }

            text.Append((char)b);
        }

        double seconds = bus.MasterClock / (double)profile.Timing.MasterClockHz;
        return (status, text.ToString(), seconds);
    }

    /// <summary>
    /// The $6000 protocol with the reset button (nesdev "Emulator tests"): $80 running, $81 wants the reset button at least 100 ms from now,
    /// 0-$7F final. Presses reset when asked and runs for at most 30 s emulated; a timeout returns the last status.
    /// </summary>
    public static (int Status, string Text, double Seconds) RunWithResets(string relativePath)
    {
        var profile = NesProfile.All[0];
        var machine = NesMachine.Create(profile, File.ReadAllBytes(NesRef.Resolve(relativePath)));
        var bus = machine.Bus;
        long hz = profile.Timing.MasterClockHz;
        long limit = 30 * hz;
        bool seenRunning = false;
        bool resetPressed = false; // $6000 keeps its old $81 until the ROM has restarted and written $80
        int status = -1;
        int steps = 0;
        while (bus.MasterClock < limit)
        {
            machine.Cpu.Step();
            if ((++steps & 0x3F) != 0 || bus.Peek(0x6001) != 0xDE || bus.Peek(0x6002) != 0xB0 || bus.Peek(0x6003) != 0x61)
            {
                continue;
            }

            status = bus.Peek(0x6000);
            if (status == 0x81 && !resetPressed)
            {
                long until = bus.MasterClock + (hz / 10) + (hz / 50);
                while (bus.MasterClock < until)
                {
                    machine.Cpu.Step();
                }

                machine.Reset();
                seenRunning = false;
                resetPressed = true;
                continue;
            }

            if (status == 0x80)
            {
                seenRunning = true;
                resetPressed = false;
            }
            else if (seenRunning && status != 0x81)
            {
                break;
            }
        }

        var text = new StringBuilder();
        for (ushort address = 0x6004; address < 0x7000; address++)
        {
            byte b = bus.Peek(address);
            if (b == 0)
            {
                break;
            }

            text.Append((char)b);
        }

        // Without a final status after the run was seen, report it as a timeout (-1) so it cannot pass.
        return (seenRunning ? status : -1, text.ToString(), bus.MasterClock / (double)hz);
    }

    public static void AssertPassesWithResets(string relativePath)
    {
        var (status, text, seconds) = RunWithResets(relativePath);
        Assert.True(status == 0, $"{relativePath}: status {status} after {seconds:F2} s emulated.{Environment.NewLine}{text}");
    }

    /// <summary>The first nametable as text: one line per row, tile index = ASCII code, blank tiles are spaces.</summary>
    public static string ScreenText(NesBus bus)
    {
        var text = new StringBuilder();
        for (int row = 0; row < 30; row++)
        {
            var line = new StringBuilder();
            for (int column = 0; column < 32; column++)
            {
                byte tile = bus.Ppu.Mapper.PpuPeek((ushort)(0x2000 + (row * 32) + column));
                line.Append(tile is >= 32 and < 127 ? (char)tile : ' ');
            }

            text.AppendLine(line.ToString().TrimEnd());
        }

        return text.ToString();
    }

    public static void AssertPasses(string relativePath, int emulatedSeconds = EmulatedSeconds)
    {
        var (status, text, seconds) = Run(relativePath, emulatedSeconds);
        Assert.True(status == 0, $"{relativePath}: status {status} after {seconds:F2} s emulated.{Environment.NewLine}{text}");
    }

    /// <summary>
    /// The 2005 blargg ROMs (vbl_nmi_timing) do not use PRG-RAM: they leave the result in zero page $F8 (1 = passed,
    /// otherwise the failure number), show it on screen, beep that many times and then sit in <c>exit: jmp exit</c>.
    /// The run ends when the CPU executes a JMP to itself with the result byte set and NMI off: some ROMs wait for an NMI in
    /// such a loop and store a provisional result before each check, while the final <c>forever</c> loop disables NMI. The result lives at $F8 in vbl_nmi_timing and at $F0 in blargg_ppu_tests_2005.09.15b.
    /// </summary>
    public static (int Result, double Seconds) RunUntilSelfJump(string relativePath, int resultAddress = 0xF8)
    {
        var machine = NesMachine.Create(NesProfile.All[0], File.ReadAllBytes(NesRef.Resolve(relativePath)));
        var bus = machine.Bus;
        long limit = EmulatedSeconds * NesRegionTiming.Ntsc.MasterClockHz;
        bool ended = false;
        while (bus.MasterClock < limit)
        {
            ushort pc = (ushort)machine.Cpu.ProgramCounter;
            if (bus.Peek(pc) == 0x4C && bus.Peek((ushort)(pc + 1)) == (byte)pc && bus.Peek((ushort)(pc + 2)) == (byte)(pc >> 8)
                && bus.Ram[resultAddress] != 0 && !bus.Ppu.NmiEnabled)
            {
                ended = true;
                break;
            }

            machine.Cpu.Step();
        }

        // A timeout must fail: a provisional result of 1 would otherwise pass without the ROM having finished.
        if (!ended)
        {
            Assert.Fail($"{relativePath}: no final self-jump within {EmulatedSeconds} s emulated (result byte {bus.Ram[resultAddress]}).");
        }

        return (bus.Ram[resultAddress], bus.MasterClock / (double)NesRegionTiming.Ntsc.MasterClockHz);
    }

    public static void AssertTimingRomPasses(string relativePath, int resultAddress = 0xF8)
    {
        var (result, seconds) = RunUntilSelfJump(relativePath, resultAddress);
        Assert.True(result == 1, $"{relativePath}: result {result} (1 = passed) after {seconds:F2} s emulated.");
    }
}
