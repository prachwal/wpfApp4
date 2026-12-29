using System.IO;
using WpfApp4.Emu.Abstractions;
using WpfApp4.Emu.Abstractions.Debugging;
using WpfApp4.Emu.Cpu.M68000;
using WpfApp4.Emu.Cpu.M68020;

namespace WpfApp4.Emu.Cpu.M68030;

/// <summary>
/// Instruction-level Motorola MC68030 / MC68EC030 core extending <see cref="Cpu68020"/>.
/// Supports full 32-bit addressing, 68030 CACR (I-cache/D-cache/burst/WA), optional PMMU (MC68030),
/// and optional cpID=1 FPU hook (68881/68882).
/// </summary>
public partial class Cpu68030 : Cpu68020
{
    public const uint CacrInstructionBurst = 0x0010u;
    public const uint CacrDataEnable = 0x0100u;
    public const uint CacrDataFreeze = 0x0200u;
    public const uint CacrDataClearEntry = 0x0400u;
    public const uint CacrDataClearCache = 0x0800u;
    public const uint CacrDataBurst = 0x1000u;
    public const uint CacrWriteAllocate = 0x2000u;

    public const uint CacrLatchMask68030 =
        CacrEnable | CacrFreeze | CacrInstructionBurst |
        CacrDataEnable | CacrDataFreeze | CacrDataBurst | CacrWriteAllocate; // 0x3313

    private readonly M68030Pmmu? _pmmu;
    private IM68kFpu? _fpu;

    public Cpu68030(IBus bus, M68kCpuModel model = M68kCpuModel.Mc68030, IM68kFpu? fpu = null)
        : base(bus, ValidateModel(model))
    {
        _pmmu = model == M68kCpuModel.Mc68030 ? new M68030Pmmu() : null;
        _fpu = fpu;
        MmuEnabled = false;
    }

    private static M68kCpuModel ValidateModel(M68kCpuModel model) =>
        model is M68kCpuModel.Mc68ec030 or M68kCpuModel.Mc68030
            ? model
            : throw new ArgumentOutOfRangeException(nameof(model), model, "Cpu68030 supports only Mc68ec030 and Mc68030.");

    public M68030Pmmu? Pmmu => _pmmu;
    public IM68kFpu? Fpu { get => _fpu; set => _fpu = value; }
    public bool HasPmmu => _pmmu is not null;

    protected override uint CacrReadMask => CacrLatchMask68030;

    protected override void WriteCacr(uint value)
    {
        if ((value & CacrClearCache) != 0)
        {
            InvalidateInstructionCache();
        }
        else if ((value & CacrClearEntry) != 0 && _icacheTags is not null)
        {
            _icacheTags[(int)((_caar >> 2) & 0x3Fu)] = ICacheInvalid;
        }
        // D-cache is approximated (coherent with DMA); strobes clear/read as 0.
        _cacr = value & CacrLatchMask68030;
    }

    protected override uint TranslateAddress(uint logicalAddress, M68kFunctionCode functionCode, bool isWrite, out bool fault)
    {
        if (_pmmu is null || !_pmmu.Enabled)
        {
            fault = false;
            return logicalAddress;
        }

        // Suspend MMU while walking page tables so descriptor fetches use physical addresses.
        MmuEnabled = false;
        try
        {
            return _pmmu.Translate(
                logicalAddress,
                functionCode,
                isWrite,
                addr => ReadLong(addr, M68kFunctionCode.SupervisorData),
                (addr, val) => WriteLong(addr, val, M68kFunctionCode.SupervisorData),
                out fault);
        }
        finally
        {
            MmuEnabled = _pmmu.Enabled;
        }
    }

    private void SyncMmuEnabled() => MmuEnabled = _pmmu is { Enabled: true };

    protected override bool TryExecuteExtended(ushort opcode, out int cycles)
    {
        if ((opcode & 0xF000) == 0xF000)
        {
            var cpId = (opcode >> 9) & 7;
            if (cpId == 0 && _pmmu is not null)
                return TryExecutePmmu(opcode, out cycles);
            if (cpId == 1 && _fpu is not null)
                return _fpu.TryExecute(this, opcode, out cycles);
            cycles = 0;
            return false; // Falls through to Line-F (vector 11)
        }
        return base.TryExecuteExtended(opcode, out cycles);
    }

    public override long GetRegister(string name)
    {
        if (_pmmu is not null)
        {
            switch (name.ToUpperInvariant())
            {
                case "TC": return _pmmu.Tc;
                case "SRP": return (long)_pmmu.Srp;
                case "CRP": return (long)_pmmu.Crp;
                case "TT0": return _pmmu.Tt0;
                case "TT1": return _pmmu.Tt1;
                case "MMUSR": return _pmmu.Mmusr;
            }
        }
        return base.GetRegister(name);
    }

    public override void SetRegister(string name, long value)
    {
        if (_pmmu is not null)
        {
            switch (name.ToUpperInvariant())
            {
                case "TC": _pmmu.Tc = (uint)value; _pmmu.FlushAll(); SyncMmuEnabled(); return;
                case "SRP": _pmmu.Srp = (ulong)value; _pmmu.FlushAll(); return;
                case "CRP": _pmmu.Crp = (ulong)value; _pmmu.FlushAll(); return;
                case "TT0": _pmmu.Tt0 = (uint)value; _pmmu.FlushAll(); return;
                case "TT1": _pmmu.Tt1 = (uint)value; _pmmu.FlushAll(); return;
                case "MMUSR": _pmmu.Mmusr = (ushort)value; return;
            }
        }
        base.SetRegister(name, value);
    }

    protected override void UpdateExtraRegisters(RegisterValue[] registers)
    {
        if (_pmmu is null) return;
        registers[26] = registers[26] with { Value = _pmmu.Tc };
        registers[27] = registers[27] with { Value = (long)_pmmu.Srp };
        registers[28] = registers[28] with { Value = (long)_pmmu.Crp };
        registers[29] = registers[29] with { Value = _pmmu.Tt0 };
        registers[30] = registers[30] with { Value = _pmmu.Tt1 };
        registers[31] = registers[31] with { Value = _pmmu.Mmusr };
    }

    protected override void WriteExtraState(BinaryWriter writer)
    {
        if (_pmmu is null) return;
        writer.Write(_pmmu.Tc);
        writer.Write(_pmmu.Srp);
        writer.Write(_pmmu.Crp);
        writer.Write(_pmmu.Tt0);
        writer.Write(_pmmu.Tt1);
        writer.Write(_pmmu.Mmusr);
    }

    protected override void ReadExtraState(BinaryReader reader, Stream stream)
    {
        if (_pmmu is null || stream.Position >= stream.Length) return;
        _pmmu.Tc = reader.ReadUInt32();
        _pmmu.Srp = reader.ReadUInt64();
        _pmmu.Crp = reader.ReadUInt64();
        _pmmu.Tt0 = reader.ReadUInt32();
        _pmmu.Tt1 = reader.ReadUInt32();
        _pmmu.Mmusr = reader.ReadUInt16();
        _pmmu.FlushAll();
        SyncMmuEnabled();
    }
}
