using System.Net;
using System.Net.Sockets;
using WpfApp4.Emu.Machines.Atari800;
using Xunit;

namespace WpfApp4.Modules.Atari800.Tests;

/// <summary>
/// A program with its own SIO routine: the PIA command line and the POKEY serial registers, without the OS.
/// The client stands in for FujiNet-PC (messages as in netsio.md; the hub appends one byte to what it sends).
/// </summary>
public sealed class NetSioSerialLinkTests
{
    [Fact]
    public async Task CommandFrame_GoesToFujiNet_AndTheReplyArrivesInSerin()
    {
        using var atari = await SerialAtari.CreateAsync();

        Task sending = atari.RunAsync(() => atari.SendCommand(0x31, 0x53, 0, 0, 0x84));
        byte[] speed = await atari.ReceiveAsync();
        Assert.Equal(0x80, speed[0]);
        Assert.InRange(BitConverter.ToInt32(speed, 1), 18_500, 19_800); // AUDF3 = $28: the standard 19200 baud
        Assert.Equal(0x11, (await atari.ReceiveAsync())[0]);
        Assert.Equal(new byte[] { 0x02, 0x31, 0x53, 0, 0, 0x84 }, (await atari.ReceiveAsync())[..6]);
        byte[] off = await atari.ReceiveAsync();
        Assert.Equal(0x18, off[0]);
        await atari.SendAsync(0x81, off[1], 1, (byte)'A', 0, 0);
        await sending;

        Assert.Equal((byte)'A', await atari.NextSerinAsync());
        await atari.SendAsync(0x02, (byte)'C', 0x12, 0x34);
        Assert.Equal((byte)'C', await atari.NextSerinAsync());
        Assert.Equal(0x12, await atari.NextSerinAsync());
        Assert.Equal(0x34, await atari.NextSerinAsync());
        Assert.Equal("31 53 00 00", atari.FujiNet.LastFrame);
        Assert.Equal(0, atari.FujiNet.Timeouts);
    }

    [Fact]
    public async Task WriteCommand_SendsTheLastDataByteWithASyncRequest_AsPlannedByFujiNet()
    {
        using var atari = await SerialAtari.CreateAsync();
        Task sending = atari.RunAsync(() => atari.SendCommand(0x31, 0x57, 2, 0, 0x8B));
        await atari.ReceiveAsync(); await atari.ReceiveAsync(); await atari.ReceiveAsync();
        byte[] off = await atari.ReceiveAsync();
        await atari.SendAsync(0x81, off[1], 1, (byte)'A', 3, 0); // two data bytes and the checksum follow
        await sending;
        Assert.Equal((byte)'A', await atari.NextSerinAsync());

        sending = atari.RunAsync(() => { atari.SendByte(0x12); atari.SendByte(0x34); atari.SendByte(0x46); });
        Assert.Equal(new byte[] { 0x02, 0x12, 0x34 }, (await atari.ReceiveAsync())[..3]);
        byte[] last = await atari.ReceiveAsync();
        Assert.Equal(new byte[] { 0x09, 0x46 }, last[..2]);
        await atari.SendAsync(0x81, last[2], 1, (byte)'A', 0, 0);
        await sending;

        Assert.Equal((byte)'A', await atari.NextSerinAsync());
    }

    /// <summary>The local disk wins over FujiNet, as with the OS SIO trap.</summary>
    [Fact]
    public async Task CommandForD1_StaysHome_WhenALocalDiskIsInserted()
    {
        using var atari = await SerialAtari.CreateAsync(localD1: true);

        await atari.RunAsync(() => atari.SendCommand(0x31, 0x53, 0, 0, 0x84));
        await atari.RunAsync(() => atari.SendCommand(0x71, 0x53, 0, 0, 0xC4));

        Assert.Equal(0x80, (await atari.ReceiveAsync())[0]);
        Assert.Equal(0x11, (await atari.ReceiveAsync())[0]);
        Assert.Equal(0x71, (await atari.ReceiveAsync())[1]); // nothing was sent for $31
    }

