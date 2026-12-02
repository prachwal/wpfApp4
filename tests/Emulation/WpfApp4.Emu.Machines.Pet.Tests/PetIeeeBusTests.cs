using WpfApp4.Emu.Machines.Pet.Ieee;
using WpfApp4.Emu.Devices.Printers;

namespace WpfApp4.Emu.Machines.Pet.Tests;

/// <summary>
/// Magistrala IEEE-488 PET-a (model linii z VICE: <c>src/parallel/parallel.c</c>): adresowanie, wysyłanie bajtów do
/// urządzenia i odbiór od urządzenia z linią EOI. Testy nie potrzebują ROM-ów.
/// </summary>
public sealed class PetIeeeBusTests
{
    [Fact]
    public void PrinterAtAddress4_IgnoresOpenNameAndCapturesSelectedChannelWrites()
    {
        var bus = new PetIeeeBus();
        var capture = new PrintCapture();
        bus.AttachDevice(new PetIeeePrinter(capture));

        Listen(bus, deviceAddress: 4);
        SendByte(bus, 0xF0);
        bus.SetAtn(false);
        SendByte(bus, (byte)'X');
        bus.SetAtn(true);
        SendByte(bus, 0x3F);

        Listen(bus, deviceAddress: 4);
        SendByte(bus, 0x60);
        bus.SetAtn(false);
        SendByte(bus, (byte)'H');
        SendByte(bus, (byte)'I');
        SendByte(bus, 0x0D);

        Assert.Equal(new byte[] { (byte)'H', (byte)'I', 0x0D }, capture.ToArray());
    }

    [Fact]
    public void ListenAndOpen_ShouldOpenChannelInDevice()
    {
        var bus = new PetIeeeBus();
        var device = new FakeDevice(8);
        bus.AttachDevice(device);

        Listen(bus, deviceAddress: 8);
        SendByte(bus, 0xF0); // OPEN, SA = 0

        Assert.Equal((byte)0, Assert.Single(device.OpenedForWrite));
    }

    [Fact]
    public void CloseNamesTheChannel_AndUnlistenOnlyEndsTheTransfer()
    {
        var bus = new PetIeeeBus();
        var device = new FakeDevice(8);
        bus.AttachDevice(device);

        Listen(bus, deviceAddress: 8);
        SendByte(bus, 0xE2);
        Assert.Equal((byte)2, Assert.Single(device.ClosedFiles));
        Assert.Equal(0, device.EndedTransfers);

        Listen(bus, deviceAddress: 8);
        SendByte(bus, 0x62);
        SendByte(bus, 0x3F);
        Assert.Equal(1, device.EndedTransfers);
        Assert.Single(device.ClosedFiles);
    }

    [Fact]
    public void Data_ShouldReachListeningDevice()
    {
        var bus = new PetIeeeBus();
        var device = new FakeDevice(8);
        bus.AttachDevice(device);

        Listen(bus, deviceAddress: 8);
        SendByte(bus, 0xF0);
        bus.SetAtn(false);

        SendByte(bus, 0x41);
        SendByte(bus, 0x42);

        Assert.Equal(new byte[] { 0x41, 0x42 }, device.Received);
    }

    [Fact]
    public void Talking_ShouldFeedBytesFromDeviceWithEoi()
    {
        var bus = new PetIeeeBus();
        var device = new FakeDevice(8);
        device.Output.AddRange([0x01, 0x02]);
        bus.AttachDevice(device);

        Talk(bus, deviceAddress: 8);
        SendByte(bus, 0x60); // SA = 0
        Assert.Equal((byte)0, Assert.Single(device.OpenedForRead));
        // KERNAL (ACPTR $F1C0): CA2 niskie => NDAC zajęte, potem zwolnienie ATN i NRFD.
        bus.SetControllerNdac(true);
        bus.SetAtn(false);

        // KERNAL zwalnia NRFD, żeby odebrać bajt: urządzenie wystawia dane i DAV.
        bus.SetControllerNrfd(false);
        bus.Dav.Should().BeTrue();
        bus.ReadData().Should().Be((byte)0xFE, "magistrala jest aktywna nisko");
        bus.Eoi.Should().BeFalse();

        // KERNAL zajmuje NRFD (odbiór w toku) i zwalnia NDAC (bajt przyjęty); DAV musi zgasnąć przed następnym bajtem.
        bus.SetControllerNrfd(true);
        bus.SetControllerNdac(false);
        bus.Dav.Should().BeFalse("po potwierdzeniu odbioru urządzenie zwalnia DAV");
        bus.SetControllerNdac(true);

        bus.SetControllerNrfd(false);
        bus.ReadData().Should().Be((byte)0xFD);
        bus.Eoi.Should().BeTrue("ostatni bajt pliku podnosi EOI");
    }

