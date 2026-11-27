// Pochodzi z: E:\emulators\test-vibe-app-06\Emulator\Emulator.CPU6502\Cpu6502.AddressingHelpers.cs
// Port z projektu właściciela; adapter do kontraktów WpfApp.Emu dodany osobno.
// <copyright file="Cpu6502Engine.AddressingHelpers.cs" company="6502 Emulator">
// Copyright © 2026 6502 Emulator. All rights reserved.
// Licensed under the MIT License.
// </copyright>

namespace WpfApp4.Emu.Cpu.Mos6502;

/// <summary>
/// Reprezentacja procesora MOS 6502.
/// </summary>
public partial class Cpu6502Engine
{
    #region Helper methods for addressing modes (return tuples)

    /// <summary>
    /// Immediate addressing helper - returns (address, value, pageCrossed)
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) Imm()
    {
        _pageCrossed = false;
        ushort addr = AddrImmediate();
        byte val = _memory.Read(addr);
        return (addr, val, false);
    }

    /// <summary>
    /// Zero Page addressing helper
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) Zp()
    {
        _pageCrossed = false;
        ushort addr = AddrZp();
        byte val = _memory.Read(addr);
        return (addr, val, false);
    }

    /// <summary>
    /// Zero Page,X addressing helper
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) ZpX()
    {
        _pageCrossed = false;
        ushort addr = AddrZpX();
        byte val = _memory.Read(addr);
        return (addr, val, false);
    }

    /// <summary>
    /// Zero Page,Y addressing helper
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) ZpY()
    {
        _pageCrossed = false;
        ushort addr = AddrZpY();
        byte val = _memory.Read(addr);
        return (addr, val, false);
    }

    /// <summary>
    /// Absolute addressing helper
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) Abs()
    {
        _pageCrossed = false;
        ushort addr = AddrAbs();
        byte val = _memory.Read(addr);
        return (addr, val, false);
    }

    /// <summary>
    /// Absolute,X addressing helper - may cross page boundary
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) AbsX()
    {
        bool pageCrossed;
        ushort addr = AddrAbsX(out pageCrossed);
        _pageCrossed = pageCrossed;
        byte val = _memory.Read(addr);
        return (addr, val, pageCrossed);
    }

    /// <summary>
    /// Absolute,Y addressing helper - may cross page boundary
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) AbsY()
    {
        bool pageCrossed;
        ushort addr = AddrAbsY(out pageCrossed);
        _pageCrossed = pageCrossed;
        byte val = _memory.Read(addr);
        return (addr, val, pageCrossed);
    }

    /// <summary>
    /// Indirect,X addressing helper
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) IndX()
    {
        _pageCrossed = false;
        ushort addr = AddrIndX();
        byte val = _memory.Read(addr);
        return (addr, val, false);
    }

    /// <summary>
    /// Indirect,Y addressing helper - may cross page boundary
    /// </summary>
    /// <returns>Tuple with address, value, and pageCrossed flag</returns>
    private (ushort, byte, bool) IndY()
    {
        bool pageCrossed;
        ushort addr = AddrIndY(out pageCrossed);
        _pageCrossed = pageCrossed;
        byte val = _memory.Read(addr);
        return (addr, val, pageCrossed);
    }

    #endregion
}
