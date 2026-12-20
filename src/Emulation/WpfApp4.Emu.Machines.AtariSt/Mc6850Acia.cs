namespace WpfApp4.Emu.Machines.AtariSt;

/// <summary>Atari ST compatibility name for the shared MC6850 model.</summary>
public sealed class Mc6850Acia(int receiveCapacity = 128, byte defaultReceiveData = 0, Action<byte>? onTransmit = null, Action? onStateChanged = null)
    : WpfApp4.Emu.Devices.Motorola.Mc6850Acia(receiveCapacity, defaultReceiveData, onTransmit, onStateChanged);
