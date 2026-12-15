using WpfApp4.Emu.Abstractions.Serial;

namespace WpfApp4.Emu.Devices.Pc;

/// <summary>Stan UART wraz z znakami w drodze i kolejką odbiorczą.</summary>
public sealed record Uart8250State(ushort BasePort, long ClockHz, SerialLineSettings FarSettings, bool HonorRts, bool WirePlug,
    byte Ier, byte Lcr, byte Mcr, byte Scratch, byte Rbr, byte Thr, byte Shift, byte Dll, byte Dlm, byte Lsr,
    byte ModemLines, byte ModemDelta, bool DataReady, bool ThrFull, bool Transmitting, bool Receiving,
    bool ThrePending, bool LastInterrupt, long TransmitCycles, long ReceiveCycles, byte Arriving,
    SerialLineSettings TransmitOwn, SerialLineSettings ReceiveOwn, byte[] Incoming);
