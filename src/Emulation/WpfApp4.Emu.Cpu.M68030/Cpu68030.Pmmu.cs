using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Cpu.M68000;

namespace WpfApp4.Emu.Cpu.M68030;

public partial class Cpu68030
{
    /// <summary>
    /// Decodes MC68030 PMMU cpID=0 instructions (PMOVE, PMOVEFD, PFLUSH, PFLUSHA, PTEST, PLOAD).
    /// Unsupported 68851 instructions (PBcc, PScc, PDBcc, PTRAPcc, PSAVE, PRESTORE) return false to raise Line-F (vector 11).
    /// </summary>
    private bool TryExecutePmmu(ushort opcode, out int cycles)
    {
        // Only cpGEN ($F000–$F03F) is implemented on MC68030; PBcc/PScc/PSAVE/PRESTORE raise Line-F.
        if ((opcode & 0xFFC0) != 0xF000)
        {
            cycles = 0;
            return false;
        }

        if ((_sr & SupervisorBit) == 0)
        {
            RaiseException(8); // Privilege violation
            cycles = 34;
            return true;
        }

        var ext = FetchExtensionWord();
        var mode = (opcode >> 3) & 7;
        var reg = opcode & 7;
        var top3 = (ext >> 13) & 7;

        switch (top3)
        {
            case 0: // TT0 / TT1 PMOVE (0000 100x ... or 0000 110x ...)
                return ExecutePmoveTt(ext, mode, reg, out cycles);
            case 1: // PFLUSH / PFLUSHA / PLOAD (0010 ...)
                return ExecutePflushOrPload(ext, mode, reg, out cycles);
            case 2: // PMOVE TC / SRP / CRP (0100 ...)
                return ExecutePmoveCore(ext, mode, reg, out cycles);
            case 3: // PMOVE MMUSR (0110 ...)
                return ExecutePmoveMmusr(ext, mode, reg, out cycles);
            case 4: // PTEST (100x ...)
                return ExecutePtest(ext, mode, reg, out cycles);
            default:
                RaiseException(11); // Line-F
                cycles = 34;
                return true;
        }
    }

    private bool ExecutePmoveCore(ushort ext, int mode, int reg, out int cycles)
    {
        var pReg = (ext >> 10) & 7;
        var toMemory = (ext & 0x0200) != 0;
        var flushDisable = (ext & 0x0100) != 0;
        var ea = DecodeEffectiveAddress(mode, reg, 4, addressOnly: true);

        switch (pReg)
        {
            case 0: // TC (32-bit)
                if (toMemory) WriteLong(ea, _pmmu!.Tc);
                else
                {
                    _pmmu!.Tc = ReadLong(ea);
                    if (!flushDisable) _pmmu.FlushAll();
                    SyncMmuEnabled();
                }
                cycles = 24;
                return true;
            case 2: // SRP (64-bit)
                if (toMemory)
                {
                    WriteLong(ea, (uint)(_pmmu!.Srp >> 32));
                    WriteLong(ea + 4, (uint)_pmmu.Srp);
                }
                else
                {
                    var hi = ReadLong(ea);
                    var lo = ReadLong(ea + 4);
                    _pmmu!.Srp = ((ulong)hi << 32) | lo;
                    if (!flushDisable) _pmmu.FlushAll();
                }
                cycles = 32;
                return true;
            case 3: // CRP (64-bit)
                if (toMemory)
                {
                    WriteLong(ea, (uint)(_pmmu!.Crp >> 32));
                    WriteLong(ea + 4, (uint)_pmmu.Crp);
                }
                else
                {
                    var hi = ReadLong(ea);
                    var lo = ReadLong(ea + 4);
                    _pmmu!.Crp = ((ulong)hi << 32) | lo;
                    if (!flushDisable) _pmmu.FlushAll();
                }
                cycles = 32;
                return true;
            default:
                RaiseException(11);
                cycles = 34;
                return true;
        }
    }

