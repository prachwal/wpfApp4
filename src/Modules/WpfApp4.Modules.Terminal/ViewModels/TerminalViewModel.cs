using System.IO;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using WpfApp4.Behaviors;
using WpfApp4.Modules.Terminal.Connections;
using WpfApp4.Modules.Terminal.Services;
using WpfApp4.RasterDisplay.Glyphs;
using WpfApp4.Services;
using WpfApp4.ViewModels;
using WpfApp4.Terminal.Keyboard;
using WpfApp4.Terminal.Screen;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Modules.Terminal.ViewModels;

public sealed partial class TerminalViewModel : ViewModelBase, ITerminalController, IConsoleKeyboardSink, IConsoleKeyHandler, IDisposable
{
    public const string DecFontId = "dec-vt100-10x10";

    private readonly ILocalizationService _localization;
    private readonly TerminalSetupStore _setupStore;
    private readonly ITerminalTcpConnector _tcpConnector;
    private readonly ITerminalShellLauncher _shellLauncher;
    private readonly ITerminalSerialOpener _serialOpener;
    private string? _lastError;
    private readonly TerminalSession _session;
    private readonly TerminalScreenRenderer? _renderer;
    private readonly ScreenSnapshot _snapshot = new();
    private readonly DispatcherTimer _renderTimer;
    private TerminalSetup _setup;
    private WriteableBitmap? _bitmap;
    private long _renderedVersion = -1;
    private int _renderedColumns;
    private bool _disposed;

    [ObservableProperty]
    private ImageSource? _screenImage;

    [ObservableProperty]
    private bool _isConnected;

    [ObservableProperty]
    private string _statusText = string.Empty;

    [ObservableProperty]
    private bool _useTelnet;

    [ObservableProperty]
    private bool _isSetupWide;

    [ObservableProperty]
    private bool _isSetupUnderlineCursor;

    [ObservableProperty]
    private bool _isSetupReverseScreen;

    [ObservableProperty]
    private bool _isSetupBackspaceDelete;

    [ObservableProperty]
    private bool _isSetupNewLine;

    [ObservableProperty]
    private string _setupMessage = string.Empty;

    [ObservableProperty]
    private string _tcpHost = "localhost";

    [ObservableProperty]
    private int _tcpPort = 23;

    /// <summary>The user ticks this before Connect: the page opens a network connection only with it on.</summary>
    [ObservableProperty]
    private bool _isNetworkConsentGiven;

    /// <summary>The user ticks this before starting a shell on this computer.</summary>
    [ObservableProperty]
    private bool _isShellConsentGiven;

    [ObservableProperty]
    private string _serialPortName = "COM1";

    [ObservableProperty]
    private int _serialBaudRate = 9600;

