using System.IO;

namespace WpfApp4.Modules.Terminal.Connections;

/// <summary>
/// Telnet framing (RFC 854/855) over a byte stream: strips IAC commands from what is read, doubles 0xFF on write and
/// answers option requests. Only ECHO (1) and SUPPRESS-GO-AHEAD (3) are accepted, everything else is refused.
/// </summary>
public sealed class TelnetStream(Stream inner) : Stream
{
    private const byte Iac = 255, Dont = 254, Do = 253, Wont = 252, Will = 251, Sb = 250, Se = 240;
    private const byte Echo = 1, SuppressGoAhead = 3;

    private enum State { Data, Iac, Option, Sub, SubIac }

    private readonly Stream _inner = inner;
    private State _state;
    private byte _verb;

    public override bool CanRead => true;
    public override bool CanSeek => false;
    public override bool CanWrite => true;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }

    public override void Flush() => _inner.Flush();

    public override Task FlushAsync(CancellationToken cancellationToken) => _inner.FlushAsync(cancellationToken);

    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();

    public override void SetLength(long value) => throw new NotSupportedException();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use ReadAsync.");

    public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
    {
        byte[] raw = new byte[buffer.Length];
        while (true)
        {
            int read = await _inner.ReadAsync(raw, cancellationToken).ConfigureAwait(false);
            if (read == 0)
            {
                return 0;
            }

            int produced = 0;
            for (int i = 0; i < read; i++)
            {
                if (TryData(raw[i], out byte data))
                {
                    buffer.Span[produced++] = data;
                }
            }

            await SendRepliesAsync(cancellationToken).ConfigureAwait(false);
            if (produced > 0)
            {
                return produced;
            }
        }
    }

    private readonly List<byte> _replies = [];

    private bool TryData(byte b, out byte data)
    {
        data = b;
        switch (_state)
        {
            case State.Data:
                if (b == Iac)
                {
                    _state = State.Iac;
                    return false;
                }

                return true;
            case State.Iac:
                switch (b)
                {
                    case Iac:
                        _state = State.Data;
                        return true;
                    case Do or Dont or Will or Wont:
                        _verb = b;
                        _state = State.Option;
                        return false;
                    case Sb:
                        _state = State.Sub;
                        return false;
                    default:
                        _state = State.Data;
                        return false;
                }

            case State.Option:
                Reply(_verb, b);
                _verb = 0;
                _state = State.Data;
                return false;
            case State.Sub:
                if (b == Iac)
                {
                    _state = State.SubIac;
                }

                return false;
            default: // SubIac
                _state = b == Se ? State.Data : State.Sub;
                return false;
        }
    }

    private void Reply(byte verb, byte option)
    {
        bool accept = option is Echo or SuppressGoAhead;
        switch (verb)
        {
            case Will: // server offers: let it echo / suppress go-ahead, refuse the rest
                _replies.AddRange([Iac, accept ? Do : Dont, option]);
                break;
            case Do: // server asks us: only suppress go-ahead
                _replies.AddRange([Iac, option == SuppressGoAhead ? Will : Wont, option]);
                break;
        }
    }

    private async Task SendRepliesAsync(CancellationToken cancellationToken)
    {
        if (_replies.Count == 0)
        {
            return;
        }

        byte[] bytes = [.. _replies];
        _replies.Clear();
        await _inner.WriteAsync(bytes, cancellationToken).ConfigureAwait(false);
        await _inner.FlushAsync(cancellationToken).ConfigureAwait(false);
    }

    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException("Use WriteAsync.");

    public override async ValueTask WriteAsync(ReadOnlyMemory<byte> buffer, CancellationToken cancellationToken = default)
    {
        var escaped = new List<byte>(buffer.Length + 2);
        foreach (byte b in buffer.Span)
        {
            escaped.Add(b);
            if (b == Iac)
            {
                escaped.Add(Iac);
            }
        }

        await _inner.WriteAsync(escaped.ToArray(), cancellationToken).ConfigureAwait(false);
    }

    protected override void Dispose(bool disposing)
    {
        if (disposing)
        {
            _inner.Dispose();
        }

        base.Dispose(disposing);
    }
}
