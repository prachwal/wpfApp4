namespace WpfApp4.Emu.Devices.Network;

public sealed record Ne2000State(
    ushort BasePort, int Irq, byte[] MacAddress, byte[] Sram, byte[] PhysicalAddress, byte[] MulticastAddress,
    byte Command, byte PageStart, byte PageStop, byte Boundary, byte TransmitPage, byte TransmitCountLow,
    byte TransmitCountHigh, byte InterruptStatus, ushort RemoteAddress, ushort RemoteCount,
    byte ReceiveConfig, byte TransmitConfig, byte DataConfig, byte InterruptMask, byte TransmitStatus,
    byte ReceiveStatus, byte CurrentPage, byte NextPage, byte Counter2, bool IrqAsserted, Ne2000Stats Stats);
