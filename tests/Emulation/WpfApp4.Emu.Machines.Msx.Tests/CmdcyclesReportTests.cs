namespace WpfApp4.Emu.Machines.Msx.Tests;

public sealed class HardwareCmdcyclesFactAttribute : FactAttribute
{
    public HardwareCmdcyclesFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable("WPFAPP_MSX_CMDCYCLES_DIR")))
            Skip = "Set WPFAPP_MSX_CMDCYCLES_DIR to the hardware report directory.";
    }
}

public sealed class CmdcyclesReportTests
{
    [Fact]
    public void ReadsAllSixCommandTables()
    {
        string report = CreateReport();
        var tables = CmdcyclesReport.Parse(report, 5, "Active display");
        Assert.Equal(6, tables.Count);
        Assert.Equal(88, tables[0x90][7, 7]);
    }

    [Fact]
    public void RejectsWrongModeAndIncompleteReports()
    {
        string report = CreateReport();
        Assert.Throws<InvalidDataException>(() => CmdcyclesReport.Parse(report, 6, "Active display"));
        Assert.Throws<InvalidDataException>(() => CmdcyclesReport.Parse(report, 5, "No display"));
        Assert.Throws<InvalidDataException>(() => CmdcyclesReport.Parse(report[..report.LastIndexOf("| 8", StringComparison.Ordinal)], 5, "Active display"));
    }

    private static string CreateReport()
    {
        var lines = new List<string> { "* VDP detected: V9938, screen 5, mode: Active display.", "## CYCLES" };
        foreach (string command in new[] { "Copy: LMMM-TEOR", "Copy: HMMM", "Copy: YMMM", "Fill: HMMV", "Fill: LMMV", "Line: LINE-TEOR" })
        {
            lines.Add($"| {command} | 1 | 2 | 3 | 4 | 5 | 6 | 7 | 8 |");
            lines.Add("|---|---|---|---|---|---|---|---|---|");
            for (int height = 1; height <= 8; height++)
                lines.Add($"| {height} | 21 | 22 | 23 | 24 | 25 | 26 | 27 | {80 + height} |");
            lines.Add("");
        }
        return string.Join('\n', lines);
    }
}
