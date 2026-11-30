using System.IO;
using WpfApp4.Emu.Machines.ZxSpectrum;
using WpfApp4.Modules.ZxSpectrum.Services;
using Xunit;

namespace WpfApp4.Modules.ZxSpectrum.Tests;

/// <summary>Skip reasons for tests that need local ROMs, so that a run without them reports "skipped" and not "passed".</summary>
internal static class ZxTestRoms
{
    public static string? MissingFiles(string[] files)
    {
        string? missing = files.FirstOrDefault(name => !Exists(name));
        return missing is null ? null : $"Local ROM required: roms/zxspectrum/{missing}";
    }

    public static string? MissingModel(string modelId)
    {
        using ZxSpectrumEmulatorSession session = new();
        session.Reconfigure(ZxSpectrumModel.FindById(modelId)!);
        return session.HasValidRoms ? null : $"Local ROMs required for {modelId}.";
    }

    private static bool Exists(string name)
    {
        for (DirectoryInfo? dir = new(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
            if (File.Exists(Path.Combine(dir.FullName, "roms", "zxspectrum", name))) return true;
        return false;
    }
}

/// <summary>Needs every listed file in roms/zxspectrum.</summary>
public sealed class ZxRomFactAttribute : FactAttribute
{
    public ZxRomFactAttribute(params string[] files) => Skip = ZxTestRoms.MissingFiles(files);
}

/// <summary>The theory version of <see cref="ZxRomFactAttribute"/>; the skip covers all rows, so list the files of every row.</summary>
public sealed class ZxRomTheoryAttribute : TheoryAttribute
{
    public ZxRomTheoryAttribute(params string[] files) => Skip = ZxTestRoms.MissingFiles(files);
}

/// <summary>Needs a session of the model to report valid ROMs.</summary>
public sealed class ZxModelFactAttribute : FactAttribute
{
    public ZxModelFactAttribute(string modelId = "zx48") => Skip = ZxTestRoms.MissingModel(modelId);
}

/// <summary>The theory version of <see cref="ZxModelFactAttribute"/>.</summary>
public sealed class ZxModelTheoryAttribute : TheoryAttribute
{
    public ZxModelTheoryAttribute(string modelId = "zx48") => Skip = ZxTestRoms.MissingModel(modelId);
}

/// <summary>Needs the Pentagon ROMs and TR-DOS.</summary>
public sealed class PentagonTrdosFactAttribute : FactAttribute
{
    public PentagonTrdosFactAttribute() => Skip = ZxTestRoms.MissingModel("pentagon128") ?? ZxTestRoms.MissingFiles(["trdos.rom"]);
}
