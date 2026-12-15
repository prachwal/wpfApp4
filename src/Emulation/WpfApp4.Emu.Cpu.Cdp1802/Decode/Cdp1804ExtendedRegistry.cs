namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Frozen extension table shared by CDP1804AC, CDP1805AC and CDP1806AC.</summary>
/// <remarks>
/// The table resolves the 32 extension mnemonics from the P4-01 matrix. The same
/// instruction encodings are shared by the three AC models; hardware differences
/// such as timer, internal RAM and ME/VDD remain model-specific.
/// </remarks>
public static class Cdp1804ExtendedRegistry
{
    /// <summary>Creates the frozen extension registry for the AC variants.</summary>
    /// <returns>The extension registry indexed by the byte following 0x68.</returns>
    public static ExtendedOpcodeRegistry Create() => ExtendedOpcodeRegistryBuilder.Empty()
        .Register(0x00, Handlers.ExtendedCounterHandlers.Stpc)
        .Register(0x01, Handlers.ExtendedCounterHandlers.Dtc)
        .Register(0x02, Handlers.ExtendedCounterHandlers.Spm2)
        .Register(0x03, Handlers.ExtendedCounterHandlers.Scm2)
        .Register(0x04, Handlers.ExtendedCounterHandlers.Spm1)
        .Register(0x05, Handlers.ExtendedCounterHandlers.Scm1)
        .Register(0x06, Handlers.ExtendedCounterHandlers.Ldc)
        .Register(0x07, Handlers.ExtendedCounterHandlers.Stm)
        .Register(0x08, Handlers.ExtendedCounterHandlers.Gec)
        .Register(0x09, Handlers.ExtendedCounterHandlers.Etq)
        .Register(0x0A, Handlers.ExtendedCounterHandlers.Xie)
        .Register(0x0B, Handlers.ExtendedCounterHandlers.Xid)
        .Register(0x0C, Handlers.ExtendedCounterHandlers.Cie)
        .Register(0x0D, Handlers.ExtendedCounterHandlers.Cid)
        .RegisterGroup(0x2, _ => Handlers.ExtendedRegisterHandlers.Dbnz)
        .Register(0x3E, Handlers.ExtendedInterruptHandlers.Bci)
        .Register(0x3F, Handlers.ExtendedInterruptHandlers.Bxi)
        .RegisterGroup(0x6, _ => Handlers.ExtendedRegisterHandlers.Rlxa)
        .Register(0x74, Handlers.ExtendedDecimalHandlers.Dadc)
        .Register(0x76, Handlers.ExtendedRegisterHandlers.Dsav)
        .Register(0x77, Handlers.ExtendedDecimalHandlers.Dsmb)
        .Register(0x7C, Handlers.ExtendedDecimalHandlers.Daci)
        .Register(0x7F, Handlers.ExtendedDecimalHandlers.Dsbi)
        .RegisterGroup(0x8, _ => Handlers.ExtendedSubroutineHandlers.Scal)
        .RegisterGroup(0x9, _ => Handlers.ExtendedSubroutineHandlers.Sret)
        .RegisterGroup(0xA, _ => Handlers.ExtendedRegisterHandlers.Rsxd)
        .RegisterGroup(0xB, _ => Handlers.ExtendedRegisterHandlers.Rnx)
        .RegisterGroup(0xC, _ => Handlers.ExtendedRegisterHandlers.Rldi)
        .Register(0xF4, Handlers.ExtendedDecimalHandlers.Dadd)
        .Register(0xF7, Handlers.ExtendedDecimalHandlers.Dsm)
        .Register(0xFC, Handlers.ExtendedDecimalHandlers.Dadi)
        .Register(0xFF, Handlers.ExtendedDecimalHandlers.Dsmi)
        .Finish();

    /// <summary>Creates the full primary and extension table for the AC variants.</summary>
    /// <returns>The complete variant registry.</returns>
    public static OpcodeRegistry CreateFull() => OpcodeRegistryBuilder.Inherit(Cdp1802Registry.Create())
        .UseExtendedRegistry(Create())
        .Finish();
}
