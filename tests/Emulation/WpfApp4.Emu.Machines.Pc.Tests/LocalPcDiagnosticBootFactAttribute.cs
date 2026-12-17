namespace WpfApp4.Emu.Machines.Pc.Tests;

public sealed class LocalPcDiagnosticBootFactAttribute : FactAttribute
{
    public static string? FloppyPath => Pc486RealBiosTests.FindBootFloppy("freedos-486-diag.img");

    public LocalPcDiagnosticBootFactAttribute()
    {
        var bios = new LocalBochs386RomFactAttribute();
        if (bios.Skip is not null) Skip = bios.Skip;
        else if (PcTestSupport.FindRom("ibm-vga", "vgabios-lgpl-8086.bin") is null)
            Skip = "Missing local ROM: roms/ibm-vga/vgabios-lgpl-8086.bin";
        else if (FloppyPath is null)
            Skip = "Missing local floppy: images/boot-floppies/freedos-486-diag.img";
    }
}
