using WpfApp4.Emu.Abstractions.Chips;
using WpfApp4.Emu.Devices.Pc;

namespace WpfApp4.Emu.Devices.Pc.Tests;

/// <summary>
/// Zapis i wczytanie stanu układów (<c>CaptureState</c>/<c>RestoreState</c>). Najważniejsze: po wczytaniu kanał PIT dalej
/// zgłasza zmianę wyjścia (inaczej przerwanie zegara z kanału 0 nie dotarłoby do PIC), a PIC zachowuje żądania i maskę.
/// </summary>
public sealed class PcChipStateTests
{
    [Fact]
    public void Pit_RestoredChannel_KeepsReportingOutputChanges()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x34); // kanał 0, zapis młodszy+starszy bajt, tryb 2
        pit.Out(0x40, 4);
        pit.Out(0x40, 0);
        var saved = pit.CaptureState();

        var restored = new Pit8253();
        restored.RestoreState(saved);
        var changes = 0;
        restored.ChannelOutputChanged += (channel, _) => { if (channel == 0) changes++; };
        restored.Advance(1_000);

        changes.Should().BeGreaterThan(0, "the notifier is attached again after RestoreState");
    }

    [Fact]
    public void Pit_RestoreThenCapture_ShouldGiveTheSameState()
    {
        var pit = new Pit8253();
        pit.Out(0x43, 0x36); // kanał 0, tryb 3
        pit.Out(0x40, 0x34);
        pit.Out(0x40, 0x12);
        pit.Advance(777);
        var saved = pit.CaptureState();

        var restored = new Pit8253();
        restored.RestoreState(saved);

        restored.CaptureState().Should().BeEquivalentTo(saved);
    }

    [Fact]
    public void Pic_RestoredController_KeepsRequestsMaskAndPriority()
    {
        var pic = new Pic8259();
        pic.Out(0x21, 0xFB);  // maska: odblokowany tylko IRQ2 (kaskada)
        pic.RequestIrq(0);
        pic.RequestIrq(5);
        var saved = pic.CaptureState();

        var restored = new Pic8259();
        restored.RestoreState(saved);

        restored.RequestRegister.Should().Be(0x21);
        restored.MaskRegister.Should().Be(0xFB);
        restored.CaptureState().Should().BeEquivalentTo(saved);
    }

    [Fact]
    public void Ppi_RestoredKeyboardQueue_KeepsPendingScanCodes()
    {
        var ppi = new Ppi8255(ibm5150: true);
        ppi.TryEnqueueKeyScanCodes([0x1E, 0x9E, 0x3B]);
        var saved = ppi.CaptureState();

        var restored = new Ppi8255(ibm5150: true);
        restored.RestoreState(saved);

        restored.CaptureState().KeyboardScanCodes.Should().Equal(0x1E, 0x9E, 0x3B);
    }

    [Fact]
    public void Kbc_RestoreResumesQueuedAndScheduledOutputAtSavedCycles()
    {
        var kbc = new Kbc8042();
        _ = kbc.In(0x60); // clear the power-on BAT byte
        kbc.Out(0x64, 0x60);
        kbc.Out(0x60, 0x41); // enable keyboard IRQ and set-2 translation
        kbc.Out(0x64, 0xD1);
        kbc.Out(0x60, 0x03); // output-port latch: A20 and reset released
        kbc.SetInputPort(0x83);
        kbc.TrySendKey(0x1C, pressed: true).Should().BeTrue();
        kbc.TrySendKey(0x1C, pressed: false).Should().BeTrue();
        kbc.Out(0x60, 0xFF); // schedules ACK and BAT
        kbc.In(0x60).Should().Be(0x1E);
        kbc.Advance(1_500);
        var saved = kbc.CaptureState();

        var restored = new Kbc8042();
        restored.RestoreState(saved);
        restored.CaptureState().Should().BeEquivalentTo(saved);
        restored.Advance(499);
        (restored.In(0x64) & 1).Should().Be(0, "ACK is not due until cycle 2,000");
        restored.Advance(1);
        (restored.In(0x64) & 1).Should().Be(0, "queued scan codes and output pacing stay ahead of the scheduled ACK");
        restored.Advance(8_000);
        restored.In(0x60).Should().Be(0x9E);
        restored.Advance(10_000);
        restored.In(0x60).Should().Be(0xFA);
        restored.A20Enabled.Should().BeTrue();
    }

    [Fact]
    public void Kbc_RestoreRejectsMalformedQueueWithoutChangingDevice()
    {
        var kbc = new Kbc8042();
        var saved = kbc.CaptureState();
        var malformed = saved with { OutputQueue = new byte[17] };

        var act = () => kbc.RestoreState(malformed);

        act.Should().Throw<InvalidDataException>();
        kbc.CaptureState().Should().BeEquivalentTo(saved);
    }

    [Fact]
    public void Dma_RestoreRejectsAWrongChannelCount()
    {
        var dma = new Dma8237();
        var saved = dma.CaptureState() with { Address = new ushort[3] };

        var act = () => dma.RestoreState(saved);

        act.Should().Throw<System.IO.InvalidDataException>();
    }
}
