using System.Net;
using System.Net.Sockets;
using System.Text;
using WpfApp4.Emu.Machines.C64;
using WpfApp4.Emu.Machines.C64.Cycle;
using WpfApp4.Emu.Chips.C64.Cia;

namespace WpfApp4.Emu.Tests.Devices;

public sealed class WiC64HttpTransportTests
{
    [Theory]
    [InlineData("127.0.0.1")]
    [InlineData("localhost")]
    public async Task LoopbackRequiresExplicitPermission(string host)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var uri = new Uri($"http://{host}:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        await Assert.ThrowsAsync<HttpRequestException>(() => new WiC64HttpTransport().SendAsync(uri, null, timeout.Token));
        var server = RespondAsync(listener, "HTTP/1.1 200 OK\r\nContent-Length: 3\r\nConnection: close\r\n\r\nabc", timeout.Token);
        var data = await new WiC64HttpTransport(true).SendAsync(uri, null, timeout.Token);
        Assert.Equal("abc", Encoding.ASCII.GetString(data));
        await server;
    }

    [Fact]
    public async Task RedirectRechecksSchemeAndRejectsUnsupportedDestination()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        Task server = RespondAsync(listener, "HTTP/1.1 302 Found\r\nLocation: ftp://localhost/test\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", timeout.Token);
        await Assert.ThrowsAsync<HttpRequestException>(() => new WiC64HttpTransport(true).SendAsync(uri, null, timeout.Token));
        await server;
    }

    [Theory]
    [InlineData(16777216)]
    [InlineData(16777217)]
    public async Task ExtendedResponseEnforcesSixteenMiBLimit(int size)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(10));
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        bool accepted = size == 16 * 1024 * 1024;
        async Task Serve()
        {
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            var stream = peer.GetStream();
            _ = await stream.ReadAsync(new byte[4096], timeout.Token);
            await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {size}\r\nConnection: close\r\n\r\n"), timeout.Token);
            if (accepted)
            {
                var chunk = new byte[65536];
                chunk[^1] = 0xFE;
                for (int sent = 0; sent < size; sent += chunk.Length)
                    await stream.WriteAsync(chunk, timeout.Token);
            }
        }
        Task server = Serve();
        var request = new WiC64HttpTransport(true).SendAsync(uri, null, timeout.Token, extended: true);
        if (accepted)
        {
            var data = await request;
            Assert.Equal(size, data.Length);
            Assert.Equal(0xFE, data[^1]);
        }
        else await Assert.ThrowsAsync<HttpRequestException>(() => request);
        await server;
    }

    [Fact]
    public async Task OversizedResponseIsRejected()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = RespondAsync(listener, "HTTP/1.1 200 OK\r\nContent-Length: 65536\r\nConnection: close\r\n\r\n", timeout.Token);
        await Assert.ThrowsAsync<HttpRequestException>(() => new WiC64HttpTransport(true).SendAsync(uri, null, timeout.Token));
        await server;
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    [InlineData(true, true)]
    public async Task HttpGetReturnsDataThroughUserPort(bool extended, bool encoded)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = RecordRequestAsync(listener, timeout.Token);
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, new WiC64HttpTransport(true));
        cia.Write(2, 4); cia.Write(0, 4); cia.Write(3, 0xFF);
        byte[] address = encoded
            ? [.. Encoding.ASCII.GetBytes(url + "?data=<$"), 2, 0, 0xDE, 0xAD]
            : Encoding.ASCII.GetBytes(url);
        byte command = encoded ? (byte)0x0F : (byte)0x01;
        byte[] header = extended ? [(byte)'E', command, (byte)address.Length, 0, 0, 0] : [(byte)'R', command, (byte)address.Length, 0];
        foreach (byte value in header.Concat(address))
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
        device.Advance(5);
        _ = cia.Read(1);
        var result = new List<byte>();
        for (int i = 0; i < (extended ? 8 : 6); i++)
        {
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            result.Add(cia.Read(1));
        }
        byte[] expected = extended ? [0, 3, 0, 0, 0, (byte)'a', (byte)'b', (byte)'c'] : [0, 3, 0, (byte)'a', (byte)'b', (byte)'c'];
        Assert.Equal(expected, result);
        Assert.Equal(command, device.LastCommand);
        Assert.Equal((byte?)0, device.LastStatus);
        Assert.False(device.IsBusy);
        Assert.NotNull(device.LastAddress);
        string request = await server;
        if (encoded) Assert.Contains("GET /?data=DEAD ", request);
    }

    [Theory]
    [InlineData("data", "abc", 3)]
    [InlineData("data.prg", "abc", 1)]
    [InlineData("data.prg", "ab", 2)]
    [InlineData("data.prg?raw", "abc", 3)]
    public async Task LegacyRequestUsesBigEndianLengthAndKeepsPrgLoadAddress(string file, string body, byte reportedLength)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/{file}";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var server = RecordRequestAsync(listener, timeout.Token, body);
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, new WiC64HttpTransport(true));
        cia.Write(2, 4); cia.Write(0, 4); cia.Write(3, 0xFF);
        byte[] address = Encoding.ASCII.GetBytes(url);
        int size = 4 + address.Length;
        foreach (byte value in new byte[] { (byte)'W', (byte)size, (byte)(size >> 8), 1 }.Concat(address))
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
        var result = new List<byte>();
        for (int i = 0; i < body.Length + 2; i++)
        {
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            result.Add(cia.Read(1));
        }
        Assert.Equal(new byte[] { 0, reportedLength }.Concat(Encoding.ASCII.GetBytes(body)), result);
        _ = await server;
    }

    [Theory]
    [InlineData(false, 5)]
    [InlineData(true, 4)]
    public async Task HttpErrorAndTimeoutReturnStatusThroughUserPort(bool stall, byte expectedStatus)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/missing";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        async Task Serve()
        {
            if (!stall)
            {
                await RespondAsync(listener, "HTTP/1.1 404 Not Found\r\nContent-Length: 0\r\nConnection: close\r\n\r\n", timeout.Token);
                return;
            }
            using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
            var buffer = new byte[4096];
            while (await peer.GetStream().ReadAsync(buffer, timeout.Token) != 0) { }
        }
        Task server = Serve();
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, new WiC64HttpTransport(true));
        cia.Write(2, 4); cia.Write(0, 4); cia.Write(3, 0xFF);
        if (stall)
        {
            foreach (byte value in new byte[] { (byte)'R', 0x32, 1, 0, 1 })
            {
                cia.Write(1, value);
                _ = cia.Read(13);
                device.Advance(5);
            }
            Assert.Equal((byte?)0, device.LastStatus);
            cia.Write(0, 0);
            device.Advance(5);
            _ = cia.Read(13);
            cia.Write(0, 4);
        }
        byte[] address = Encoding.ASCII.GetBytes(url);
        foreach (byte value in new byte[] { (byte)'R', 1, (byte)address.Length, 0 }.Concat(address))
        {
            cia.Write(1, value);
            _ = cia.Read(13);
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
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(5);
        Assert.Equal(expectedStatus, cia.Read(1));
        Assert.Equal((byte?)expectedStatus, device.LastStatus);
        Assert.Equal(url, device.LastAddress);
        await server;
    }

    [Fact]
    public async Task PostUsesMultipartDataFieldWithBinaryPayload()
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var uri = new Uri($"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/");
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        async Task<byte[]> ReceiveRequest()
        {
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = client.GetStream();
            using var buffer = new MemoryStream();
            var chunk = new byte[4096];
            while (true)
            {
                int count = await stream.ReadAsync(chunk, timeout.Token);
                if (count == 0) break;
                buffer.Write(chunk, 0, count);
                if (Encoding.Latin1.GetString(buffer.ToArray()).Contains("--WiC64-Binary-Data--\r\n", StringComparison.Ordinal)) break;
            }
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 0\r\nConnection: close\r\n\r\n"), timeout.Token);
            return buffer.ToArray();
        }
        Task<byte[]> request = ReceiveRequest();
        await new WiC64HttpTransport(true).SendAsync(uri, [0, 0xFE, 1], timeout.Token);
        string sent = Encoding.Latin1.GetString(await request);
        Assert.Contains("multipart/form-data; boundary=\"WiC64-Binary-Data\"", sent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("name=data", sent, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\r\n\r\n\0þ\u0001\r\n--WiC64-Binary-Data--", sent);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PostCommandsDeliverBinaryFormThroughUserPort(bool extended)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/upload";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        async Task<string> ReceivePost()
        {
            using var client = await listener.AcceptTcpClientAsync(timeout.Token);
            await using var stream = client.GetStream();
            using var received = new MemoryStream();
            var bytes = new byte[4096];
            while (true)
            {
                int count = await stream.ReadAsync(bytes, timeout.Token);
                Assert.NotEqual(0, count);
                received.Write(bytes, 0, count);
                if (Encoding.Latin1.GetString(received.ToArray()).Contains("--WiC64-Binary-Data--\r\n", StringComparison.Ordinal)) break;
            }
            await stream.WriteAsync(Encoding.ASCII.GetBytes("HTTP/1.1 200 OK\r\nContent-Length: 2\r\nConnection: close\r\n\r\nOK"), timeout.Token);
            return Encoding.Latin1.GetString(received.ToArray());
        }
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, new WiC64HttpTransport(true));
        cia.Write(2, 4);
        async Task<byte[]> Command(byte command, byte[] payload, bool useExtended)
        {
            cia.Write(0, 4); cia.Write(3, 0xFF);
            byte[] header = useExtended
                ? [(byte)'E', command, (byte)payload.Length, (byte)(payload.Length >> 8), 0, 0]
                : [(byte)'R', command, (byte)payload.Length, (byte)(payload.Length >> 8)];
            foreach (byte value in header.Concat(payload))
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
            Assert.Equal(0, ReadByte());
            int length = ReadByte(); length |= ReadByte() << 8;
            if (useExtended) { length |= ReadByte() << 16; length |= ReadByte() << 24; }
            var response = new byte[length];
            for (int i = 0; i < length; i++) response[i] = ReadByte();
            return response;
        }
        Assert.Empty(await Command(0x28, Encoding.ASCII.GetBytes(url), extended));
        Task<string> server = ReceivePost();
        Assert.Equal(Encoding.ASCII.GetBytes("OK"), await Command(0x2B, [0, 0xFE, 1], extended));
        string request = await server;
        Assert.Contains("POST /upload HTTP/1.1", request);
        Assert.Contains("name=data", request, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("\r\n\r\n\0þ\u0001\r\n--WiC64-Binary-Data--", request);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task ResetOrDetachCancelsPendingHttp(bool detach)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        string url = $"http://127.0.0.1:{((IPEndPoint)listener.LocalEndpoint).Port}/";
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
        var cia = new Cia6526();
        using var port = new C64CycleUserPortAdapter(cia);
        using var device = new WiC64UserPort(port, new WiC64HttpTransport(true));
        cia.Write(2, 4); cia.Write(0, 4); cia.Write(3, 0xFF);
        byte[] address = Encoding.ASCII.GetBytes(url);
        foreach (byte value in new byte[] { (byte)'R', 1, (byte)address.Length, 0 }.Concat(address))
        {
            cia.Write(1, value);
            _ = cia.Read(13);
            device.Advance(5);
        }
        using var peer = await listener.AcceptTcpClientAsync(timeout.Token);
        Assert.True(device.IsBusy);
        cia.Write(3, 0); cia.Write(0, 0);
        if (detach) device.Dispose();
        else device.Reset();
        Assert.False(device.IsBusy);
        var read = new byte[4096];
        while (await peer.GetStream().ReadAsync(read, timeout.Token) != 0) { }
        if (detach) return;
        cia.Write(0, 4); cia.Write(3, 0xFF);
        foreach (byte value in new byte[] { (byte)'R', 0xFE, 1, 0, 0x5A })
        {
            cia.Write(1, value);
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
        }
        cia.Write(3, 0); cia.Write(0, 0);
        Assert.Equal(0x10, cia.Read(13) & 0x10);
        device.Advance(5); _ = cia.Read(1);
        var response = new List<byte>();
        for (int i = 0; i < 4; i++)
        {
            Assert.Equal(0x10, cia.Read(13) & 0x10);
            device.Advance(5);
            response.Add(cia.Read(1));
        }
        Assert.Equal(new byte[] { 0, 1, 0, 0x5A }, response);
    }

    private static async Task<string> RecordRequestAsync(TcpListener listener, CancellationToken token, string body = "abc")
    {
        using var client = await listener.AcceptTcpClientAsync(token);
        await using var stream = client.GetStream();
        var buffer = new byte[4096];
        int count = await stream.ReadAsync(buffer, token);
        await stream.WriteAsync(Encoding.ASCII.GetBytes($"HTTP/1.1 200 OK\r\nContent-Length: {body.Length}\r\nConnection: close\r\n\r\n{body}"), token);
        return Encoding.ASCII.GetString(buffer, 0, count);
    }

    private static async Task RespondAsync(TcpListener listener, string response, CancellationToken token)
    {
        using var client = await listener.AcceptTcpClientAsync(token);
        await using var stream = client.GetStream();
        var buffer = new byte[4096];
        _ = await stream.ReadAsync(buffer, token);
        await stream.WriteAsync(Encoding.ASCII.GetBytes(response), token);
    }
}
