using System.IO;
using System.Windows.Input;
using WpfApp4.Modules.Terminal.Connections;
using WpfApp4.Modules.Terminal.Services;
using WpfApp4.Modules.Terminal.ViewModels;
using WpfApp4.Services;

namespace WpfApp4.Modules.Terminal.Tests;

public sealed class TerminalViewModelTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfapp4-terminal-vm-" + Guid.NewGuid().ToString("N"));
    private readonly List<TerminalViewModel> _viewModels = [];

    public void Dispose()
    {
        foreach (TerminalViewModel viewModel in _viewModels)
        {
            viewModel.Dispose();
        }

        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private readonly FakeDuplexStream _tcpStream = new();
    private readonly FakeShellLauncher _shell = new(new FakeDuplexStream());
    private FakeTcpConnector? _tcp;

    private FakeTcpConnector Tcp => _tcp ??= new FakeTcpConnector(_tcpStream);

    private TerminalViewModel Create(bool withFont = true)
    {
        FakeTcpConnector tcp = Tcp;
        var sources = withFont ? new[] { new FakeFontSource(Fonts.Synthetic()) } : Array.Empty<FakeFontSource>();
        var viewModel = new TerminalViewModel(
            new FakeLocalization(),
            new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json")),
            sources,
            tcp,
            _shell,
            new FakeSerialOpener(new FakeDuplexStream()));
        _viewModels.Add(viewModel);
        return viewModel;
    }

    [Fact]
    public void ConnectLoopback_OpensTheLoopbackAndSendText_Echoes()
    {
        var viewModel = Create();

        viewModel.ConnectLoopback();
        int sent = viewModel.SendText("ok");

        viewModel.GetState().Connected.Should().BeTrue();
        viewModel.GetState().ConnectionKind.Should().Be("loopback");
        sent.Should().Be(2);
        viewModel.ScreenText().Should().StartWith("ok");
    }

    [Fact]
    public void SendText_WithoutConnection_IsRefused()
    {
        var viewModel = Create();

        Action send = () => viewModel.SendText("x");

        send.Should().Throw<InvalidOperationException>();
    }

    [Fact]
    public void SendKey_UnknownName_IsRefusedWithAllowedValues()
    {
        var viewModel = Create();
        viewModel.ConnectLoopback();

        Action send = () => viewModel.SendKey("NoSuchKey");

        send.Should().Throw<ArgumentException>().WithMessage("*Pf1*");
    }

    [Fact]
    public void SendKey_KnownName_SendsTheSequence()
    {
        var viewModel = Create();
        viewModel.ConnectLoopback();

        viewModel.SendKey("Pf1").Should().Be(3);
    }

    [Fact]
    public void KeyNames_AreTheVtKeyNames()
    {
        var viewModel = Create();

        viewModel.KeyNames.Should().Contain(["Up", "Pf1", "Keypad0", "Enter"]);
        viewModel.ColumnModes.Should().Equal(80, 132);
    }

    [Theory]
    [InlineData(80)]
    [InlineData(132)]
    public void SetColumns_AcceptsTheTwoModes(int columns)
    {
        var viewModel = Create();

        viewModel.SetColumns(columns);

        viewModel.GetState().Columns.Should().Be(columns);
    }

    [Fact]
    public void SetColumns_OtherValue_IsRefused()
    {
        var viewModel = Create();

        Action set = () => viewModel.SetColumns(100);

        set.Should().Throw<ArgumentOutOfRangeException>();
    }

    [Fact]
    public void HandleKeyDown_MappedKey_IsHandledOnlyWhenConnected()
    {
        var viewModel = Create();

        viewModel.HandleKeyDown(Key.Up, ModifierKeys.None).Should().BeFalse();

        viewModel.ConnectLoopback();
        viewModel.HandleKeyDown(Key.Up, ModifierKeys.None).Should().BeTrue();
    }

    [Fact]
    public void HandleKeyDown_ControlLetter_IsHandled()
    {
        var viewModel = Create();
        viewModel.ConnectLoopback();

        viewModel.HandleKeyDown(Key.C, ModifierKeys.Control).Should().BeTrue();
        viewModel.HandleKeyDown(Key.D1, ModifierKeys.None).Should().BeFalse();
    }

    [Fact]
    public void TypeText_SendsPrintableCharactersOnly()
    {
        var viewModel = Create();
        viewModel.ConnectLoopback();

        viewModel.TypeText("a\u0003b");

        viewModel.ScreenText().Should().StartWith("ab");
    }

    [Fact]
    public void RefreshScreen_RendersTheDecFontFrame()
    {
        var viewModel = Create();
        viewModel.ConnectLoopback();
        viewModel.SendText("Hi");

        viewModel.RefreshScreen();

        viewModel.ScreenImage.Should().NotBeNull();
        viewModel.ScreenImage!.Width.Should().Be(800);
        viewModel.ScreenImage.Height.Should().Be(240);
    }

    [Fact]
    public void WithoutFont_TheStatusSaysSo()
    {
        var viewModel = Create(withFont: false);

        viewModel.StatusText.Should().Be("Terminal_FontMissing");
    }

    [Fact]
    public void SaveSetup_PersistsTheChoices()
    {
        var viewModel = Create();
        viewModel.IsSetupWide = true;
        viewModel.IsSetupNewLine = true;

        viewModel.SaveSetupCommand.Execute(null);

        new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json")).Load()
            .Should().Be(new TerminalSetup(Columns: 132, NewLine: true, BackspaceSendsDelete: true));
    }
}