    private bool ExecutePmoveTt(ushort ext, int mode, int reg, out int cycles)
    {
        var pReg = (ext >> 10) & 7; // 2 = TT0, 3 = TT1
        var toMemory = (ext & 0x0200) != 0;
        var flushDisable = (ext & 0x0100) != 0;
        var ea = DecodeEffectiveAddress(mode, reg, 4, addressOnly: true);

        if (pReg == 2)
        {
            if (toMemory) WriteLong(ea, _pmmu!.Tt0);
            else { _pmmu!.Tt0 = ReadLong(ea); if (!flushDisable) _pmmu.FlushAll(); }
            cycles = 24;
            return true;
        }
        if (pReg == 3)
        {
            if (toMemory) WriteLong(ea, _pmmu!.Tt1);
            else { _pmmu!.Tt1 = ReadLong(ea); if (!flushDisable) _pmmu.FlushAll(); }
            cycles = 24;
            return true;
        }

        RaiseException(11);
        cycles = 34;
        return true;
    }

    private bool ExecutePmoveMmusr(ushort ext, int mode, int reg, out int cycles)
    {
        var toMemory = (ext & 0x0200) != 0;
        var ea = DecodeEffectiveAddress(mode, reg, 4, addressOnly: true);
        if (toMemory) WriteWord(ea, _pmmu!.Mmusr);
        else _pmmu!.Mmusr = ReadWord(ea);
        cycles = 16;
        return true;
    }

    private bool ExecutePflushOrPload(ushort ext, int mode, int reg, out int cycles)
    {
        var pflushMode = (ext >> 10) & 7;
        if (pflushMode == 1) // PFLUSHA
        {
            _pmmu!.FlushAll();
            cycles = 16;
            return true;
        }
        if (pflushMode is 4 or 6) // PFLUSH fc,#mask[,<ea>]
        {
            var fc = ResolvePmmuFunctionCode(ext);
            var fcMask = (byte)((ext >> 5) & 7);
            var matchEa = pflushMode == 6;
            var ea = matchEa ? DecodeEffectiveAddress(mode, reg, 4, addressOnly: true) : 0u;
            _pmmu!.Flush(ea, (byte)fc, fcMask, matchEa);
            cycles = 20;
            return true;
        }
        if (pflushMode == 0) // PLOAD
        {
            var isWrite = (ext & 0x0200) == 0;
            var fc = ResolvePmmuFunctionCode(ext);
            var ea = DecodeEffectiveAddress(mode, reg, 4, addressOnly: true);
            MmuEnabled = false;
            try
            {
                _ = _pmmu!.Translate(
                    ea,
                    fc,
                    isWrite,
                    addr => ReadLong(addr, M68kFunctionCode.SupervisorData),
                    null,
                    out _);
            }
            finally
            {
                SyncMmuEnabled();
            }
            cycles = 32;
            return true;
        }

        RaiseException(11);
        cycles = 34;
        return true;
    }

    private bool ExecutePtest(ushort ext, int mode, int reg, out int cycles)
    {
        var isRead = (ext & 0x0200) != 0;
        var hasAn = (ext & 0x0100) != 0;
        var aReg = (ext >> 5) & 7;
        var fc = ResolvePmmuFunctionCode(ext);
        var ea = DecodeEffectiveAddress(mode, reg, 4, addressOnly: true);

        MmuEnabled = false;
        uint descAddr;
        try
        {
            _ = _pmmu!.Test(
                ea,
                fc,
                !isRead,
                addr => ReadLong(addr, M68kFunctionCode.SupervisorData),
                out descAddr);
        }
        finally
        {
            SyncMmuEnabled();
        }

        if (hasAn) _dataAddress[8 + aReg] = descAddr;
        cycles = 40;
        return true;
    }

    private M68kFunctionCode ResolvePmmuFunctionCode(ushort ext)
    {
        var fcField = ext & 0x1F;
        if (fcField == 0) return (M68kFunctionCode)(_sfc & 7);
        if (fcField == 1) return (M68kFunctionCode)(_dfc & 7);
        if ((fcField & 0x18) == 0x08) return (M68kFunctionCode)(_dataAddress[fcField & 7] & 7);
        if ((fcField & 0x10) == 0x10) return (M68kFunctionCode)(fcField & 7);
        return M68kFunctionCode.SupervisorData;
    }
}
