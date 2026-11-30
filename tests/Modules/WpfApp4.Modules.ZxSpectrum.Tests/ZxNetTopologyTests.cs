using System.IO;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>The real Interface 1 ROM over other machines than a pair of 128Ks. Skipped without the local ROMs.</summary>
// One ZX Net per process, like one cable: tests that plug into it must not run side by side.
[Collection("ZxNet")]
public sealed class ZxNetTopologyTests
{
    [Theory]
    [InlineData("zx48", "zx48")]
    [InlineData("zx48", "zx128")]
    [InlineData("zx128", "zx48")]
    public void AProgramCrosses_Between48KAnd128K(string senderModel, string receiverModel)
    {
        if (ZxNetRig.Create(senderModel, receiverModel) is not { } rig)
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
            Assert.NotEmpty(sent);

            rig.Load(receiver, from: 1);
            rig.Save(sender, to: 2);
            rig.RunUntil(() => receiver.Program().AsSpan().SequenceEqual(sent));

            Assert.Equal(sent, receiver.Program());
            ZxNetRig.AssertNoBasicError(sender, receiver);
        }
    }

    [Fact]
    public void ThreeMachines_AUnicastReachesOnlyItsStation_AndABroadcastReachesAll()
    {
        if (ZxNetRig.Create("zx128", "zx128", "zx48") is not { } rig)
        {
            return;
        }

        using (rig)
        {
            ZxNetRig.Spectrum[] m = rig.Machines;
            for (int i = 0; i < m.Length; i++)
            {
                rig.SetStation(m[i], i + 1);
            }

            rig.EnterLine(m[0], 10);
            byte[] first = m[0].Program();

            // To station 3, while station 2 listens to station 1 as well: it must not take what is not addressed to it.
            rig.Load(m[1], from: 1);
            rig.Load(m[2], from: 1);
            rig.Save(m[0], to: 3);
            rig.RunUntil(() => m[2].Program().AsSpan().SequenceEqual(first));
            rig.Frames(200);

            Assert.Equal(first, m[2].Program());
            Assert.Empty(m[1].Program());

            // Station 2 still waits; a broadcast (station 0) is for whoever listens for broadcasts.
            rig.Break(m[1]);
            rig.EnterLine(m[0], 20);
            byte[] second = m[0].Program();
            rig.Load(m[1], from: 0);
            rig.Load(m[2], from: 0);
            rig.Save(m[0], to: 0);
            rig.RunUntil(() => m[1].Program().AsSpan().SequenceEqual(second) && m[2].Program().AsSpan().SequenceEqual(second));

            Assert.Equal(second, m[1].Program());
            Assert.Equal(second, m[2].Program());
        }
    }
}
