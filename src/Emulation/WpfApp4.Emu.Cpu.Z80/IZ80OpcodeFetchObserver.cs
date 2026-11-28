namespace WpfApp4.Emu.Cpu.Z80;

/// <summary>
/// Sees the M1 fetch of the first opcode byte of every instruction, so that hardware which pages
/// memory on a code address (ZX Interface 1) can act like the real chip watching M1.
/// Not called for the byte after a CB/ED/DD/FD prefix, in HALT, or while an interrupt is accepted.
/// </summary>
public interface IZ80OpcodeFetchObserver
{
    /// <summary>Called before the byte at <paramref name="address"/> is read.</summary>
    void BeforeOpcodeFetch(ushort address);

    /// <summary>Called after the byte at <paramref name="address"/> has been read.</summary>
    void AfterOpcodeFetch(ushort address);
}
