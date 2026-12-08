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
    public void Dma_RestoreRejectsAWrongChannelCount()
    {
        var dma = new Dma8237();
        var saved = dma.CaptureState() with { Address = new ushort[3] };

        var act = () => dma.RestoreState(saved);

        act.Should().Throw<System.IO.InvalidDataException>();
    }
}