    [Fact]
    public async Task ProceedAndInterrupt_ReachThePia_WithNegativeLogic()
    {
        using var atari = await SerialAtari.CreateAsync();
        // CA1 and CB1 flag on the falling edge (control bit 1 clear), port register selected (bit 2).
        atari.Bus.Write(0xD302, 0x3C);
        atari.Bus.Write(0xD303, 0x3C);

        await atari.SendAsync(0x31);
        await atari.UntilAsync(() => (atari.Bus.Peek(0xD302) & 0x80) != 0);
        Assert.Equal(0, atari.Bus.Peek(0xD303) & 0x80);

        await atari.SendAsync(0x41);
        await atari.UntilAsync(() => (atari.Bus.Peek(0xD303) & 0x80) != 0);
    }

    private sealed class SerialAtari : IDisposable
    {
        private readonly UdpClient _client = new(new IPEndPoint(IPAddress.Loopback, 0));
        private readonly CancellationTokenSource _timeout = new(TimeSpan.FromSeconds(10));
        private IPEndPoint _hub = null!;

        public Atari800Bus Bus { get; private set; } = null!;
        // The stand-in answers from a test thread, which a loaded computer may delay past the 100 ms of the real hub.
        public FujiNetSio FujiNet { get; } = new(0) { SynchronizationTimeout = TimeSpan.FromSeconds(5) };

        public static async Task<SerialAtari> CreateAsync(bool localD1 = false)
        {
            var atari = new SerialAtari();
            atari._hub = new IPEndPoint(IPAddress.Loopback, atari.FujiNet.Port);
            await atari.SendAsync(0xC1);
            await atari.ReceiveAsync();
            // Connected the way the session does it: through D1: of a built machine.
            var machine = Atari800Machine.CreateXl(new byte[16_384], new byte[8_192]);
            atari.Bus = (Atari800Bus)machine.Devices["bus"];
            ((AtariSioDiskDrive)machine.Devices["d1"]).FujiNet = atari.FujiNet;
            if (localD1) atari.Bus.AttachSio(atari.FujiNet, static () => true); // a disk in D1: without an image file
            // The register values of the OS SIO routine at 19200 baud: channels 3+4 at 1.79 MHz.
            atari.Bus.Write(0xD204, 0x28);
            atari.Bus.Write(0xD206, 0x00);
            atari.Bus.Write(0xD208, 0x28);
            atari.Bus.Write(0xD20F, 0x23); // transmit clocked by timer 4
            atari.Bus.Write(0xD209, 0x00);
            atari.Bus.Write(0xD303, 0x3C); // command line high
            return atari;
        }

        public void SendCommand(params byte[] frame)
        {
            Bus.Write(0xD303, 0x34); // CB2 output low: command asserted
            foreach (byte value in frame) SendByte(value);
            Bus.Write(0xD303, 0x3C);
            Bus.Advance(1);
        }

        public void SendByte(byte value)
        {
            Bus.Write(0xD20D, value);
            for (int cycle = 0; cycle < 1_500; cycle++) Bus.Advance(1);
        }

        /// <summary>The emulation thread: it may wait for the synchronisation response, so the stand-in answers meanwhile.</summary>
        public Task RunAsync(Action action) => Task.Run(action, _timeout.Token);

        /// <summary>Runs the Atari until POKEY reports a received byte (IRQST bit 5 low).</summary>
        public async Task<byte> NextSerinAsync()
        {
            Bus.Write(0xD20E, 0x00);
            Bus.Write(0xD20E, 0x20);
            for (int cycle = 0; cycle < 10; cycle++) Bus.Advance(1);
            await UntilAsync(() => (Bus.Read(0xD20E) & 0x20) == 0);
            return Bus.Read(0xD20D);
        }

        public async Task UntilAsync(Func<bool> reached)
        {
            while (!reached())
            {
                for (int cycle = 0; cycle < 100; cycle++)
                {
                    Bus.Advance(1);
                    if (reached()) return;
                }
                await Task.Delay(1, _timeout.Token);
            }
        }

        public async Task<byte[]> ReceiveAsync() => (await _client.ReceiveAsync(_timeout.Token)).Buffer;

        public async Task SendAsync(params byte[] packet) => await _client.SendAsync(packet, _hub, _timeout.Token);

        public void Dispose()
        {
            FujiNet.Dispose();
            _client.Dispose();
            _timeout.Dispose();
        }
    }
}
