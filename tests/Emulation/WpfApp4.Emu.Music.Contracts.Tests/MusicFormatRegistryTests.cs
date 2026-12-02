using WpfApp4.Emu.Music.Contracts;

namespace WpfApp4.Emu.Music.Contracts.Tests;

public sealed class MusicFormatRegistryTests
{
    private sealed class ThrowingProbeFormat : IMusicFormat
    {
        public string Name => "Broken";
        public MusicChip Chip => MusicChip.Ay;
        public IReadOnlyList<string> Extensions => [".brk"];
        public bool Probe(ReadOnlySpan<byte> data, string fileName) => throw new InvalidOperationException("probe bug");
        public IMusicPlayer Load(byte[] data, string fileName) => throw new NotSupportedException();
    }

    private sealed class AcceptingFormat : IMusicFormat
    {
        public string Name => "Accepting";
        public MusicChip Chip => MusicChip.Sid;
        public IReadOnlyList<string> Extensions => [".ok"];
        public bool Probe(ReadOnlySpan<byte> data, string fileName) => fileName.EndsWith(".ok", StringComparison.OrdinalIgnoreCase);
        public IMusicPlayer Load(byte[] data, string fileName) => throw new NotSupportedException();
    }

    [Fact]
    public void FindFormat_SkipsFormatWhoseProbeThrows()
    {
        MusicFormatRegistry registry = new([new ThrowingProbeFormat(), new AcceptingFormat()]);

        IMusicFormat? found = registry.FindFormat(new byte[] { 1, 2, 3 }, "tune.ok");

        Assert.IsType<AcceptingFormat>(found);
    }

    [Fact]
    public void FindFormat_ReturnsNull_WhenEveryProbeThrows()
    {
        MusicFormatRegistry registry = new([new ThrowingProbeFormat()]);

        Assert.Null(registry.FindFormat(new byte[] { 1 }, "tune.brk"));
    }

    [Theory]
    [InlineData("ripped.SNDH", ".sndh")]
    [InlineData("game.mus", ".mus")]
    public void Load_ReportsExtensionOfFileNoFormatAccepted(string fileName, string expectedExtension)
    {
        MusicFormatRegistry registry = new([new AcceptingFormat()]);

        MusicFormatException ex = Assert.Throws<MusicFormatException>(() => registry.Load(new byte[] { 1 }, fileName));

        Assert.Equal(expectedExtension, ex.Extension);
    }
}
