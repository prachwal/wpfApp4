using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cartridges;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class RrNetIp65Tests
{
    [Ip65Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void TwoStationsResolveArpAndExchangeUnicastUdp(bool cycle)
    {
        byte[] binary = File.ReadAllBytes(Environment.GetEnvironmentVariable("RRNET_IP65_PROBE")!);
        var network = new VirtualEthernetSwitch();
        using var firstCard = new RrNetCartridge(network.Connect());
        using var secondCard = new RrNetCartridge(network.Connect());
        using var monitor = network.Connect();

        BuiltMachine Start(RrNetCartridge card, byte station)
        {
            var roms = C64Machine.CreateTestRoms([0xEA]);
            var built = cycle ? C64CycleMachine.Create(roms) : C64Machine.Create(roms);
            var bus = built.Machine.Bus;
            Assert.IsAssignableFrom<IC64ExpansionPort>(bus).Insert(card);
            built.Machine.Run(50, CancellationToken.None);
            for (int i = 0; i < binary.Length; i++) bus.Write((uint)(0x2000 + i), binary[i]);
            bus.Write(0xC010, station);
            ((IDebuggableCpu)built.Machine.Cpu).SetRegister("PC", 0x2000);
            return built;
        }

        var receiver = Start(secondCard, 2).Machine;
        receiver.Run(15000, CancellationToken.None);
        Assert.Equal(1, receiver.Bus.Read(0xC001));
        var sender = Start(firstCard, 1).Machine;
        for (int i = 0; i < 200 && sender.Bus.Read(0xC003) == 0; i++)
        {
            sender.Run(3000, CancellationToken.None);
            receiver.Run(3000, CancellationToken.None);
        }

        Assert.Equal(0xA5, sender.Bus.Read(0xC003));
        Assert.Equal(0xA5, receiver.Bus.Read(0xC003));
        Assert.Equal(1, sender.Bus.Read(0xC002));
        Assert.Equal(1, receiver.Bus.Read(0xC002));
        byte[] firstPayload = [0x52, 0x00, 0xFF, 1];
        byte[] secondPayload = [0x52, 0x00, 0xFF, 2];
        for (uint i = 0; i < 4; i++)
        {
            Assert.Equal(firstPayload[i], receiver.Bus.Read(0xC100 + i));
            Assert.Equal(secondPayload[i], sender.Bus.Read(0xC100 + i));
        }

        Assert.StartsWith("28:CD:4C:FF:", firstCard.MacAddress);
        Assert.StartsWith("28:CD:4C:FF:", secondCard.MacAddress);
        Assert.NotEqual(firstCard.MacAddress, secondCard.MacAddress);
        var frames = new List<byte[]>();
        while (monitor.TryReceive(out byte[]? frame)) frames.Add(frame!);
        Assert.Contains(frames, f => f[12] == 8 && f[13] == 6);
        byte[] firstMac = System.Net.NetworkInformation.PhysicalAddress.Parse(firstCard.MacAddress).GetAddressBytes();
        byte[] secondMac = System.Net.NetworkInformation.PhysicalAddress.Parse(secondCard.MacAddress).GetAddressBytes();
        static void CheckUdp(byte[] frame, byte[] destination, byte[] source, byte[] payload)
        {
            Assert.Equal(destination, frame[..6]);
            Assert.Equal(source, frame[6..12]);
            Assert.Equal(17, frame[23]);
            Assert.Equal(payload, frame[42..46]);
        }
        Assert.Collection(frames.Where(f => f[12] == 8 && f[13] == 0),
            frame => CheckUdp(frame, secondMac, firstMac, firstPayload),
            frame => CheckUdp(frame, firstMac, secondMac, secondPayload));
        Assert.Equal(frames.Count(f => f.AsSpan(6, 6).SequenceEqual(firstMac)), firstCard.SentFrames);
        Assert.Equal(frames.Count(f => f.AsSpan(6, 6).SequenceEqual(secondMac)), secondCard.SentFrames);
        Assert.Equal(firstCard.SentFrames, secondCard.ReceivedFrames);
        Assert.Equal(secondCard.SentFrames, firstCard.ReceivedFrames);
        Assert.Equal(0, firstCard.DroppedFrames);
        Assert.Equal(0, secondCard.DroppedFrames);
    }
}

public sealed class Ip65TheoryAttribute : TheoryAttribute
{
    public Ip65TheoryAttribute()
    {
        if (string.IsNullOrEmpty(Environment.GetEnvironmentVariable("RRNET_IP65_PROBE")))
            Skip = "Test wymaga lokalnej kompilacji ip65 wskazanej przez RRNET_IP65_PROBE (docs/emulation/rr-net.md).";
    }
}
