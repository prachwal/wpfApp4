using WpfApp4.Emu.Devices.Fdc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>
/// Migawka NEC 765 (<see cref="Fdc765.CaptureState"/>): w czasie polecenia migawki nie ma (domknięcie to delegat),
/// po zakończeniu wczytanie daje ten sam stan i ten sam wynik SENSE INTERRUPT.
/// </summary>
public sealed class PcFdcStateTests
{
    private sealed class NoDma : IFdcDma
    {
        public bool Write(byte value, out bool terminalCount) { terminalCount = false; return true; }
        public bool Read(out byte value, out bool terminalCount) { value = 0; terminalCount = false; return true; }
    }

    [Fact]
    public void Capture_WhileACommandRuns_IsRefused_AndAfterItFinishesItRoundTrips()
    {
        var fdc = new Fdc765(new NoDma(), () => { }, 4_772_727);
        fdc.Out(0x3F2, 0x1C);                 // silnik A, DMA i IRQ włączone
        fdc.Out(0x3F5, 0x07);                 // RECALIBRATE
        fdc.Out(0x3F5, 0x00);                 // napęd A (bez obrazu: polecenie i tak trwa)
        fdc.IsBusy.Should().BeTrue();

        var act = () => fdc.CaptureState();
        act.Should().Throw<InvalidOperationException>();

        fdc.Advance(1_000_000);
        fdc.IsBusy.Should().BeFalse();
        var saved = fdc.CaptureState();

        var restored = new Fdc765(new NoDma(), () => { }, 4_772_727);
        restored.RestoreState(saved);
        restored.CaptureState().Should().BeEquivalentTo(saved);
        // SENSE INTERRUPT (ST0, PCN) z kolejki przerwań: oryginał i kopia dają te same bajty.
        fdc.Out(0x3F5, 0x08);
        restored.Out(0x3F5, 0x08);
        byte[] fromOriginal = [fdc.In(0x3F5), fdc.In(0x3F5)];
        byte[] fromRestored = [restored.In(0x3F5), restored.In(0x3F5)];
        fromRestored.Should().Equal(fromOriginal);
    }

    [Fact]
    public void Restore_WithWrongDriveCount_IsRejected()
    {
        var fdc = new Fdc765(new NoDma(), () => { }, 4_772_727);
        var saved = fdc.CaptureState() with { Cylinders = new byte[2] };

        var act = () => fdc.RestoreState(saved);

        act.Should().Throw<System.IO.InvalidDataException>();
    }
}
