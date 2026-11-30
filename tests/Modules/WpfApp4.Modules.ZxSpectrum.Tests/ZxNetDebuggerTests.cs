using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>Debugging one machine on the ZX Net while it talks to another. Skipped without the local ROMs.</summary>
// One ZX Net per process, like one cable: tests that plug into it must not run side by side.
[Collection("ZxNet")]
public sealed class ZxNetDebuggerTests
{
    // "LD A,$CE" at the start of the byte receiving routine (INPAK) in if1-2.rom: reached only once data arrives.
    private const ushort ReceiveByte = 0x105D;

    [Fact]
    public void ABreakpointHoldsTheWholeNet_AndSteppingThroughATransferDoesNotBreakIt()
    {
        if (ZxNetRig.Create("zx128", "zx128") is not { } rig)
        {
            return;
        }

        using (rig)
        {
            ZxNetRig.Spectrum sender = rig.Machines[0];
            ZxNetRig.Spectrum receiver = rig.Machines[1];
            rig.SetStation(sender, 1);
            rig.SetStation(receiver, 2);
            rig.EnterLine(sender, 10);
            byte[] sent = sender.Program();
            rig.Load(receiver, from: 1);
            rig.Frames(100); // waiting for the scout
            Assert.True(receiver.Session.ToggleBreakpoint(ReceiveByte));
            rig.Save(sender, to: 2);

            rig.RunUntil(() => rig.Stopped is not null);

            Assert.Same(receiver, rig.Stopped);
            Assert.Equal(ReceiveByte, Register(receiver, "PC"));
            Assert.True(sender.Session.IsNetHeldByAnother);
            Assert.False(receiver.Session.IsNetHeldByAnother);

            // The other machine keeps asking for frames and gets none: its time stands still.
            long frozen = sender.Session.TotalCycles;
            for (int i = 0; i < 50; i++)
            {
                _ = sender.Session.StepAndPublishFrame();
            }

            Assert.Equal(frozen, sender.Session.TotalCycles);

            // Stepping carries the other one along, through scout, header and bytes.
            receiver.Session.ClearBreakpoints();
            long receiverBefore = receiver.Session.TotalCycles;
            for (int i = 0; i < 3000; i++)
            {
                if (i % 50 == 0)
                {
                    _ = sender.Session.StepAndPublishFrame(); // its loop is still alive
                }

                receiver.Session.StepInstruction();
            }

            long receiverRan = receiver.Session.TotalCycles - receiverBefore;
            long senderRan = sender.Session.TotalCycles - frozen;
            Assert.True(receiverRan > 10_000, $"receiver ran {receiverRan} T-states");
            Assert.InRange(senderRan - receiverRan, -100, 100);

            // Running the stopped machine again releases the net, and the transfer completes.
            rig.Stopped = null;
            rig.RunUntil(() => receiver.Program().AsSpan().SequenceEqual(sent));

            Assert.False(sender.Session.IsNetHeldByAnother);
            Assert.Equal(sent, receiver.Program());
            ZxNetRig.AssertNoBasicError(sender, receiver);
        }
    }

    [Theory]
    [InlineData("reset")]
    [InlineData("unplug")]
    [InlineData("poweroff")]
    public void LeavingTheDebuggedMachine_ReleasesTheNet(string how)
    {
        if (ZxNetRig.Create("zx128", "zx128") is not { } rig)
        {
            return;
        }

        using (rig)
        {
            ZxNetRig.Spectrum first = rig.Machines[0];
            ZxNetRig.Spectrum second = rig.Machines[1];
            rig.Frames(2);
            first.Session.StepInstruction();
            Assert.True(second.Session.IsNetHeldByAnother);

            _ = how switch
            {
                "reset" => first.ViewModel.Reset(),
                "unplug" => first.ViewModel.SetExpansionAttached("zxnet", false),
                _ => first.ViewModel.PowerOff(),
            };

            // A reset or powered off machine that was running may start again; only the hold matters here.
            _ = first.ViewModel.Stop();
            Assert.False(second.Session.IsNetHeldByAnother);
            long before = second.Session.TotalCycles;
            _ = second.Session.StepAndPublishFrame();
            _ = second.Session.StepAndPublishFrame();
            Assert.True(second.Session.TotalCycles > before);
        }
    }

    private static ushort Register(ZxNetRig.Spectrum machine, string name) =>
        (ushort)machine.Session.ReadRegisters().Single(register => register.Name == name).Value;
}