public sealed class TerminalViewModelTcpTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfapp4-terminal-tcp-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDuplexStream _stream = new();
    private readonly FakeDuplexStream _shellStream = new();
    private readonly FakeTcpConnector _connector;
    private readonly TerminalViewModel _viewModel;

    public TerminalViewModelTcpTests()
    {
        _connector = new FakeTcpConnector(_stream);
        _viewModel = new TerminalViewModel(
            new FakeLocalization(),
            new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json")),
            [new FakeFontSource(Fonts.Synthetic())],
            _connector,
            new FakeShellLauncher(_shellStream), new FakeSerialOpener(new FakeDuplexStream()));
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(5);
        }
    }

    [Fact]
    public void ConnectTcp_WithoutConsent_OpensNothing()
    {
        _viewModel.IsNetworkConsentGiven = false;

        _viewModel.ConnectTcp();

        _connector.Calls.Should().BeEmpty();
        _viewModel.IsConnected.Should().BeFalse();
    }

    [Fact]
    public void ConnectTcp_InvalidPort_IsRefusedBeforeConnecting()
    {
        _viewModel.IsNetworkConsentGiven = true;
        _viewModel.TcpPort = 70000;

        _viewModel.ConnectTcp();

        _connector.Calls.Should().BeEmpty();
    }

    [Fact]
    public async Task ConnectTcp_WithConsent_ConnectsAndShowsTheServerText()
    {
        _viewModel.IsNetworkConsentGiven = true;
        _viewModel.TcpHost = "bbs.example.test";
        _viewModel.TcpPort = 2323;

        _viewModel.ConnectTcp();
        await WaitUntilAsync(() => { _viewModel.RefreshScreen(); return _viewModel.IsConnected; });
        _stream.Deliver("Hello from server"u8);
        await WaitUntilAsync(() => _viewModel.ScreenText().Contains("Hello", StringComparison.Ordinal));

        _connector.Calls.Should().Equal(("bbs.example.test", 2323));
        _viewModel.GetState().ConnectionKind.Should().Be("tcp");
        _viewModel.ScreenText().Should().Contain("Hello from server");
    }

    [Fact]
    public async Task TypedText_IsWrittenToTheStream()
    {
        _viewModel.IsNetworkConsentGiven = true;
        _viewModel.ConnectTcp();
        await WaitUntilAsync(() => { _viewModel.RefreshScreen(); return _viewModel.IsConnected; });

        _viewModel.TypeText("ls");

        await WaitUntilAsync(() => _stream.Written.Length >= 2);
        _stream.Written.Should().Equal("ls"u8.ToArray());
    }

    [Fact]
    public async Task RemoteClose_DisconnectsAndShowsTheStatus()
    {
        _viewModel.IsNetworkConsentGiven = true;
        _viewModel.ConnectTcp();
        await WaitUntilAsync(() => { _viewModel.RefreshScreen(); return _viewModel.IsConnected; });

        _stream.RemoteClose();
        await WaitUntilAsync(() => { _viewModel.RefreshScreen(); return !_viewModel.IsConnected; });

        _viewModel.IsConnected.Should().BeFalse();
    }

    [Fact]
    public void ConnectFailure_ShowsTheReasonAndStaysDisconnected()
    {
        var failing = new FakeTcpConnector(_stream, new System.Net.Sockets.SocketException(10061));
        using var viewModel = new TerminalViewModel(
            new FakeLocalization(),
            new TerminalSetupStore(Path.Combine(_directory, "failing.json")),
            [new FakeFontSource(Fonts.Synthetic())],
            failing,
            new FakeShellLauncher(_shellStream), new FakeSerialOpener(new FakeDuplexStream()));
        viewModel.IsNetworkConsentGiven = true;

        viewModel.ConnectTcp();

        viewModel.IsConnected.Should().BeFalse();
        viewModel.StatusText.Should().Be("Terminal_StatusError");
        failing.Calls.Should().HaveCount(1);
    }
}

