namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Arithmetic, logic and shift services used by ALU opcode handlers.</summary>
public sealed class AluComponent : ICpuComponent
{
    private CpuHost? attachedHost;

    /// <summary>Gets the attached host, if any.</summary>
    public CpuHost? Host => attachedHost;

    /// <summary>Attaches the component to its owning CPU host.</summary>
    /// <param name="host">The host that provides processor services.</param>
    public void Attach(CpuHost host)
    {
        if (attachedHost is not null)
        {
            throw new InvalidOperationException("The component is already attached to a host.");
        }

        attachedHost = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>Resets component-local state.</summary>
    public void Reset()
    {
    }

    /// <summary>Performs no work: ALU services are driven by handlers.</summary>
    /// <param name="state">The processor state.</param>
    /// <param name="context">The current cycle context.</param>
    public void ExecuteCycle(ref CpuState state, in CycleContext context)
    {
    }

    /// <summary>Handles a processor signal.</summary>
    /// <param name="signal">The delivered signal.</param>
    public void OnSignal(CpuSignal signal)
    {
    }

    /// <summary>Adds two bytes with an optional carry input.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <param name="carryIn">Whether the incoming data flag is set.</param>
    /// <param name="carry">The resulting data flag; true means a carry out.</param>
    /// <returns>The low byte of the sum.</returns>
    public byte Add(byte left, byte right, bool carryIn, out bool carry)
    {
        RequireHost();
        var sum = left + right + (carryIn ? 1 : 0);
        carry = sum > byte.MaxValue;
        return (byte)sum;
    }

    /// <summary>Subtracts with an optional borrow input.</summary>
    /// <param name="minuend">The value being subtracted from.</param>
    /// <param name="subtrahend">The value to subtract.</param>
    /// <param name="borrowIn">Whether an external borrow is applied.</param>
    /// <param name="noBorrow">The resulting data flag; true means no borrow.</param>
    /// <returns>The low byte of the difference.</returns>
    public byte Subtract(byte minuend, byte subtrahend, bool borrowIn, out bool noBorrow)
    {
        RequireHost();
        var difference = minuend - subtrahend - (borrowIn ? 1 : 0);
        noBorrow = difference >= 0;
        return (byte)difference;
    }

    /// <summary>Computes the bitwise OR.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The bitwise OR.</returns>
    public byte Or(byte left, byte right)
    {
        RequireHost();
        return (byte)(left | right);
    }

    /// <summary>Computes the bitwise AND.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The bitwise AND.</returns>
    public byte And(byte left, byte right)
    {
        RequireHost();
        return (byte)(left & right);
    }

    /// <summary>Computes the bitwise XOR.</summary>
    /// <param name="left">The first operand.</param>
    /// <param name="right">The second operand.</param>
    /// <returns>The bitwise XOR.</returns>
    public byte Xor(byte left, byte right)
    {
        RequireHost();
        return (byte)(left ^ right);
    }

    /// <summary>Shifts right, optionally feeding the incoming data flag into bit 7.</summary>
    /// <param name="value">The value to shift.</param>
    /// <param name="carryIn">Whether the incoming data flag is set.</param>
    /// <param name="carry">The bit shifted out; true means bit 0 was set.</param>
    /// <returns>The shifted value.</returns>
    public byte ShiftRight(byte value, bool carryIn, out bool carry)
    {
        RequireHost();
        carry = (value & 0x01) != 0;
        return (byte)((value >> 1) | (carryIn ? 0x80 : 0x00));
    }

    /// <summary>Shifts left, optionally feeding the incoming data flag into bit 0.</summary>
    /// <param name="value">The value to shift.</param>
    /// <param name="carryIn">Whether the incoming data flag is set.</param>
    /// <param name="carry">The bit shifted out; true means bit 7 was set.</param>
    /// <returns>The shifted value.</returns>
    public byte ShiftLeft(byte value, bool carryIn, out bool carry)
    {
        RequireHost();
        carry = (value & 0x80) != 0;
        return (byte)((value << 1) | (carryIn ? 0x01 : 0x00));
    }

    private CpuHost RequireHost() =>
        attachedHost ?? throw new InvalidOperationException("The component is not attached to a host.");
}
