using WpfApp4.Emu.Runtime;
using WpfApp4.Emu.Runtime.Profiles;

namespace WpfApp4.Emu.Machines.Definitions;

/// <summary>Maszyna w całości opisana profilem JSON (regiony, urządzenia, porty): TRS-80, konsola 6502 i każdy dodatkowy profil.</summary>
public class ProfileMachineDefinition(string key, string displayName) : MachineDefinition(key, displayName)
{
    protected override BuiltMachine Build(MachineContext context, MachineProfile profile) =>
        context.Get<MachineBuilder>().Build(profile);
}
