using System.IO;
using WpfApp4.Modules.Msx.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Msx.Tests;

/// <summary>Needs the local MSX ROMs (with a BIOS profile, also its floppy controller) and a sample file; otherwise skipped.</summary>
public sealed class MsxSampleFactAttribute : FactAttribute
{
    public MsxSampleFactAttribute(string sample, string? diskProfileId = null)
    {
        using MsxEmulatorSession session = new();
        if (diskProfileId is not null) session.Reconfigure(MsxEmulatorSession.AvailableBiosProfiles.First(p => p.Id == diskProfileId));
        bool file = SampleDirectoryLocator.Resolve("msx") is { } samples && File.Exists(Path.Combine(samples, sample));
        if (!session.HasValidRoms || (diskProfileId is not null && !session.HasFloppyController) || !file)
            Skip = $"Local MSX ROMs and the sample {sample} are required.";
    }
}

/// <summary>Needs the local ROMs; without them the test is reported as skipped.</summary>
public sealed class LocalRomFactAttribute : FactAttribute
{
    public LocalRomFactAttribute()
    {
        using MsxEmulatorSession session = new();
        if (!session.HasValidRoms) Skip = "Local ROMs are required.";
    }
}
