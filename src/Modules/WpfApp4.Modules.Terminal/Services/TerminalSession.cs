using System.IO;
using WpfApp4.Modules.Terminal.Connections;
using WpfApp4.Terminal;
using WpfApp4.Terminal.Keyboard;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Modules.Terminal.Services;

/// <summary>
/// One VT100 screen wired to at most one connection. Bytes from the connection are fed to the emulator on the reader
/// thread under a lock; the emulator's replies (cursor report and the like) are sent after the lock is released, so a
/// loopback echo cannot re-enter the parser.
/// </summary>
public sealed class TerminalSession
{
    private readonly object _gate = new();
    private readonly Vt100Terminal _terminal;
    private readonly List<byte[]> _replies = [];
    private ITerminalConnection? _connection;
    private string? _lastError;

    public TerminalSession(TerminalSettings settings)
    {
        ArgumentNullException.ThrowIfNull(settings);
        _terminal = new Vt100Terminal(settings);
        _terminal.HostOutput += OnHostOutput;
    }

    public ITerminalConnection? Connection
    {
        get
        {
            lock (_gate)
            {
                return _connection;
            }
        }
    }

    public string? LastError
    {
        get
        {
            lock (_gate)
            {
                return _lastError;
            }
        }
    }

    public long Version
    {
        get
        {
            lock (_gate)
            {
                return _terminal.Version;
            }
        }
    }

    public int Columns
    {
        get
        {
            lock (_gate)
            {
                return _terminal.Columns;
            }
        }
    }

    public VtKeyModes KeyModes(bool backspaceSendsDelete)
    {
        lock (_gate)
        {
            return new VtKeyModes(_terminal.ApplicationCursorKeys, _terminal.KeypadApplication, _terminal.NewLineMode, backspaceSendsDelete);
        }
    }

    public void CopyScreen(ScreenSnapshot snapshot)
    {
        lock (_gate)
        {
            _terminal.CopyTo(snapshot);
        }
    }

    public string ScreenText()
    {
        lock (_gate)
        {
            return _terminal.ScreenText();
        }
    }

    public void Configure(Func<TerminalSettings, TerminalSettings> change)
    {
        ArgumentNullException.ThrowIfNull(change);
        lock (_gate)
        {
            _terminal.Settings = change(_terminal.Settings);
        }
    }

    /// <summary>Makes <paramref name="connection"/> the live one; a previous connection is closed first.</summary>
    public async Task AttachAsync(ITerminalConnection connection)
    {
        ArgumentNullException.ThrowIfNull(connection);
        await DetachAsync().ConfigureAwait(false);
        lock (_gate)
        {
            _connection = connection;
            _lastError = null;
        }

        connection.DataReceived += OnDataReceived;
        connection.Closed += reason => OnClosed(connection, reason);
        connection.Start();
    }

    public async Task DetachAsync()
    {
        ITerminalConnection? previous;
        lock (_gate)
        {
            previous = _connection;
            _connection = null;
        }

        if (previous is null)
        {
            return;
        }

        previous.DataReceived -= OnDataReceived;
        await previous.DisposeAsync().ConfigureAwait(false);
    }

    /// <summary>Sends bytes typed by the user or by MCP. Throws when nothing is connected.</summary>
    public ValueTask SendAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken = default)
    {
        ITerminalConnection connection = Connection ?? throw new InvalidOperationException("No terminal connection is open.");
        return connection.SendAsync(data, cancellationToken);
    }

    // perf-reviewed 2026-12-03: per received chunk, not per character: one lock, one Feed (no allocation, parser is allocation-free), and replies are sent only when the terminal answered. No measurement: the page is driven by bytes from a socket or pipe, not by a benchmark loop.
    private void OnDataReceived(ReadOnlyMemory<byte> data)
    {
        lock (_gate)
        {
            _terminal.Feed(data.Span);
        }

        FlushReplies();
    }

    private void OnHostOutput(byte[] reply)
    {
        // Called while _gate is held (inside Feed), so only queue here.
        _replies.Add(reply);
    }

    private void FlushReplies()
    {
        byte[][] pending;
        lock (_gate)
        {
            if (_replies.Count == 0)
            {
                return;
            }

            pending = [.. _replies];
            _replies.Clear();
        }

        ITerminalConnection? connection = Connection;
        if (connection is null)
        {
            return;
        }

        _ = SendRepliesAsync(connection, pending);
    }

    private static async Task SendRepliesAsync(ITerminalConnection connection, byte[][] replies)
    {
        try
        {
            foreach (byte[] reply in replies)
            {
                await connection.SendAsync(reply).ConfigureAwait(false);
            }
        }
        catch (Exception ex) when (ex is IOException or ObjectDisposedException)
        {
            // The far end went away; the Closed event reports it.
        }
    }

    private void OnClosed(ITerminalConnection connection, string? reason)
    {
        lock (_gate)
        {
            if (!ReferenceEquals(_connection, connection))
            {
                return;
            }

            _connection = null;
            _lastError = reason;
        }
    }
}
