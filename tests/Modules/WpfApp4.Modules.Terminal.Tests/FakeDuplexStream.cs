using System.IO;
using System.Threading.Channels;

namespace WpfApp4.Modules.Terminal.Tests;

/// <summary>An in-memory stream standing in for a socket or a shell pipe. The test plays the far end.</summary>
internal sealed class FakeDuplexStream : Stream
{
    private readonly Channel<byte[]> _incoming = Channel.CreateUnbounded<byte[]>();
    private readonly List<byte> _written = [];
    private byte[]? _current;
    private int _position;

    /// <summary>Bytes the terminal wrote to the far end.</summary>
    public byte[] Written
    {
        get
        {
            lock (_written)
            {
                return [.. _written];
            }
        }
    }

    /// <summary>Bytes the far end sends to the terminal.</summary>
    public void Deliver(ReadOnlySpan<byte> data) => _incoming.Writer.TryWrite(data.ToArray());

    /// <summary>The far end closes: the terminal reads end of stream.</summary>
    public void RemoteClose() => _incoming.Writer.TryComplete();

    public override bool CanRead => true;

    public override bool CanSeek => false;

    public override bool CanWrite => true;

    public override long Length => throw new NotSupportedException();

    public override long Position
    {
        get => throw new NotSupportedException();
        set => throw new NotSupportedException();
    }

    public override void Flush()
    {
    }

    public override Task FlushAsync(CancellationToken cancellationToken) => Task.CompletedTask;

    public override int Read(byte[] buffer, int offset, int count) =>
        ReadAsync(buffer.AsMemory(offset, count)).AsTask().GetAwaiter().GetResult();

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        while (_current is null || _position >= _current.Length)
        {
            if (!await _incoming.Reader.WaitToReadAsync(cancellationToken).ConfigureAwait(false))
            {
                return 0;
            }

            _current = await _incoming.Reader.ReadAsync(cancellationToken).ConfigureAwait(false);
            _position = 0;
        }

        int count = Math.Min(buffer.Length, _current.Length - _position);
        _current.AsMemory(_position, count).CopyTo(buffer);
        _position += count;
        return count;
    }

    public override void Write(byte[] buffer, int offset, int count)
    {
        lock (_written)
        {
            _written.AddRange(buffer.AsSpan(offset, count).ToArray());
        }
    }

    public override ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        lock (_written)
        {
            _written.AddRange(buffer.ToArray());
        }

        return ValueTask.CompletedTask;
    }

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _incoming.Writer.TryComplete();
        }

        base.Dispose(disposing);
    }
}

/// <summary>Hands out one prepared stream per call and records the address it was asked for.</summary>
internal sealed class FakeTcpConnector(FakeDuplexStream stream, Exception? failure = null) : WpfApp4.Modules.Terminal.Connections.ITerminalTcpConnector
{
    public List<(string Host, int Port)> Calls { get; } = [];

    public Task<Stream> ConnectAsync(string host, int port, CancellationToken cancellationToken)
    {
        Calls.Add((host, port));
        if (failure is not null)
        {
            return Task.FromException<Stream>(failure);
        }

        return Task.FromResult<Stream>(stream);
    }
}

/// <summary>Records the command lines the page asked to start and hands out one prepared stream per call.</summary>
internal sealed class FakeShellLauncher(FakeDuplexStream stream, Exception? failure = null) : WpfApp4.Modules.Terminal.Connections.ITerminalShellLauncher
{
    public List<(string CommandLine, int Columns, int Rows)> Calls { get; } = [];

    public Task<Stream> StartAsync(string commandLine, int columns, int rows, CancellationToken cancellationToken)
    {
        Calls.Add((commandLine, columns, rows));
        if (failure is not null)
        {
            return Task.FromException<Stream>(failure);
        }

        return Task.FromResult<Stream>(stream);
    }
}

/// <summary>Records the port name and speed the page asked for and hands out one prepared stream.</summary>
internal sealed class FakeSerialOpener(FakeDuplexStream stream, Exception? failure = null) : WpfApp4.Modules.Terminal.Connections.ITerminalSerialOpener
{
    public List<(string PortName, int BaudRate)> Calls { get; } = [];

    public Stream Open(string portName, int baudRate)
    {
        Calls.Add((portName, baudRate));
        if (failure is not null)
        {
            throw failure;
        }

        return stream;
    }
}
