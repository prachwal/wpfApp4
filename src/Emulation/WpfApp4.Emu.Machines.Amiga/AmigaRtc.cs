namespace WpfApp4.Emu.Machines.Amiga;

public sealed record AmigaRtcSnapshot(byte[] Registers);

/// <summary>
/// OKI MSM6242B 4-bit BCD real-time clock on the A501 512 KiB expansion at $DC0000-$DCFFFF.
/// Odd byte offsets select registers 0..15 via (offset >> 2) &amp; 0x0F:
/// S1, S10, MI1, MI10, H1, H10, D1, D10, MO1, MO10, Y1, Y10, W, CD, CE, CF.
/// </summary>
public sealed class AmigaRtc
{
    public const int RegisterCount = 16;
    private readonly byte[] _registers = new byte[RegisterCount];

    public AmigaRtc() : this(DateTime.Now) { }

    public AmigaRtc(DateTime initialTime) => SetTime(initialTime);

    public void SetTime(DateTime time)
    {
        int year = time.Year % 100;
        _registers[0] = (byte)(time.Second % 10);
        _registers[1] = (byte)(time.Second / 10);
        _registers[2] = (byte)(time.Minute % 10);
        _registers[3] = (byte)(time.Minute / 10);
        _registers[4] = (byte)(time.Hour % 10);
        _registers[5] = (byte)(time.Hour / 10);
        _registers[6] = (byte)(time.Day % 10);
        _registers[7] = (byte)(time.Day / 10);
        _registers[8] = (byte)(time.Month % 10);
        _registers[9] = (byte)(time.Month / 10);
        _registers[10] = (byte)(year % 10);
        _registers[11] = (byte)(year / 10);
        _registers[12] = (byte)time.DayOfWeek;
        _registers[13] = 0x00; // CD: HOLD=0, BUSY=0, IRQ=0, 30S_ADJ=0
        _registers[14] = 0x00; // CE: MASK=0, ITRPT=0, T1=0, T0=0
        _registers[15] = 0x04; // CF: TEST=0, 24/12=1 (24-hour mode), STOP=0, REST=0
    }

    public byte ReadRegister(int index)
    {
        int reg = index & 0x0F;
        byte value = (byte)(_registers[reg] & 0x0F);
        // CD bit 1 (BUSY) is read-only 0 when not carrying.
        return reg == 13 ? (byte)(value & 0x0D) : value;
    }

    public void WriteRegister(int index, byte value)
    {
        int reg = index & 0x0F;
        byte nibble = (byte)(value & 0x0F);
        // CD bit 1 (BUSY) is read-only.
        _registers[reg] = reg == 13 ? (byte)(nibble & 0x0D) : nibble;
    }

    public AmigaRtcSnapshot Capture() => new((byte[])_registers.Clone());

    public void Restore(AmigaRtcSnapshot? snapshot)
    {
        if (snapshot is null) return;
        if (snapshot.Registers.Length != RegisterCount)
            throw new ArgumentException("Invalid Amiga RTC snapshot.", nameof(snapshot));
        for (int i = 0; i < RegisterCount; i++)
            _registers[i] = (byte)(snapshot.Registers[i] & 0x0F);
    }
}
