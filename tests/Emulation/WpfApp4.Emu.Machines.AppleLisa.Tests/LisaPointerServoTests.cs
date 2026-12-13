using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Machines.AppleLisa;
using Xunit.Abstractions;

namespace WpfApp4.Emu.Machines.AppleLisa.Tests;

/// <summary>
/// The closed loop that moves the ROM's own pointer to a screen position: it may only hand the COPS one packet at a time
/// (a packet the ROM has not applied yet would be counted twice) and it has to keep going until the position in $486/$488
/// is the target, because one packet moves at most 191 pixels.
/// </summary>
public sealed class LisaPointerServoTests(ITestOutputHelper output)
{
    private const int Threshold = 8; // what the boot ROM keeps at $48E
    private const int FrameCycles = AppleLisaProfile.CpuClockHz / 60;

    [Fact]
    public void OnePacketPerFrameUntilThePositionIsTheTarget()
    {
        LisaPointerServo servo = new();
        servo.MoveTo(600, 300);
        Assert.True(servo.Active);
        Assert.False(servo.Reached);

        Assert.False(servo.Step(360, 182, Threshold, pending: true, out _, out _)); // the COPS still holds bytes
        Assert.True(servo.Step(360, 182, Threshold, pending: false, out int deltaX, out int deltaY));
        Assert.Equal(LisaMouse.DeltasFor(240, 118, Threshold), (deltaX, deltaY));
        Assert.False(servo.Step(360, 182, Threshold, pending: false, out _, out _)); // the frames to settle come first
        Assert.False(servo.Step(551, 300, Threshold, pending: false, out _, out _)); // ...the second of them

        Assert.False(servo.Step(600, 300, Threshold, pending: false, out _, out _));
        Assert.True(servo.Reached);
        Assert.False(servo.Active);
    }

    [Fact]
    public void FollowReplacesTheGoalAndStopsWhenItIsThere()
    {
        LisaPointerServo servo = new();
        servo.Follow(400, 200);
        Assert.True(servo.Active);
        Assert.True(servo.Step(360, 182, Threshold, pending: false, out _, out _)); // a packet towards the first goal

        servo.Follow(500, 250); // the host pointer moved again: only the goal changes, the wait stays
        Assert.Equal(500, servo.TargetX);
        Assert.Equal(250, servo.TargetY);
        Assert.False(servo.Step(362, 184, Threshold, pending: false, out _, out _));
        Assert.False(servo.Step(362, 184, Threshold, pending: false, out _, out _));

        servo.Follow(500, 250); // the same target again changes nothing
        Assert.True(servo.Active);
        Assert.False(servo.Step(500, 250, Threshold, pending: false, out _, out _));
        Assert.True(servo.Reached);
        Assert.False(servo.Active);
    }

    [Fact]
    public void AGoalThePointerNeverReachesTimesOut()
    {
        LisaPointerServo servo = new();
        servo.MoveTo(700, 350);
        int frames = 0;
        while (servo.Active && frames < LisaPointerServo.TimeoutFrames + 10)
        {
            _ = servo.Step(360, 182, Threshold, pending: false, out _, out _); // the ROM never moves the pointer
            frames++;
        }

        Assert.False(servo.Active);
        Assert.True(servo.TimedOut);
        Assert.True(servo.Stalled);
        Assert.False(servo.Reached);
        Assert.InRange(frames, 1, LisaPointerServo.TimeoutFrames + 2);
    }

    [Fact]
    public void StalledBecomesTrueAfterThreeIgnoredPackets()
    {
        LisaPointerServo servo = new();
        servo.MoveTo(500, 300);
        int packets = 0;
        for (int frame = 0; frame < 30 && servo.Active; frame++)
        {
            if (servo.Step(360, 182, Threshold, pending: false, out _, out _))
                packets++;
        }

        Assert.False(servo.Active);
        Assert.True(servo.Stalled);
        Assert.True(servo.TimedOut);
        Assert.Equal(3, packets);
    }

    /// <summary>
    /// End to end on the boot ROM: from the startup panel cursor (360,182) the servo walks the pointer to (600,300), one
    /// packet per frame, and the ROM itself is what computes every step.
    /// </summary>
    [LocalLisaRomFact]
    public void ServoReachesADistantTargetOnTheBootRom()
    {
        string romPath = LocalLisaRomFactAttribute.FindLocalRom()!;
        AppleLisaMachine machine = AppleLisaMachine.Create(AppleLisaProfile.All[0], File.ReadAllBytes(romPath));
        Cpu68000 cpu = (Cpu68000)machine.Machine.Cpu;
        for (int i = 0; i < 3_000_000 && !InPoll(cpu) && !cpu.Halted && !cpu.Shutdown; i++) _ = machine.Machine.RunInstruction();
        Assert.True(InPoll(cpu));
        Assert.True(machine.TryReadPointerPosition(out int x, out int y, out int threshold));
        output.WriteLine($"boot cursor=({x},{y}) threshold={threshold} PC=${cpu.ProgramCounter:X6}");

        LisaPointerServo servo = new();
        servo.MoveTo(600, 300);
        int frames = 0, packets = 0;
        while (servo.Active && frames < 200)
        {
            _ = machine.Machine.Run(FrameCycles, CancellationToken.None);
            frames++;
            Assert.True(machine.TryReadPointerPosition(out int cursorX, out int cursorY, out int liveThreshold));
            if (!servo.Step(cursorX, cursorY, liveThreshold, machine.Bus.Cops.HasWork, out int deltaX, out int deltaY)) continue;
            packets++;
            output.WriteLine($"frame {frames}: cursor=({cursorX},{cursorY}) packet=({deltaX},{deltaY})");
            Assert.True(machine.TryQueueMouse(deltaX, deltaY));
        }

        Assert.True(servo.Reached, $"the servo has to reach {servo.TargetX},{servo.TargetY}; after {frames} frames it is {servo.TimedOut}");
        Assert.True(machine.TryReadPointerPosition(out int finalX, out int finalY, out _));
        output.WriteLine($"reached ({finalX},{finalY}) in {frames} frames with {packets} packets");
        Assert.Equal((600, 300), (finalX, finalY));
        Assert.True(machine.Bus.Cops.MouseReported);
        Assert.False(cpu.Halted);
        Assert.False(cpu.Shutdown);
    }

    // $FE2DBE-$FE2DD6: the keyboard poll the ROM waits in once the startup panel is drawn.
    private static bool InPoll(Cpu68000 cpu) => cpu.ProgramCounter is >= 0x00FE_2DBE and <= 0x00FE_2DD6;
}
