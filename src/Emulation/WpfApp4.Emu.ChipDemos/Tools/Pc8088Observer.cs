namespace WpfApp4.Emu.ChipDemos.Tools;

/// <summary>
/// Zapis tego, co CPU zrobił na <see cref="Pc8088Rig"/>: cykle INTA (wektor), EOI (port 20h i A0h z ISR po zapisie) i IRET.
/// Używany w sprawdzeniach dem; nie zmienia stanu rigu.
/// </summary>
public sealed class Pc8088Observer
{
    public Pc8088Observer(Pc8088Rig rig)
    {
        Rig = rig;
        rig.InterruptAcknowledged += vector =>
        {
            Vectors.Add(vector);
            Acks.Add((vector, rig.Pic.InServiceRegister));
            Log.Add($"INTA {vector:X2}");
        };
        rig.PortWritten += (port, value) =>
        {
            if (!IsEoi(value) || port is not (0x20 or 0xA0)) return;
            var isrAfter = port == 0x20 || rig.Slave is null ? rig.Pic.InServiceRegister : rig.Slave.InServiceRegister;
            Eois.Add((port, value, isrAfter));
            Log.Add(port == 0x20 ? $"EOI {value:X2}" : $"EOI S{value:X2}");
        };
        rig.Iret += () => Log.Add("IRET");
    }

    public Pc8088Rig Rig { get; }
    public List<byte> Vectors { get; } = [];
    public List<(byte Vector, byte IsrAfter)> Acks { get; } = [];
    /// <summary>EOI: port (20h master, A0h slave), wartość OCW2 i ISR tego układu po zapisie.</summary>
    public List<(ushort Port, byte Value, byte IsrAfter)> Eois { get; } = [];
    /// <summary>Kolejność zdarzeń: "INTA 08", "EOI 20", "EOI S20" (slave), "IRET".</summary>
    public List<string> Log { get; } = [];

    /// <summary>OCW2 z bitem EOI (non-specific 20h albo specific 60h–67h).</summary>
    public static bool IsEoi(byte value) => (value & 0x38) == 0x20;
}