    [Fact]
    public void InterruptedTalk_ShouldPreserveUnacknowledgedByteAcrossSecondaryAddressSwitch()
    {
        var bus = new PetIeeeBus();
        var device = new FakeDevice(8);
        device.ChannelOutput[0] = [0xA1, 0xA2];
        device.ChannelOutput[15] = [0x53];
        bus.AttachDevice(device);

        Talk(bus, deviceAddress: 8);
        SendByte(bus, 0x60);
        bus.SetControllerNdac(true);
        bus.SetAtn(false);
        bus.SetControllerNrfd(false);
        bus.ReadData().Should().Be(0x5E);

        bus.SetAtn(true);
        SendByte(bus, 0x6F);
        bus.SetAtn(false);
        bus.ReadData().Should().Be(0xAC, "the status channel is read while the file byte remains pending");
        bus.SetControllerNrfd(true);
        bus.SetControllerNdac(false);
        bus.SetControllerNdac(true);

        bus.SetAtn(true);
        SendByte(bus, 0x60);
        bus.SetAtn(false);
        bus.SetControllerNrfd(false);
        bus.ReadData().Should().Be(0x5E, "an unacknowledged file byte must be re-presented on its original channel");
    }

    [Fact]
    public void ReadViaPortB_ShouldExposeActiveLowLines()
    {
        var bus = new PetIeeeBus();
        var device = new FakeDevice(8);
        bus.AttachDevice(device);

        // ATN zajęte: NDAC zajęte (urządzenie obecne), DAV i NRFD zwolnione.
        bus.SetAtn(true);

        bus.ReadViaPortB().Should().Be(0xFE, "bit0 = NDAC zajęte, bit7 = DAV zwolnione, bit6 = NRFD zwolnione");
    }

    private static void Listen(PetIeeeBus bus, int deviceAddress)
    {
        bus.SetAtn(true);
        SendByte(bus, (byte)(0x20 | deviceAddress));
    }

    private static void Talk(PetIeeeBus bus, int deviceAddress)
    {
        bus.SetAtn(true);
        SendByte(bus, (byte)(0x40 | deviceAddress));
    }

    /// <summary>Bajt z PET-a: KERNAL neguje wartość przed zapisem do PIA2 (CIOUT: <c>EOR #$FF</c>).</summary>
    private static void SendByte(PetIeeeBus bus, byte value)
    {
        bus.WriteData((byte)~value);
        bus.SetControllerDav(true);
        bus.SetControllerDav(false);
    }

    private sealed class FakeDevice(int address) : IIeeeDevice
    {
        public List<byte> Output { get; } = [];

        public Dictionary<byte, List<byte>> ChannelOutput { get; } = [];

        public List<byte> Received { get; } = [];

        public List<byte> OpenedForWrite { get; } = [];

        public List<byte> OpenedForRead { get; } = [];

        private readonly Dictionary<byte, int> _positions = [];
        private byte _readSecondaryAddress;

        private List<byte> ActiveOutput => ChannelOutput.GetValueOrDefault(_readSecondaryAddress) ?? Output;

        private int Position => _positions.GetValueOrDefault(_readSecondaryAddress);

        public int PrimaryAddress => address;

        public bool DataAvailable => Position < ActiveOutput.Count;

        public bool Eoi => Position >= ActiveOutput.Count && ActiveOutput.Count > 0;

        public List<byte> ClosedFiles { get; } = [];

        public int EndedTransfers { get; private set; }

        public void OpenName(byte channel)
        {
            OpenedForWrite.Add(channel);
            SelectChannel(channel);
        }

        public void SelectChannel(byte channel)
        {
            OpenedForRead.Add(channel);
            _readSecondaryAddress = channel;
        }

        public void EndTransfer() => EndedTransfers++;

        public void CloseFile(byte channel) => ClosedFiles.Add(channel);

        public void ResetChannels()
        {
        }

        public void Write(byte data) => Received.Add(data);

        public bool TryRead(out byte data)
        {
            var output = ActiveOutput;
            var position = Position;
            if (position >= output.Count)
            {
                data = 0;
                return false;
            }

            data = output[position];
            _positions[_readSecondaryAddress] = position + 1;
            return true;
        }
    }
}
