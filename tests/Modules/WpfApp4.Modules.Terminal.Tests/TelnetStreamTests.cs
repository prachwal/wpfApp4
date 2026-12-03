using System.IO;
using WpfApp4.Modules.Terminal.Connections;

namespace WpfApp4.Modules.Terminal.Tests;

public sealed class TelnetStreamTests
{
    private static async Task<(byte[] Data, byte[] Sent)> ReadAsync(byte[] incoming)
    {
        var duplex = new DuplexMemory(incoming);
        using var telnet = new TelnetStream(duplex);
        byte[] buffer = new byte[64];
        int n = await telnet.ReadAsync(buffer);
        return (buffer[..n], duplex.Written.ToArray());
    }

    [Fact]
    public async Task Negotiation_IsStrippedAndAnswered()
    {
        // IAC WILL ECHO, IAC DO TTYPE, IAC WILL 31, "Hi", IAC IAC
        byte[] input = [255, 251, 1, 255, 253, 24, 255, 251, 31, (byte)'H', (byte)'i', 255, 255];
        (byte[] data, byte[] sent) = await ReadAsync(input);
        Assert.Equal(new byte[] { (byte)'H', (byte)'i', 255 }, data);
        Assert.Equal(new byte[] { 255, 253, 1, 255, 252, 24, 255, 254, 31 }, sent);
    }

    [Fact]
    public async Task SubnegotiationIsSkipped()
    {
        (byte[] data, _) = await ReadAsync([255, 250, 24, 1, 255, 240, (byte)'A']);
        Assert.Equal(new byte[] { (byte)'A' }, data);
    }

    [Fact]
    public async Task WriteDoublesIac()
    {
        var duplex = new DuplexMemory([]);
        using var telnet = new TelnetStream(duplex);
        await telnet.WriteAsync(new byte[] { 1, 255, 2 });
        Assert.Equal(new byte[] { 1, 255, 255, 2 }, duplex.Written.ToArray());
    }

    private sealed class DuplexMemory(byte[] incoming) : Stream
    {
        private readonly MemoryStream _in = new(incoming);
        public MemoryStream Written { get; } = new();
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => true;
        public override long Length => 0;
        public override long Position { get => 0; set { } }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _in.Read(buffer, offset, count);
        public override ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default) => _in.ReadAsync(buffer, cancellationToken);
        public override long Seek(long offset, SeekOrigin origin) => 0;
        public override void SetLength(long value) { }
        public override void Write(byte[] buffer, int offset, int count) => Written.Write(buffer, offset, count);
        public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default) => Written.WriteAsync(buffer, cancellationToken);
    }
}
