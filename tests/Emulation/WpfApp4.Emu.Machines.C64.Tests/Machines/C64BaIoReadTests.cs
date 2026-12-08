using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using Xunit;

namespace WpfApp4.Emu.Machines.C64.Tests.Machines;

public sealed class C64BaIoReadTests
{
    /// <summary>
    /// The PLA selects I/O for a read only while BA is high (every I/O read term holds BA, the write terms do not), so
    /// the reads the 6510 repeats while the VIC stops it must not clear the CIA interrupt flags.
    /// </summary>
    [Fact]
    public void CiaInterruptFlag_SurvivesAnIcrReadHeldByABadLine()
    {
        const int period = 997; // longer than a bad line and the poll loop, and drifting against the raster
        // $E000: screen on ; CIA2 timer A free running ; then count every poll that finds its flag at $C000/$C001.
        byte[] program =
        [
            0xA9, 0x1B, 0x8D, 0x11, 0xD0,                                     // LDA #$1B ; STA $D011
            0xA9, (period - 1) & 0xFF, 0x8D, 0x04, 0xDD,                      // timer A latch
            0xA9, (period - 1) >> 8, 0x8D, 0x05, 0xDD,
            0xA9, 0x11, 0x8D, 0x0E, 0xDD,                                     // force load and start
            0xAD, 0x0D, 0xDD, 0x29, 0x01, 0xF0, 0xF9,                         // $E014: LDA $DD0D ; AND #1 ; BEQ $E014
            0xEE, 0x00, 0xC0, 0xD0, 0x03, 0xEE, 0x01, 0xC0, 0x4C, 0x14, 0xE0, // INC $C000/1 ; JMP $E014
        ];
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(program));
        var bus = built.Machine.Bus;
        bus.Write(0xC000, 0);
        bus.Write(0xC001, 0);

        built.Machine.Run(2_000_000, CancellationToken.None);

        var expected = (int)(built.Machine.TotalCpuCycles / period);
        Assert.InRange(bus.Read(0xC000) | (bus.Read(0xC001) << 8), expected - 1, expected);
    }
}
