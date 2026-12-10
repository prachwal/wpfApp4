using System.IO;
using WpfApp4.Emu.Machines.SinclairQl;
using WpfApp4.Modules.SinclairQl.Services;
using WpfApp4.Services;

namespace WpfApp4.Modules.SinclairQl.Tests;

public sealed class QlSerialRomTests
{
    // Regression for the IPC serial read protocol (status bit 4, then RDS1 count byte + data), checked against the
    // real QDOS driver. Skipped when the optional local ROM is absent.
    [LocalQlRomFact]
    public void Ser1ReceivesLoopedBackBytesThroughTheRomDriver()
    {
        using SinclairQlEmulatorSession session = new();
        Assert.True(session.HasRom);
        LoopbackFactory factory = new();
        SerialLink link = new([factory]);
        session.SerialSocket.Link = link;
        Assert.True(link.Attach("loopback"));
        for (int i = 0; i < 2500; i++) session.StepFrame(); // boot to SuperBASIC
        Assert.True(session.TypeText("OPEN #3,ser1\r"));
        for (int i = 0; i < 600; i++) session.StepFrame();
        Assert.True(session.TypeText("PRINT #3,\"HI\":INPUT #3,a$:PRINT #3,a$;\"!\"\r"));
        for (int i = 0; i < 8000 && !link.ReadTranscript().Contains("HI!", StringComparison.Ordinal); i++) session.StepFrame();
        for (int i = 0; i < 200; i++) session.StepFrame(); // let the trailing newline go out
        // The transcript is what the computer sent: "HI", then what INPUT #3 read back from the loop, plus "!".
        Assert.Equal("HI\nHI!\n", link.ReadTranscript().Replace("\r", string.Empty, StringComparison.Ordinal));
    }

    private sealed class LoopbackFactory : ISerialPeripheralFactory
    {
        public string Id => "loopback";
        public string NameKey => "Loopback";
        public ISerialPeripheral Create() => new Loopback();
    }

    private sealed class Loopback : ISerialPeripheral, ISerialWirePlug
    {
        private readonly Queue<byte> _bytes = new();
        public string Status => "loopback";
        public void Receive(byte value) => _bytes.Enqueue(value);
        public bool TryRead(out byte value) => _bytes.TryDequeue(out value);
        public void Dispose() => _bytes.Clear();
    }
}

public sealed class LocalQlRomFactAttribute : FactAttribute
{
    public LocalQlRomFactAttribute()
    {
        string file = SinclairQlProfile.All[0].RomFileName;
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "sinclairql", file))) return;
        Skip = "Optional local Sinclair QL ROM is not present.";
    }
}