    public TerminalViewModel(
        ILocalizationService localization,
        TerminalSetupStore setupStore,
        IEnumerable<IGlyphFontSource> fontSources,
        ITerminalTcpConnector tcpConnector,
        ITerminalShellLauncher shellLauncher,
        ITerminalSerialOpener serialOpener)
    {
        ArgumentNullException.ThrowIfNull(localization);
        ArgumentNullException.ThrowIfNull(setupStore);
        ArgumentNullException.ThrowIfNull(fontSources);
        ArgumentNullException.ThrowIfNull(tcpConnector);
        ArgumentNullException.ThrowIfNull(shellLauncher);
        ArgumentNullException.ThrowIfNull(serialOpener);
        _localization = localization;
        _setupStore = setupStore;
        _tcpConnector = tcpConnector;
        _shellLauncher = shellLauncher;
        _serialOpener = serialOpener;

        (_renderer, _) = CreateRenderer(fontSources);

        _setup = setupStore.Load();
        LoadSetupProperties(_setup);
        _session = new TerminalSession(BuildSettings(_setup));

        _renderTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(33) };
        _renderTimer.Tick += (_, _) => RefreshScreen();
        _renderTimer.Start();
        UpdateStatus();
    }

    public override string Title => _localization.GetString("Terminal_Title");

    public ILocalizationService Loc => _localization;

    /// <summary>Allowed key names for MCP (the enum names of the VT100 keys).</summary>
    public IReadOnlyList<string> KeyNames { get; } = Enum.GetNames<VtKey>();

    public IReadOnlyList<int> ColumnModes { get; } = [80, 132];

    public TerminalStateInfo GetState() => new(
        IsConnected,
        _session.Connection?.Kind,
        _session.Columns,
        _session.KeyModes(_setup.BackspaceSendsDelete).ApplicationCursor,
        _session.LastError);

    // MCP and the page call this. Only the loopback is reachable from MCP: TCP and shells have their own user actions.
    [RelayCommand]
    public void ConnectLoopback()
    {
        Observe(_session.AttachAsync(new LoopbackConnection()));
        UpdateStatus();
    }

    /// <summary>Opens a TCP connection to the host and port typed on the page. Needs the consent toggle; not reachable from MCP.</summary>
    [RelayCommand]
    public void ConnectTcp()
    {
        if (!IsNetworkConsentGiven)
        {
            _lastError = _localization.GetString("Terminal_ConsentRequired");
            UpdateStatus();
            return;
        }

        string host = TcpHost.Trim();
        if (host.Length == 0 || host.Any(char.IsWhiteSpace) || TcpPort is < 1 or > 65535)
        {
            _lastError = _localization.GetString("Terminal_TcpInvalid");
            UpdateStatus();
            return;
        }

        Observe(ConnectTcpAsync(host, TcpPort, UseTelnet));
        UpdateStatus();
    }

    private async Task ConnectTcpAsync(string host, int port, bool telnet)
    {
        Stream stream = await _tcpConnector.ConnectAsync(host, port, CancellationToken.None).ConfigureAwait(true);
        await _session.AttachAsync(new StreamTerminalConnection(telnet ? "telnet" : "tcp", telnet ? new TelnetStream(stream) : stream)).ConfigureAwait(true);
        _lastError = null;
    }

    /// <summary>Starts cmd.exe on a pseudo console. Needs the shell consent toggle; not reachable from MCP.</summary>
    [RelayCommand]
    public void StartLocalShell() => StartShell("shell", "cmd.exe");

    /// <summary>Starts WSL (the default distribution). Needs the shell consent toggle; not reachable from MCP.</summary>
    [RelayCommand]
    public void StartWsl() => StartShell("wsl", "wsl.exe");

    private void StartShell(string kind, string commandLine)
    {
        if (!IsShellConsentGiven)
        {
            _lastError = _localization.GetString("Terminal_ShellConsentRequired");
            UpdateStatus();
            return;
        }

        Observe(StartShellAsync(kind, commandLine));
        UpdateStatus();
    }

    private async Task StartShellAsync(string kind, string commandLine)
    {
        Stream stream = await _shellLauncher.StartAsync(commandLine, _session.Columns, ScreenSnapshot.Rows, CancellationToken.None).ConfigureAwait(true);
        await _session.AttachAsync(new StreamTerminalConnection(kind, stream)).ConfigureAwait(true);
        _lastError = null;
    }

    public IReadOnlyList<int> SerialBaudRates { get; } = SerialLineOptions.BaudRates;

    /// <summary>Opens the host serial port typed on the page. Not reachable from MCP.</summary>
    [RelayCommand]
    public void ConnectSerial()
    {
        string name = SerialPortName.Trim();
        if (name.Length == 0 || name.Any(char.IsWhiteSpace) || !SerialLineOptions.BaudRates.Contains(SerialBaudRate))
        {
            _lastError = _localization.GetString("Terminal_SerialInvalid");
            UpdateStatus();
            return;
        }

        Observe(ConnectSerialAsync(name, SerialBaudRate));
        UpdateStatus();
    }

    private async Task ConnectSerialAsync(string name, int baudRate)
    {
        Stream stream = _serialOpener.Open(name, baudRate);
        await _session.AttachAsync(new StreamTerminalConnection("serial", stream)).ConfigureAwait(true);
        _lastError = null;
    }

    [RelayCommand]
    public void Disconnect()
    {
        Observe(_session.DetachAsync());
        UpdateStatus();
    }

    public int SendText(string text)
    {
        ArgumentNullException.ThrowIfNull(text);
        RequireConnection();
        byte[] bytes = new byte[text.Length];
        int count = VtKeyEncoder.EncodeText(text, bytes);
        Observe(_session.SendAsync(bytes.AsMemory(0, count)).AsTask());
        return count;
    }

    public int SendKey(string key)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(key);
        if (!Enum.TryParse(key, ignoreCase: false, out VtKey vtKey) || !Enum.IsDefined(vtKey))
        {
            throw new ArgumentException($"Unknown key '{key}'. Allowed: {string.Join(", ", KeyNames)}.", nameof(key));
        }

        RequireConnection();
        byte[] bytes = new byte[VtKeyEncoder.MaxSequenceLength];
        int count = VtKeyEncoder.Encode(vtKey, _session.KeyModes(_setup.BackspaceSendsDelete), bytes);
        Observe(_session.SendAsync(bytes.AsMemory(0, count)).AsTask());
        return count;
    }

    public string ScreenText() => _session.ScreenText();

    public void SetColumns(int columns)
    {
        if (columns is not (80 or 132))
        {
            throw new ArgumentOutOfRangeException(nameof(columns), columns, "Allowed values: 80, 132.");
        }

        ApplyColumns(columns);
    }

    [RelayCommand]
    private void Use80Columns() => ApplyColumns(80);

    [RelayCommand]
    private void Use132Columns() => ApplyColumns(132);

    [RelayCommand]
    private void SaveSetup()
    {
        _setup = new TerminalSetup(
            Columns: IsSetupWide ? 132 : 80,
            UnderlineCursor: IsSetupUnderlineCursor,
            ReverseScreen: IsSetupReverseScreen,
            BackspaceSendsDelete: IsSetupBackspaceDelete,
            NewLine: IsSetupNewLine);
        _setupStore.Save(_setup);
        _session.Configure(_ => BuildSettings(_setup));
        SetupMessage = _localization.GetString("Terminal_SetupSaved");
    }

    public void TypeText(string text)
    {
        if (!IsConnected || string.IsNullOrEmpty(text))
        {
            return;
        }

        // Control characters come from the key handler (Ctrl+letter, Enter, Tab); only printable text is typed here.
        byte[] bytes = new byte[text.Length];
        int count = 0;
        foreach (char ch in text)
        {
            if (ch >= 0x20 && ch != 0x7F)
            {
                bytes[count++] = ch < 0x80 ? (byte)ch : (byte)'?';
            }
        }

        if (count > 0)
        {
            Observe(_session.SendAsync(bytes.AsMemory(0, count)).AsTask());
        }
    }

    public bool HandleKeyDown(Key key, ModifierKeys modifiers)
    {
        if (!IsConnected)
        {
            return false;
        }

        Span<byte> buffer = stackalloc byte[VtKeyEncoder.MaxSequenceLength];
        if (TerminalKeyMap.TryMap(key, out VtKey vtKey))
        {
            int count = VtKeyEncoder.Encode(vtKey, _session.KeyModes(_setup.BackspaceSendsDelete), buffer);
            return count > 0 && SendFromKey(buffer[..count]);
        }

        if ((modifiers & ModifierKeys.Control) != 0 && key is >= Key.A and <= Key.Z)
        {
            int count = VtKeyEncoder.EncodeControl((char)('A' + ((int)key - (int)Key.A)), buffer);
            return count > 0 && SendFromKey(buffer[..count]);
        }

        return false;
    }

    public void HandleKeyUp(Key key)
    {
    }

    public void ReleaseKeys()
    {
    }

    /// <summary>Renders the screen into the bitmap if it changed since the last frame (also runs from the 30 Hz timer).</summary>
    public void RefreshScreen()
    {
        UpdateStatus();
        if (_renderer is null)
        {
            return;
        }

        long version = _session.Version;
        int columns = _session.Columns;
        if (version == _renderedVersion && columns == _renderedColumns)
        {
            return;
        }

        _session.CopyScreen(_snapshot);
        _renderer.Render(_snapshot, _snapshot.ReverseScreen);
        int width = _renderer.FrameWidth;
        int height = _renderer.FrameHeight;
        if (_bitmap is null || _bitmap.PixelWidth != width || _bitmap.PixelHeight != height)
        {
            _bitmap = new WriteableBitmap(width, height, 96, 96, PixelFormats.Bgra32, null);
            ScreenImage = _bitmap;
        }

        _bitmap.WritePixels(new Int32Rect(0, 0, width, height), _renderer.Frame, width * 4, 0);
        _renderedVersion = _snapshot.Version;
        _renderedColumns = _snapshot.Columns;
    }

    public void Dispose()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;
        _renderTimer.Stop();
        Observe(_session.DetachAsync());
    }

    private static (TerminalScreenRenderer? Renderer, string? Error) CreateRenderer(IEnumerable<IGlyphFontSource> fontSources)
    {
        IGlyphFontSource? source = fontSources.FirstOrDefault(candidate => candidate.Id == DecFontId);
        if (source is null)
        {
            return (null, "DecFontSourceMissing");
        }

        try
        {
            return (new TerminalScreenRenderer(source.Load()), null);
        }
        catch (Exception ex) when (ex is FileNotFoundException or InvalidDataException)
        {
            return (null, ex.Message);
        }
    }

    private static TerminalSettings BuildSettings(TerminalSetup setup) => TerminalSettings.FactoryDefaults with
    {
        Columns = setup.Columns,
        CursorStyle = setup.UnderlineCursor ? CursorStyle.Underline : CursorStyle.Block,
        ReverseScreen = setup.ReverseScreen,
        NewLine = setup.NewLine,
    };

    private void LoadSetupProperties(TerminalSetup setup)
    {
        IsSetupWide = setup.Columns == 132;
        IsSetupUnderlineCursor = setup.UnderlineCursor;
        IsSetupReverseScreen = setup.ReverseScreen;
        IsSetupBackspaceDelete = setup.BackspaceSendsDelete;
        IsSetupNewLine = setup.NewLine;
    }

    private void ApplyColumns(int columns)
    {
        _setup = _setup with { Columns = columns };
        IsSetupWide = columns == 132;
        _session.Configure(current => current with { Columns = columns });
        UpdateStatus();
    }

    private bool SendFromKey(ReadOnlySpan<byte> bytes)
    {
        Observe(_session.SendAsync(bytes.ToArray()).AsTask());
        return true;
    }

    private void RequireConnection()
    {
        if (_session.Connection is null)
        {
            throw new InvalidOperationException(_localization.GetString("Terminal_NotConnected"));
        }
    }

    // Sends and connects are asynchronous; a failure lands in the status line instead of an unobserved task.
    private async void Observe(Task task)
    {
        try
        {
            await task.ConfigureAwait(true);
        }
        catch (Exception ex) when (ex is not OperationCanceledException)
        {
            _lastError = ex.Message;
        }

        UpdateStatus();
    }

    private void UpdateStatus()
    {
        bool connected = _session.Connection is not null;
        IsConnected = connected;
        if (_renderer is null)
        {
            StatusText = _localization.GetString("Terminal_FontMissing");
            return;
        }

        if (connected)
        {
            StatusText = string.Format(System.Globalization.CultureInfo.CurrentCulture, _localization.GetString("Terminal_StatusConnected"), _session.Connection!.Kind);
            return;
        }

        StatusText = (_session.LastError ?? _lastError) is { Length: > 0 } error
            ? string.Format(System.Globalization.CultureInfo.CurrentCulture, _localization.GetString("Terminal_StatusError"), error)
            : _localization.GetString("Terminal_StatusDisconnected");
    }
}
