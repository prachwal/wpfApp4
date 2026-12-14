using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Cpu.I8086.Fpu;

/// <summary>
/// Intel 80287 – koprocesor arytmetyczny do 80286 (płyta IBM PC/AT). Rdzeń numeryczny i dekodowanie to
/// <see cref="Fpu8087"/>; różnice:
/// <list type="bullet">
/// <item><description>FSETPM (DB E4) przełącza format środowiska na chroniony: słowa selektor+offset zamiast
/// adresów 20-bitowych i bez kodu rozkazu (14 bajtów, jak FSTENV/FSAVE w 287).</description></item>
/// <item><description>FENI/FDISI (DB E0/E1) są NOP-ami – tak jak w 8087 w tej emulacji.</description></item>
/// <item><description>Brak instrukcji 387 (FPREM1, FSIN, FCOS…) – nieznane kody zachowują się jak w 8087.</description></item>
/// </list>
/// Czasy rozkazów to <see cref="Fpu8087Timing"/>: karta katalogowa 287 podaje te same wartości co 8087 (ten sam rdzeń wykonawczy).
/// </summary>
public sealed class Fpu80287(Fpu8087State state, IBus bus, ICoprocessorHost host) : Fpu8087(state, bus, host)
{
    private bool _protectedEnvironment;

    /// <inheritdoc/>
    protected override bool ProtectedEnvironment => _protectedEnvironment;

    /// <inheritdoc/>
    protected override void SetProtectedEnvironment() => _protectedEnvironment = true;

    public Fpu80287Snapshot Capture80287Snapshot() => new(CaptureSnapshot(), _protectedEnvironment);

    public static void Validate80287Snapshot(Fpu80287Snapshot snapshot)
    {
        ArgumentNullException.ThrowIfNull(snapshot);
        if (snapshot.Core is null) throw new InvalidDataException("Stan 80287 nie zawiera stanu rdzenia 8087.");
        ValidateSnapshot(snapshot.Core);
    }

    public void Restore80287Snapshot(Fpu80287Snapshot snapshot)
    {
        Validate80287Snapshot(snapshot);
        RestoreSnapshot(snapshot.Core);
        _protectedEnvironment = snapshot.ProtectedEnvironment;
    }

    /// <summary>RESET układu (port F1h na AT): stan jak po FINIT, tryb środowiska wraca do rzeczywistego.</summary>
    public override void Reset()
    {
        base.Reset();
        _protectedEnvironment = false;
    }
}
