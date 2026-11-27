using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>
/// Jedno źródło nazw procesora i koprocesora płyt IBM PC: przełączniki, kafelek „Na płycie”, podsumowanie i nagłówek konfiguratora.
/// Koprocesor 8087 towarzyszy 8088/8086 (<c>Fpu8087</c>), 80287 – 80286 (<c>Fpu80287</c>), a 80387 – 80386 (<c>Fpu80387</c>).
/// </summary>
public static class CoprocessorNaming
{
    public const string DefaultCpu = "8088";
    public const string Caption = "Koprocesor arytmetyczny";

    /// <summary>Nazwa koprocesora właściwa dla CPU.</summary>
    public static string For(string cpu) => cpu switch { "80286" => "80287", "80386" => "80387", _ => "8087" };

    /// <summary>Nazwa procesora w podsumowaniach, np. "Intel 8088".</summary>
    public static string ProcessorName(string cpu) => "Intel " + cpu;

    /// <summary>Kafelek koprocesora z nazwą właściwą dla procesora płyty; inne elementy bez zmian.</summary>
    public static ComponentDescriptor Name(ComponentDescriptor descriptor, string cpu) =>
        descriptor.Id != PcTileIds.Coprocessor ? descriptor
        : descriptor with { Code = For(cpu), Caption = Caption, Description = $"{Caption} Intel {For(cpu)}" };
}