public sealed class TerminalViewModelShellTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfapp4-terminal-shell-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDuplexStream _tcpStream = new();
    private readonly FakeDuplexStream _shellStream = new();
    private readonly FakeShellLauncher _launcher;
    private readonly TerminalViewModel _viewModel;

    public TerminalViewModelShellTests()
    {
        _launcher = new FakeShellLauncher(_shellStream);
        _viewModel = new TerminalViewModel(
            new FakeLocalization(),
            new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json")),
            [new FakeFontSource(Fonts.Synthetic())],
            new FakeTcpConnector(_tcpStream),
            _launcher,
            new FakeSerialOpener(new FakeDuplexStream()));
    }

    public void Dispose()
    {
        _viewModel.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    private static async Task WaitUntilAsync(Func<bool> condition)
    {
        for (int i = 0; i < 200 && !condition(); i++)
        {
            await Task.Delay(5);
        }
    }

    [Fact]
    public void StartLocalShell_WithoutConsent_StartsNothing()
    {
        _viewModel.IsShellConsentGiven = false;

        _viewModel.StartLocalShell();

        _launcher.Calls.Should().BeEmpty();
        _viewModel.IsConnected.Should().BeFalse();
    }

    [Fact]
    public async Task StartLocalShell_WithConsent_RunsCmdOnTheScreenSize()
    {
        _viewModel.IsShellConsentGiven = true;

        _viewModel.StartLocalShell();
        await WaitUntilAsync(() => { _viewModel.RefreshScreen(); return _viewModel.IsConnected; });

        _launcher.Calls.Should().ContainSingle()
            .Which.Should().Be(("cmd.exe", 80, 24));
        _viewModel.GetState().ConnectionKind.Should().Be("shell");
    }

    [Fact]
    public async Task StartWsl_WithConsent_StartsWslAndShowsItsOutput()
    {
        _viewModel.IsShellConsentGiven = true;

        _viewModel.StartWsl();
        await WaitUntilAsync(() => _viewModel.IsConnected);
        _shellStream.Deliver("user@host:~$ "u8);
        await WaitUntilAsync(() => _viewModel.ScreenText().Contains("user@host", StringComparison.Ordinal));

        _launcher.Calls.Single().CommandLine.Should().Be("wsl.exe");
        _viewModel.GetState().ConnectionKind.Should().Be("wsl");
    }

    [Fact]
    public async Task TypedText_GoesToTheShell()
    {
        _viewModel.IsShellConsentGiven = true;
        _viewModel.StartLocalShell();
        await WaitUntilAsync(() => _viewModel.IsConnected);

        _viewModel.TypeText("dir");

        await WaitUntilAsync(() => _shellStream.Written.Length >= 3);
        _shellStream.Written.Should().Equal("dir"u8.ToArray());
    }

    [Fact]
    public void StartShell_LauncherFailure_StaysDisconnected()
    {
        var failing = new FakeShellLauncher(_shellStream, new InvalidOperationException("no ConPTY"));
        using var viewModel = new TerminalViewModel(
            new FakeLocalization(),
            new TerminalSetupStore(Path.Combine(_directory, "failing-shell.json")),
            [new FakeFontSource(Fonts.Synthetic())],
            new FakeTcpConnector(_tcpStream),
            failing, new FakeSerialOpener(new FakeDuplexStream()));
        viewModel.IsShellConsentGiven = true;

        viewModel.StartLocalShell();

        viewModel.IsConnected.Should().BeFalse();
        viewModel.StatusText.Should().Be("Terminal_StatusError");
        failing.Calls.Should().HaveCount(1);
    }
}

