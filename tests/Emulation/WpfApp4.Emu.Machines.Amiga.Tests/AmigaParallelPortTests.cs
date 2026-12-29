using WpfApp4.Emu.Abstractions;
using Xunit;

namespace WpfApp4.Emu.Machines.Amiga.Tests;

public sealed class AmigaParallelPortTests
{
    [Fact]
    public void FourPlayerAdapterEncodesActiveLowDirectionsAndFireLines()
    {
        AmigaParallelPort port = new() { Device = AmigaParallelDevice.FourPlayerAdapter };
        Assert.Equal(0xFF, port.DataLines);
        Assert.Equal(0xFF, port.StatusLines);

        // Player 3: up + right + fire -> PRB bits 0,3 low; status bit 2 (/SEL) low.
        port.SetFourPlayerJoystick(3, up: true, down: false, left: false, right: true, fire: true);
        Assert.Equal(0xF6, port.DataLines);
        Assert.Equal(0xFB, port.StatusLines);

        // Player 4: down + left + fire -> PRB bits 5,6 low; status bit 1 (/POUT) low.
        port.SetFourPlayerJoystick(4, up: false, down: true, left: true, right: false, fire: true);
        Assert.Equal(0x96, port.DataLines);
        Assert.Equal(0xF9, port.StatusLines);

        // Releasing resets active-low lines back high.
        port.Reset();
        Assert.Equal(0xFF, port.DataLines);
        Assert.Equal(0xFF, port.StatusLines);
    }

    [Fact]
    public void DisablingAdapterIgnoresJoystickInputAndReleasesLines()
    {
        AmigaParallelPort port = new();
        port.SetFourPlayerJoystick(3, true, false, false, false, true);
        Assert.Equal(0xFF, port.DataLines);
        Assert.Equal(0xFF, port.StatusLines);

        Assert.Throws<ArgumentOutOfRangeException>(() => port.SetFourPlayerJoystick(1, false, false, false, false, false));
    }

    [Fact]
    public void PrinterCapturesPrintableAndControlCharactersAndClears()
    {
        AmigaParallelPort port = new();
        port.WriteDataByte((byte)'X');
        Assert.Equal(0, port.PrinterByteCount);
        Assert.Equal(string.Empty, port.PrinterOutput);

        port.Device = AmigaParallelDevice.Printer;
        byte[] sample = [(byte)'H', (byte)'i', 0x09, 0x01, 0x0A, 0x0D, 0xE9];
        foreach (byte b in sample) port.WriteDataByte(b);

        Assert.Equal(sample.Length, port.PrinterByteCount);
        Assert.Equal("Hi\t.\n\r\u00E9", port.PrinterOutput);

        port.ClearPrinterOutput();
        Assert.Equal(0, port.PrinterByteCount);
        Assert.Equal(string.Empty, port.PrinterOutput);
    }

    [Fact]
    public void PrinterOutputIsBoundedDroppingOldestCharacters()
    {
        AmigaParallelPort port = new() { Device = AmigaParallelDevice.Printer };
        for (int i = 0; i < AmigaParallelPort.MaxPrinterOutputLength; i++)
            port.WriteDataByte((byte)'A');
        port.WriteDataByte((byte)'B');
        port.WriteDataByte((byte)'C');

        Assert.Equal(AmigaParallelPort.MaxPrinterOutputLength + 2, port.PrinterByteCount);
        Assert.Equal(AmigaParallelPort.MaxPrinterOutputLength, port.PrinterOutput.Length);
        Assert.EndsWith("ABC", port.PrinterOutput, StringComparison.Ordinal);
    }

    [Fact]
    public void BusRoutesCiaAPrbWritesToPrinterOnlyInPrinterMode()
    {
        AmigaProfile profile = AmigaProfile.All.Single(p => p.Id == "a500-pal-512k");
        AmigaBus bus = new(new byte[256 * 1024], profile, new AmigaCustomChips(new AmigaDenise()), new AmigaCia8520(), new AmigaCia8520());
        bus.WriteByte(0xBFE101, (byte)'N', M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ParallelPort.PrinterByteCount);

        bus.ParallelPort.Device = AmigaParallelDevice.FourPlayerAdapter;
        bus.WriteByte(0xBFE101, (byte)'F', M68kFunctionCode.SupervisorData);
        Assert.Equal(0, bus.ParallelPort.PrinterByteCount);

        bus.ParallelPort.Device = AmigaParallelDevice.Printer;
        Assert.Equal(0xFF, bus.ParallelPort.StatusLines);
        bus.WriteByte(0xBFE101, (byte)'O', M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xBFE101, (byte)'K', M68kFunctionCode.SupervisorData);
        bus.WriteByte(0xBFD100, (byte)'Z', M68kFunctionCode.SupervisorData); // CIA-B PRB ignored

        Assert.Equal(2, bus.ParallelPort.PrinterByteCount);
        Assert.Equal("OK", bus.ParallelPort.PrinterOutput);
    }

    [Fact]
    public void RearPanelPortsMatchProfileHardware()
    {
        AmigaProfile a500 = AmigaProfile.All.Single(p => p.Id == "a500-pal-512k");
        IReadOnlyList<AmigaPortInfo> a500Ports = a500.GetRearPanelPorts();
        Assert.Contains(a500Ports, p => p.Id == "joy1" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "joy2" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "audio" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "floppy_df0" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "floppy_ext" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "serial" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "parallel" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "rgb" && p.IsAvailable);
        Assert.Contains(a500Ports, p => p.Id == "composite" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_RcaMono");
        Assert.Contains(a500Ports, p => p.Id == "keyboard" && !p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_IntegratedKeyboard");
        Assert.DoesNotContain(a500Ports, p => p.Id == "ide" || p.Id == "pcmcia");

        AmigaProfile a1000 = AmigaProfile.All.Single(p => p.Id == "a1000-pal-512k");
        IReadOnlyList<AmigaPortInfo> a1000Ports = a1000.GetRearPanelPorts();
        Assert.Contains(a1000Ports, p => p.Id == "composite" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_RcaColor");
        Assert.Contains(a1000Ports, p => p.Id == "keyboard" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_ExternalKeyboard");
        Assert.DoesNotContain(a1000Ports, p => p.Id == "ide" || p.Id == "pcmcia");

        AmigaProfile a600 = AmigaProfile.All.Single(p => p.Id == "a600-pal-2m");
        IReadOnlyList<AmigaPortInfo> a600Ports = a600.GetRearPanelPorts();
        Assert.Contains(a600Ports, p => p.Id == "composite" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_RcaColor");
        Assert.Contains(a600Ports, p => p.Id == "keyboard" && !p.IsAvailable);
        Assert.Contains(a600Ports, p => p.Id == "ide" && p.IsAvailable);
        Assert.DoesNotContain(a600Ports, p => p.Id == "pcmcia");

        AmigaProfile a1200 = AmigaProfile.All.Single(p => p.Id == "a1200-pal-2m");
        IReadOnlyList<AmigaPortInfo> a1200Ports = a1200.GetRearPanelPorts();
        Assert.Contains(a1200Ports, p => p.Id == "composite" && p.IsAvailable && p.DetailKey == "Amiga_Port_Detail_RcaColor");
        Assert.Contains(a1200Ports, p => p.Id == "keyboard" && !p.IsAvailable);
        Assert.Contains(a1200Ports, p => p.Id == "ide" && p.IsAvailable);
        Assert.Contains(a1200Ports, p => p.Id == "pcmcia" && p.IsAvailable);
    }
}
