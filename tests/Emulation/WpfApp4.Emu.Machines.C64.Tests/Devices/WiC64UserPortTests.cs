using WpfApp4.Emu.Abstractions.Snapshots;
using WpfApp4.Emu.Chips.C64.Cia;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class WiC64UserPortTests
{
    [Fact]
    public void EchoTransfersIdenticalBytesThroughCiaHandshake()
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port);
        cia.Write(2, 4);
        cia.Write(0, 4);
        cia.Write(3, 0xFF);
        foreach (byte value in new byte[] { (byte)'R', 0xFE, 3, 0, 0x42, 0x42, 0xA5 })
        {
            cia.Write(1, value);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
        }
        cia.Write(3, 0);
        cia.Write(0, 0);
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(5);
        _ = cia.Read(1);
        var response = new List<byte>();
        for (int i = 0; i < 6; i++)
        {
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            response.Add(cia.Read(1));
        }
        Assert.Equal(new byte[] { 0, 3, 0, 0x42, 0x42, 0xA5 }, response);
    }

    [Fact]
    public void MachineExecutesEchoUsingReal6502Instructions()
    {
        var program = new List<byte>();
        void Write(byte value, byte low) => program.AddRange([0xA9, value, 0x8D, low, 0xDD]);
        void Wait() => program.AddRange([0xAD, 0x0D, 0xDD, 0x29, 0x10, 0xF0, 0xF9]);
        Write(4, 2);
        Write(4, 0);
        Write(0xFF, 3);
        foreach (byte value in new byte[] { (byte)'R', 0xFE, 1, 0, 0x5A })
        {
            Write(value, 1);
            Wait();
        }
        Write(0, 3);
        Write(0, 0);
        Wait();
        program.AddRange([0xAD, 1, 0xDD]);
        for (byte address = 0; address < 4; address++)
        {
            Wait();
            program.AddRange([0xAD, 1, 0xDD, 0x8D, address, 4]);
        }
        ushort loop = (ushort)(0xE000 + program.Count);
        program.AddRange([0x4C, (byte)loop, (byte)(loop >> 8)]);
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(program.ToArray()),
            serialInterface: C64SerialInterface.None, wiC64: true);
        built.Machine.Reset();
        built.Machine.Run(10000, CancellationToken.None);
        Assert.Equal(0, built.Machine.Bus.Read(0x0400));
        Assert.Equal(1, built.Machine.Bus.Read(0x0401));
        Assert.Equal(0, built.Machine.Bus.Read(0x0402));
        Assert.Equal(0x5A, built.Machine.Bus.Read(0x0403));
        Assert.Throws<InvalidOperationException>(() => ((IMachineSnapshot)built.Machine.Cpu).CaptureSections());
    }

    [Fact]
    public void UserPortSerialConflictsButExpansionSerialCanCoexist()
    {
        Assert.Throws<ArgumentException>(() => C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), wiC64: true));
        var built = C64CycleMachine.Create(C64CycleMachine.CreateTestRoms(), serialInterface: C64SerialInterface.SwiftLinkDe, wiC64: true);
        Assert.IsType<WiC64UserPort>(Assert.IsType<C64CycleUserPortAdapter>(built.Devices["userport"]).WiC64);
    }


    [Fact]
    public void ConfigurationCommandsRoundTripWithoutExposingHostNetwork()
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port);
        cia.Write(2, 4);
        (byte status, byte[] payload) Command(byte command, byte[] data)
        {
            cia.Write(0, 4); cia.Write(3, 0xFF);
            foreach (byte value in new byte[] { (byte)'R', command, (byte)data.Length, (byte)(data.Length >> 8) }.Concat(data))
            {
                cia.Write(1, value);
                Assert.Equal(0x10, cia.Read(13) & 0x10);
                device.Advance(5);
            }
            cia.Write(3, 0); cia.Write(0, 0);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5); _ = cia.Read(1);
            byte ReadByte()
            {
                Assert.Equal(0x10, cia.Read(13) & 0x10);
                device.Advance(5);
                return cia.Read(1);
            }
            byte status = ReadByte();
            int length = ReadByte(); length |= ReadByte() << 8;
            var payload = new byte[length];
            for (int i = 0; i < length; i++) payload[i] = ReadByte();
            return (status, payload);
        }
        static string Text(byte[] data) => System.Text.Encoding.ASCII.GetString(data);
        Assert.Equal("192.0.2.1\0", Text(Command(0x06, []).payload));
        Assert.Equal("02:00:00:00:00:01\0", Text(Command(0x14, []).payload));
        Assert.Equal(0, Command(0x08, System.Text.Encoding.ASCII.GetBytes("http://example.test/")).status);
        Assert.Equal("http://example.test/\0", Text(Command(0x12, []).payload));
        Assert.Equal(0, Command(0x16, [(byte)'2', (byte)'0']).status);
        Assert.Equal("3600\0", Text(Command(0x17, []).payload));
        Assert.Equal(2, Command(0x16, [(byte)'9', (byte)'9']).status);
        Assert.Equal(2, Command(0x0F, [(byte)'<', (byte)'$', 3, 0, 1]).status);
        Assert.Equal("2.0.0\0", Text(Command(0x00, []).payload));
        Assert.Equal(new byte[] { 2, 0, 0, 0 }, Command(0x26, []).payload);
        Assert.Equal("WiC64 emulator\0", Text(Command(0x10, []).payload));
        Assert.Equal("-50dBm\0", Text(Command(0x11, []).payload));
        Assert.Matches(@"^\d{2}:\d{2}:\d{2} \d{2}-\d{2}-\d{4}\x00$", Text(Command(0x15, []).payload));
        Assert.Empty(Command(0x2C, [1]).payload);
        Assert.Equal(new byte[] { 0 }, Command(0x2F, []).payload);
        Assert.Equal(1, Command(0x31, []).status);
        Assert.Equal("WIC64 IS EMULATED\0", Text(Command(0x2A, [1]).payload));
        Assert.Equal(new byte[] { 0xD7, 0x49, 0xC3, 0x36, 0x34 }, Command(0x2A, [0]).payload[..5]);
        Assert.Equal(2, Command(0x2D, [0]).status);
        Assert.Equal(2, Command(0x32, []).status);
        Assert.Equal(0, Command(0x32, [1]).status);
        Assert.Equal(4, Command(0x22, []).status);
        Assert.Equal(4, Command(0x30, []).status);
        foreach (byte rejected in new byte[] { 2, 0x0C, 0x0D, 0x0A, 0x0B, 0x0E, 0x1E, 0x1F, 0x25, 0x27, 0x29 })
            Assert.Equal(2, Command(rejected, []).status);
        var largest = new byte[ushort.MaxValue];
        largest[^1] = 0xCE;
        Assert.Equal(largest, Command(0xFE, largest).payload);
        device.Reset();
        Assert.Equal("http://x.wic64.net/prg/\0", Text(Command(0x12, []).payload));
    }


    [Fact]
    public void IncompleteRequestExpiresAndNextRequestCanStart()
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, clockHz: 100);
        cia.Write(2, 4); cia.Write(0, 4); cia.Write(3, 0xFF);
        cia.Write(1, (byte)'R');
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(100);
        foreach (byte value in new byte[] { (byte)'R', 0x26, 0, 0 })
        {
            cia.Write(1, value);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
        }
        cia.Write(3, 0); cia.Write(0, 0);
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(5); _ = cia.Read(1);
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(5);
        Assert.Equal(0, cia.Read(1));
    }


    [Theory]
    [InlineData(new byte[] { (byte)'E', 1, 1, 0, 0, 1 })] // 16 MiB + 1
    [InlineData(new byte[] { (byte)'E', 0xFE, 0, 0, 0, 0 })]
    [InlineData(new byte[] { (byte)'R', 0xFE, 2, 0, 0xAB })]
    public void BrokenOrUnsupportedFrameReturnsClientErrorAndNextRequestSucceeds(byte[] frame)
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port);
        cia.Write(2, 4);
        byte FirstResponseByte(byte[] request)
        {
            cia.Write(0, 4);
            cia.Write(3, 0xFF);
            foreach (byte value in request)
            {
                cia.Write(1, value);
                Assert.Equal(0x10, cia.Read(13) & 0x10);
                device.Advance(5);
            }
            cia.Write(3, 0);
            cia.Write(0, 0);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            _ = cia.Read(1);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            return cia.Read(1);
        }
        Assert.Equal(2, FirstResponseByte(frame));
        device.Advance(5);
        _ = cia.Read(13);
        Assert.Equal(0, FirstResponseByte([(byte)'R', 0xFE, 0, 0]));
    }

    [Fact]
    public void LegacyResponseLengthUsesBigEndianAcrossPageBoundary()
    {
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port);
        cia.Write(2, 4); cia.Write(0, 4); cia.Write(3, 0xFF);
        byte[] data = Enumerable.Repeat((byte)0xA5, 258).ToArray();
        foreach (byte value in new byte[] { (byte)'W', 6, 1, 0xFE }.Concat(data))
        {
            cia.Write(1, value);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
        }
        cia.Write(3, 0); cia.Write(0, 0);
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(5); _ = cia.Read(1);
        byte ReadByte()
        {
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            return cia.Read(1);
        }
        Assert.Equal(1, ReadByte());
        Assert.Equal(2, ReadByte());
        for (int i = 0; i < data.Length; i++) Assert.Equal(0xA5, ReadByte());
    }

}
