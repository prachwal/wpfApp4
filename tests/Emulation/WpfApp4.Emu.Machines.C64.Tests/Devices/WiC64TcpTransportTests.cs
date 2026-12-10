using System.Net;
using System.Net.Sockets;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Chips.C64.Cia;
using System.Text;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class WiC64TcpTransportTests
{
    [Fact]
    public async Task LocalEchoRequiresPermissionAndCloses()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int port = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        using var denied = new WiC64TcpTransport();
        await Assert.ThrowsAsync<HttpRequestException>(() => denied.OpenAsync("127.0.0.1", port, timeout.Token));
        using var tcp = new WiC64TcpTransport(true);
        Task<TcpClient> accept = listener.AcceptTcpClientAsync(timeout.Token).AsTask();
        await tcp.OpenAsync("127.0.0.1", port, timeout.Token);
        using var peer = await accept;
        await tcp.WriteAsync([1, 2, 3], timeout.Token);
        var received = new byte[3];
        await peer.GetStream().ReadExactlyAsync(received, timeout.Token);
        Assert.Equal(new byte[] { 1, 2, 3 }, received);
        await peer.GetStream().WriteAsync(received, timeout.Token);
        while (tcp.Available() < 3)
        {
            timeout.Token.ThrowIfCancellationRequested();
            await Task.Delay(1, timeout.Token);
        }
        Assert.Equal(received, tcp.Read());
        tcp.Close();
        Assert.Throws<IOException>(() => tcp.Available());
    }

    [Fact]
    public async Task CommandsExchangeTcpDataThroughUserPort()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        int portNumber = ((IPEndPoint)listener.LocalEndpoint).Port;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, tcp: new WiC64TcpTransport(true));
        cia.Write(2, 4);
        async Task<byte[]> Command(byte command, byte[] request)
        {
            cia.Write(0, 4); cia.Write(3, 0xFF);
            foreach (byte value in new byte[] { (byte)'R', command, (byte)request.Length, (byte)(request.Length >> 8) }.Concat(request))
            {
                cia.Write(1, value);
                Assert.Equal(0x10, cia.Read(13) & 0x10);
                device.Advance(5);
            }
            cia.Write(3, 0); cia.Write(0, 0);
            while ((cia.Read(13) & 0x10) == 0)
            {
                timeout.Token.ThrowIfCancellationRequested();
                device.Advance(5);
                await Task.Delay(1, timeout.Token);
            }
            device.Advance(5); _ = cia.Read(1);
            byte ReadByte()
            {
                Assert.Equal(0x10, cia.Read(13) & 0x10);
                device.Advance(5);
                return cia.Read(1);
            }
            byte status = ReadByte();
            int length = ReadByte();
            length |= ReadByte() << 8;
            Assert.Equal(0, status);
            var response = new byte[length];
            for (int i = 0; i < length; i++) response[i] = ReadByte();
            return response;
        }
        Task<TcpClient> accept = listener.AcceptTcpClientAsync(timeout.Token).AsTask();
        await Command(0x21, Encoding.ASCII.GetBytes($"127.0.0.1:{portNumber}"));
        using var peer = await accept;
        await Command(0x23, [4, 5, 6]);
        var buffer = new byte[3];
        await peer.GetStream().ReadExactlyAsync(buffer, timeout.Token);
        Assert.Equal(new byte[] { 4, 5, 6 }, buffer);
        await peer.GetStream().WriteAsync(buffer, timeout.Token);
        byte[] count;
        do
        {
            count = await Command(0x30, []);
            if (count[0] < 3) await Task.Delay(1, timeout.Token);
        } while (count[0] < 3);
        Assert.Equal(buffer, await Command(0x22, []));
        await Command(0x2E, []);
    }

}
