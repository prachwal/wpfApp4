using System.Security.Cryptography;
using System.Text;
using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Emu.Machines.Pc.Mapping;

/// <summary>Identifies the complete built-in configuration used by a profile verification run.</summary>
public static class PcProfileFingerprint
{
    public static string Compute(MachineConfiguration configuration) =>
        Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(ConfigurationFile.Serialize(configuration))));
}
