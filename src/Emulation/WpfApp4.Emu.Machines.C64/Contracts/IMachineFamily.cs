using Microsoft.Extensions.DependencyInjection;

namespace WpfApp4.Emu.Machines;

/// <summary>
/// Rodzina maszyn (np. IBM PC, Commodore, retro 8-bit): zestaw definicji z opisem możliwości i rejestracją własnych usług
/// (dostawcy ROM-ów itd.). Host składa aplikację z rodzin; dodanie rodziny nie wymaga zmian w pozostałych.
/// </summary>
public interface IMachineFamily
{
    /// <summary>Stały identyfikator rodziny (np. <c>pc</c>, <c>commodore</c>).</summary>
    string Id { get; }

    string DisplayName { get; }

    /// <summary>Maszyny rodziny w kolejności prezentacji w interfejsie.</summary>
    IReadOnlyList<Definitions.IMachineDefinition> Machines { get; }

    /// <summary>Opis wyboru RAM/zegara dla każdej maszyny rodziny (klucz = klucz maszyny).</summary>
    IReadOnlyList<MachineCapabilities> Capabilities { get; }

    /// <summary>Rejestruje usługi rodziny (dostawcy ROM-ów, wybory sprzętu).</summary>
    void ConfigureServices(IServiceCollection services);
}
