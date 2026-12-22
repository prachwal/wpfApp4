using System.Security.Cryptography;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class PcDeterminismTests
{
    private static BuiltMachine Build(bool exactTiming)
    {
        var bios = new byte[0x10000];
        // Poll 201h until the one-shots expire, then write a changing byte to CGA VRAM.
        byte[] program = [
            0xB8, 0x00, 0xB8, 0x8E, 0xC0, 0x31, 0xFF, 0x31, 0xDB, 0xBA, 0x01, 0x02,
            0x30, 0xC0, 0xEE, 0xEC, 0xA8, 0x0F, 0x75, 0xFB, 0xFE, 0xC3, 0x30, 0xD8, 0xAA, 0xEB, 0xF1
        ];
        program.CopyTo(bios, 0);
        new byte[] { 0xEA, 0, 0, 0, 0xF0 }.CopyTo(bios, 0xFFF0);
        var built = PcMachine.Create(new MachineProfile(PcMachine.ProfileName, "8086", PcMachine.ClockHz, [], [], []),
            bios, new PcHardware(GameJoystick: true, XtSwitches: true, ExactTiming: exactTiming));
        var bus = (PcBus)built.Machine.Bus;
        bus.Out(0x3D8, 0x0A);
        return built;
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void SameInputs_ShouldProduceIdenticalCyclesAndRasterHashes(bool exactTiming)
    {
        var first = Build(exactTiming);
        var second = Build(exactTiming);
        var hashes = new List<string>();
        for (var frame = 0; frame < 4; frame++)
        {
            var input = frame % 2 == 0 ? JoystickButtons.Right | JoystickButtons.Fire : JoystickButtons.Left;
            ((PcBus)first.Machine.Bus).SetJoystick(1, input);
            ((PcBus)second.Machine.Bus).SetJoystick(1, input);
            var firstRun = first.Machine.Run(80_000, CancellationToken.None);
            var secondRun = second.Machine.Run(80_000, CancellationToken.None);
            Assert.Equal(firstRun.CyclesExecuted, secondRun.CyclesExecuted);
            Assert.Equal(first.Machine.TotalCpuCycles, second.Machine.TotalCpuCycles);
            var firstPixels = new byte[ICgaGraphicsDisplay.GraphicsWidth * ICgaGraphicsDisplay.GraphicsHeight];
            var secondPixels = new byte[firstPixels.Length];
            ((PcVideo)first.Devices["video"]).CopyGraphicsFrameTo(firstPixels);
            ((PcVideo)second.Devices["video"]).CopyGraphicsFrameTo(secondPixels);
            var firstHash = Convert.ToHexString(SHA256.HashData(firstPixels));
            Assert.Equal(firstHash, Convert.ToHexString(SHA256.HashData(secondPixels)));
            hashes.Add(firstHash);
            if (frame == 0)
            {
                var different = Build(exactTiming);
                ((PcBus)different.Machine.Bus).SetJoystick(1, JoystickButtons.Left);
                different.Machine.Run(80_000, CancellationToken.None);
                ((PcVideo)different.Devices["video"]).CopyGraphicsFrameTo(secondPixels);
                Assert.NotEqual(firstHash, Convert.ToHexString(SHA256.HashData(secondPixels)));
            }
        }

        Assert.True(hashes.Distinct(StringComparer.Ordinal).Count() > 1, "The guest must change the raster.");
    }
}
