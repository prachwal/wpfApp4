// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.Bcd.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
// <copyright file="Cpu6502Engine.Bcd.cs" company="6502 Emulator">
// Copyright © 2026 6502 Emulator. All rights reserved.
// Licensed under the MIT License.
// </copyright>

namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    #region BCD Arithmetic Operations

    /// <summary>
    /// ExecuteAdc with BCD (Decimal Mode)
    /// ADC = A + M + C in BCD
    /// </summary>
    /// <param name="operand">Operand from memory.</param>
    private void ExecuteAdcBcd(byte operand)
    {
        byte oldA = _a;
        bool c = (_p & FlagC) != 0;       // Carry flag

        ushort sum = (ushort)(_a + operand + (c ? 1 : 0));
        int low = (_a & 0x0F) + (operand & 0x0F) + (c ? 1 : 0);
        if (low >= 0x0A)
            low = ((low + 0x06) & 0x0F) + 0x10;
        int high = (_a & 0xF0) + (operand & 0xF0) + low;
        bool negative = (high & 0x80) != 0;
        bool overflow = ((~(oldA ^ operand) & (oldA ^ high) & 0x80) != 0);
        if (high >= 0xA0)
            high += 0x60;
        byte result = (byte)((high & 0xF0) | (low & 0x0F));
        bool carry = high > 0xFF;

        _a = result;

        // NMOS: N/V są zatrzaskiwane po korekcie dolnej cyfry, Z z wyniku binarnego.
        SetFlag(FlagN, negative);
        SetFlag(FlagV, overflow);
        SetFlag(FlagZ, (byte)sum == 0);
        SetFlag(FlagC, carry);
        if (_variant == Cpu6502Variant.Cmos65C02)
            SetNZ(_a);
    }

    /// <summary>
    /// ExecuteSbc with BCD (Decimal Mode)
    /// SBC = A - M - ~C in BCD
    /// </summary>
    /// <param name="operand">Operand from memory.</param>
    private void ExecuteSbcBcd(byte operand)
    {
        int borrow = (_p & FlagC) == 0 ? 1 : 0;
        int binary = _a - operand - borrow;
        int low = (_a & 0x0F) - (operand & 0x0F) - borrow;
        SetFlag(FlagC, binary >= 0);
        SetFlag(FlagZ, (binary & 0xFF) == 0);
        if ((low & 0x10) != 0)
        {
            low = ((low - 6) & 0x0F) | ((_a & 0xF0) - (operand & 0xF0) - 0x10);
        }
        else
        {
            low = (low & 0x0F) | ((_a & 0xF0) - (operand & 0xF0));
        }
        bool negative = (low & 0x80) != 0;
        bool overflow = (((_a ^ low) & 0x80) != 0) && (((_a ^ operand) & 0x80) != 0);
        SetFlag(FlagN, negative);
        SetFlag(FlagV, overflow);
        if ((low & 0x100) != 0)
            low -= 0x60;
        _a = (byte)low;
        if (_variant == Cpu6502Variant.Cmos65C02)
            SetNZ(_a);
    }

    #endregion
}
