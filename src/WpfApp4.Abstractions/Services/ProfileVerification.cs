using WpfApp4.Emu.Abstractions.Configuration.Machines;

namespace WpfApp4.Services;

/// <summary>Result of checking a configuration against a local verification report.</summary>
public sealed record ProfileVerification(string State, string? ProfileId = null, string? Timing = null)
{
    public bool IsVerified => State == "verified";
}

public interface IProfileVerificationService
{
    ProfileVerification Inspect(ConfigurationCatalog catalog, MachineConfiguration configuration);
}
