using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>
/// Jedno źródło nazw procesora i koprocesora płyt IBM PC: przełączniki, kafelek „Na płycie”, podsumowanie i nagłówek konfiguratora.
/// Koprocesor 8087 towarzyszy 8088/8086 (<c>Fpu8087</c>), 80287 – 80286 (<c>Fpu80287</c>), 80387 – 80386 (<c>Fpu80387</c>), a 486DX ma FPU wbudowane.
/// </summary>
public static class CoprocessorNaming
{
    public const string DefaultCpu = "8088";
    public const string Caption = "Koprocesor arytmetyczny";

    /// <summary>Nazwa koprocesora właściwa dla CPU.</summary>
    public static string For(string cpu) => cpu switch
    {
        "80286" => "80287",
        "80386" => "80387",
        "80486sx" => "80487SX",
        "80486" or "80486dx" or "80486dx2" => "487 (wbudowany)",
        _ => "8087"
    };

    /// <summary>Nazwa procesora w podsumowaniach, np. "Intel 8088", "Intel 80486DX".</summary>
    public static string ProcessorName(string cpu) => cpu switch
    {
        "80486sx" => "Intel 80486SX",
        "80486dx" or "80486" => "Intel 80486DX",
        "80486dx2" => "Intel 80486DX2",
        _ => "Intel " + cpu
    };

    /// <summary>Kafelek koprocesora z nazwą właściwą dla procesora płyty; inne elementy bez zmian.</summary>
    public static ComponentDescriptor Name(ComponentDescriptor descriptor, string cpu) =>
        descriptor.Category != ComponentCategory.Coprocessor ? descriptor
        : descriptor with { Code = For(cpu), Caption = Caption, Description = $"{Caption} Intel {For(cpu)}" };
}
