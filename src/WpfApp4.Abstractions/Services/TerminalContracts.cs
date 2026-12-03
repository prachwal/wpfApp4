namespace WpfApp4.Services;

/// <summary>
/// What the terminal page reports. Strings are the same values the MCP options list.
/// </summary>
public sealed record TerminalStateInfo(
    bool Connected,
    string? ConnectionKind,
    int Columns,
    bool ApplicationCursorKeys,
    string? LastError);

/// <summary>
/// The terminal page as seen by MCP. It deliberately has no method that opens a TCP connection or starts a shell or
/// serial device: those need an explicit user action on the page (consent toggle and Connect button). Only the
/// loopback connection can be opened from here.
/// </summary>
public interface ITerminalController
{
    /// <summary>Allowed <c>key</c> values for <see cref="SendKey"/>.</summary>
    IReadOnlyList<string> KeyNames { get; }

    /// <summary>Allowed column counts for <see cref="SetColumns"/>.</summary>
    IReadOnlyList<int> ColumnModes { get; }

    TerminalStateInfo GetState();

    /// <summary>Opens the in-process loopback connection (it echoes what is sent). Replaces a connection already open.</summary>
    void ConnectLoopback();

    /// <summary>Closes the open connection, if any.</summary>
    void Disconnect();

    /// <summary>Sends text to the open connection; returns the number of bytes sent. Refused when nothing is connected.</summary>
    int SendText(string text);

    /// <summary>Sends one key (a name from <see cref="KeyNames"/>); returns the number of bytes sent.</summary>
    int SendKey(string key);

    /// <summary>The screen as text, one line per row.</summary>
    string ScreenText();

    /// <summary>Switches the screen to 80 or 132 columns (a value from <see cref="ColumnModes"/>).</summary>
    void SetColumns(int columns);
}
