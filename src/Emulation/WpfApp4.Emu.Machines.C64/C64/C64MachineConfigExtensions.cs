using WpfApp4.Emu.Devices.Sid;
using WpfApp4.Emu.Devices;

namespace WpfApp4.Emu.Machines.C64;

/// <summary>Opcje C64 w wyborze użytkownika (<see cref="MachineConfig.Extras"/>): model SID, drugi SID i rewizja VIC-II.</summary>
public static class C64MachineConfigExtensions
{
    private const string SidModelKey = "c64.sidModel";
    private const string SecondSidKey = "c64.secondSid";
    private const string VicRevisionKey = "c64.vicRevision";

    extension(MachineConfig config)
    {
        public SidModel? SidModel => config.Extra<SidModel>(SidModelKey);

        public ushort? SecondSidAddress => config.Extra<ushort>(SecondSidKey);

        public C64VicRevision? VicRevision => config.Extra<C64VicRevision>(VicRevisionKey);
    }

    /// <summary>Kopia z opcjami C64 (null = nieustawione).</summary>
    public static MachineConfig WithC64(this MachineConfig config, SidModel? sidModel, ushort? secondSidAddress, C64VicRevision? vicRevision) =>
        config.WithExtra(SidModelKey, sidModel).WithExtra(SecondSidKey, secondSidAddress).WithExtra(VicRevisionKey, vicRevision);
}
