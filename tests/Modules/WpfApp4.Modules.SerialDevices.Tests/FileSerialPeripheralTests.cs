using System.IO;
using System.Text;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.SerialDevices.Tests;

public sealed class FileSerialPeripheralTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), "wpfapp4-serial-file-" + Guid.NewGuid().ToString("N"));

    public FileSerialPeripheralTests() => Directory.CreateDirectory(_folder);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_folder, recursive: true);
        }
        catch (IOException)
        {
            // A file still open elsewhere is left for the temp cleaner; a test must not fail on cleanup.
        }
    }

    private string PathFor(string name) => Path.Combine(_folder, name);

    [Fact]
    public void Receive_AppendsBytesToTheOutputFile_AndKeepsWhatWasThere()
    {
        var path = PathFor("out.txt");
        File.WriteAllText(path, "old\n");
        using var device = new FileSerialPeripheral();

        Assert.True(device.SetOutputPath(path));
        foreach (var value in Encoding.ASCII.GetBytes("HELLO\r\n")) device.Receive(value);
        device.Dispose();

        Assert.Equal("old\nHELLO\r\n", File.ReadAllText(path));
    }

    [Fact]
    public void Receive_WithoutOutputFile_DropsTheBytesWithoutFailing()
    {
        using var device = new FileSerialPeripheral();

        device.Receive((byte)'X');

        Assert.Null(device.OutputPath);
    }

    [Fact]
    public void TryRead_FeedsTheInputFileInOrder_ThenStops()
    {
        var path = PathFor("in.txt");
        File.WriteAllText(path, "ABC");
        using var device = new FileSerialPeripheral();

        Assert.True(device.SetInputPath(path));

        var read = new StringBuilder();
        while (device.TryRead(out var value)) _ = read.Append((char)value);
        Assert.Equal("ABC", read.ToString());
        Assert.False(device.TryRead(out _));
    }

    [Fact]
    public void SetOutputPath_RefusesADirectory_AndKeepsThePreviousFile()
    {
        var kept = PathFor("kept.txt");
        using var device = new FileSerialPeripheral();
        Assert.True(device.SetOutputPath(kept));

        Assert.False(device.SetOutputPath(_folder));

        Assert.Equal(Path.GetFullPath(kept), device.OutputPath);
    }

    [Fact]
    public void SetOutputPath_RefusesAReadOnlyFile_WithoutTouchingIt()
    {
        var path = PathFor("readonly.txt");
        File.WriteAllText(path, "keep");
        File.SetAttributes(path, FileAttributes.ReadOnly);
        using var device = new FileSerialPeripheral();
        try
        {
            Assert.False(device.SetOutputPath(path));
            Assert.Null(device.OutputPath);
        }
        finally
        {
            File.SetAttributes(path, FileAttributes.Normal);
        }

        Assert.Equal("keep", File.ReadAllText(path));
    }

    [Fact]
    public void SetInputPath_RefusesAMissingFile()
    {
        using var device = new FileSerialPeripheral();

        Assert.False(device.SetInputPath(PathFor("missing.txt")));
        Assert.Null(device.InputPath);
    }

    [Fact]
    public void Factory_IsOfferedAsFile_AndAttachesThroughTheLink()
    {
        var path = PathFor("link.txt");
        var link = new SerialLink([new FileSerialPeripheralFactory()]);

        Assert.True(link.Attach("file"));

        Assert.Equal("file", link.AttachedId);
        var peripheral = link.AttachedPeripheral<ISerialFileDevice>();
        Assert.NotNull(peripheral);
        Assert.True(peripheral.SetOutputPath(path));
        link.FromMachine((byte)'Q');
        link.Dispose();
        Assert.Equal("Q", File.ReadAllText(path));
    }
}
