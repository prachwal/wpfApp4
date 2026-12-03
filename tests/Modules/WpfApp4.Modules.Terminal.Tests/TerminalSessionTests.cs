using System.Text;
using WpfApp4.Modules.Terminal.Connections;
using WpfApp4.Modules.Terminal.Services;
using WpfApp4.Terminal.SetUp;

namespace WpfApp4.Modules.Terminal.Tests;

public sealed class TerminalSessionTests
{
    private static TerminalSession NewSession() => new(TerminalSettings.FactoryDefaults);

    [Fact]
    public async Task Loopback_EchoesWhatIsSent()
    {
        var session = NewSession();
        await session.AttachAsync(new LoopbackConnection());

        await session.SendAsync("hi"u8.ToArray());

        session.ScreenText().Should().StartWith("hi");
    }

    [Fact]
    public async Task CursorReport_IsSentBackToTheConnectionAfterTheFeed()
    {
        var session = NewSession();
        var connection = new RecordingConnection();
        await session.AttachAsync(connection);

        connection.Push("\u001B[6n"u8);

        connection.Sent.Should().ContainSingle()
            .Which.Should().Equal(Encoding.ASCII.GetBytes("\u001B[1;1R"));
    }

    [Fact]
    public async Task Attach_StartsTheConnectionOnlyAfterSubscribing()
    {
        var session = NewSession();
        var connection = new RecordingConnection();

        await session.AttachAsync(connection);

        connection.Started.Should().BeTrue();
    }

    [Fact]
    public async Task Attach_ClosesThePreviousConnection()
    {
        var session = NewSession();
        var first = new RecordingConnection("first");
        var second = new RecordingConnection("second");
        await session.AttachAsync(first);

        await session.AttachAsync(second);

        first.Disposed.Should().BeTrue();
        session.Connection.Should().BeSameAs(second);
    }

    [Fact]
    public async Task Detach_ClosesTheConnectionAndForgetsIt()
    {
        var session = NewSession();
        var connection = new RecordingConnection();
        await session.AttachAsync(connection);

        await session.DetachAsync();

        connection.Disposed.Should().BeTrue();
        session.Connection.Should().BeNull();
    }

    [Fact]
    public async Task RemoteClose_ClearsTheConnectionAndKeepsTheReason()
    {
        var session = NewSession();
        var connection = new RecordingConnection();
        await session.AttachAsync(connection);

        connection.Fail("reset by peer");

        session.Connection.Should().BeNull();
        session.LastError.Should().Be("reset by peer");
    }

    [Fact]
    public async Task SendWithoutConnection_Throws()
    {
        var session = NewSession();

        Func<Task> send = async () => await session.SendAsync("x"u8.ToArray());

        await send.Should().ThrowAsync<InvalidOperationException>();
    }

    [Fact]
    public async Task Configure_ChangesColumns()
    {
        var session = NewSession();

        session.Configure(settings => settings with { Columns = 132 });

        session.Columns.Should().Be(132);
        await Task.CompletedTask;
    }
}
