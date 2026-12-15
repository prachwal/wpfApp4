namespace WpfApp4.Emu.Cpu.Cdp1802.Tests;

/// <summary>Validates the metadata and trace contract of a golden-trace fixture.</summary>
internal static class GoldenTraceFixtureValidator
{
    /// <summary>The only supported fixture schema version.</summary>
    public const int SupportedVersion = 1;

    /// <summary>Validates a fixture document and returns human-readable errors.</summary>
    /// <param name="json">The fixture JSON.</param>
    /// <returns>An empty list when the fixture is valid.</returns>
    public static IReadOnlyList<string> Validate(string json)
    {
        var errors = new List<string>();
        GoldenTraceFixture.Parse(json, errors);
        return errors;
    }
}
