using WpfApp4.Emu.Abstractions;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Port użytkownika C64 z impulsem /PC układu CIA2.</summary>
public interface IC64UserPort : IUserPort
{
    /// <summary>Dostęp procesora do rejestru portu B wygenerował impuls /PC.</summary>
    event Action? PcPulsed;
}
