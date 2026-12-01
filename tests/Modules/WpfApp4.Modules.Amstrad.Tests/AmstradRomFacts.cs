using System.IO;
using WpfApp4.Modules.Amstrad.Services;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Modules.Amstrad.Tests;

/// <summary>Needs the local CPC ROMs and the CP/M sample disk; without them the test is reported as skipped.</summary>
public sealed class CpmDiskFactAttribute : FactAttribute
{
    public CpmDiskFactAttribute()
    {
        using CpcEmulatorSession session = new();
        bool disk = SampleDirectoryLocator.Resolve("amstrad") is { } samples && File.Exists(Path.Combine(samples, "6128SP_1.DSK"));
        if (!session.HasValidRoms || !disk) Skip = "Local CPC ROMs and the sample disk 6128SP_1.DSK are required.";
    }
}

/// <summary>Needs the local ROMs; without them the test is reported as skipped.</summary>
public sealed class LocalRomFactAttribute : FactAttribute
{
    public LocalRomFactAttribute()
    {
        using CpcEmulatorSession session = new();
        if (!session.HasValidRoms) Skip = "Local ROMs are required.";
    }
}