public sealed class TerminalViewModelSerialTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), "wpfapp4-terminal-serial-" + Guid.NewGuid().ToString("N"));
    private readonly FakeDuplexStream _serialStream = new();
    private readonly FakeSerialOpener _opener;
    private readonly TerminalViewModel _viewModel;

    public TerminalViewModelSerialTests()
    {
        _opener = new FakeSerialOpener(_serialStream);
        _viewModel = Build(_opener);
    }

    private TerminalViewModel Build(FakeSerialOpener opener) => new(
        new FakeLocalization(),
        new TerminalSetupStore(Path.Combine(_directory, "terminal-setup.json")),
        [new FakeFontSource(Fonts.Synthetic())],
        new FakeTcpConnector(new FakeDuplexStream()),
        new FakeShellLauncher(new FakeDuplexStream()),
        opener);

    public void Dispose()
    {
        _viewModel.Dispose();
        if (Directory.Exists(_directory))
        {
            Directory.Delete(_directory, recursive: true);
        }
    }

    [Fact]
    public async Task ConnectSerial_OpensThePortAtTheChosenSpeedAndShowsData()
    {
        _viewModel.SerialPortName = "COM3";
        _viewModel.SerialBaudRate = 19200;

        _viewModel.ConnectSerial();
        _serialStream.Deliver("login: "u8);
        for (int i = 0; i < 200 && !_viewModel.ScreenText().Contains("login", StringComparison.Ordinal); i++)
        {
            await Task.Delay(5);
        }

        _opener.Calls.Should().Equal(("COM3", 19200));
        _viewModel.GetState().ConnectionKind.Should().Be("serial");
        _viewModel.ScreenText().Should().Contain("login");
    }

    [Theory]
    [InlineData("", 9600)]
    [InlineData("COM 3", 9600)]
    [InlineData("COM3", 1234)]
    public void ConnectSerial_BadNameOrSpeed_IsRefusedBeforeOpening(string name, int baud)
    {
        _viewModel.SerialPortName = name;
        _viewModel.SerialBaudRate = baud;

        _viewModel.ConnectSerial();

        _opener.Calls.Should().BeEmpty();
        _viewModel.IsConnected.Should().BeFalse();
    }

    [Fact]
    public void ConnectSerial_PortInUse_ShowsTheError()
    {
        var failing = new FakeSerialOpener(_serialStream, new IOException("port in use"));
        using var viewModel = Build(failing);

        viewModel.ConnectSerial();

        viewModel.IsConnected.Should().BeFalse();
        viewModel.StatusText.Should().Be("Terminal_StatusError");
    }

    [Fact]
    public void SerialBaudRates_AreTheSharedSpeedList()
    {
        _viewModel.SerialBaudRates.Should().Contain(9600);
    }
}
