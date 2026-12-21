namespace WpfApp4.Emu.Devices.Printers;

/// <summary>A printer the user can put on the IEC bus.</summary>
/// <param name="Id">Stable id, also the suffix of the expansion id (<c>printer-mps801</c>).</param>
/// <param name="DeviceNumber">IEC device number: 4 for the printers, 6 for the 1520 plotter (their factory settings).</param>
/// <param name="Paper">Paper the printout is laid out on; the FX-100 prints on wide fan-fold.</param>
/// <param name="Transports">Machine printer connections that can use this profile.</param>
public sealed record PrinterProfile(string Id, string Name, PrinterKind Kind, int DeviceNumber, PaperKind Paper, IReadOnlyList<PrinterTransport> Transports)
{
    public IecPrinter Create(PrintCapture? capture = null) => new(DeviceNumber, Kind, capture: capture);
}

public static class PrinterProfiles
{
    public static IReadOnlyList<PrinterProfile> All { get; } =
    [
        new("mps801", "Commodore MPS-801", PrinterKind.Mps801, 4, PaperKind.A4, [PrinterTransport.Iec, PrinterTransport.Ieee488]),
        new("mps803", "Commodore MPS-803", PrinterKind.Mps803, 4, PaperKind.A4, [PrinterTransport.Iec, PrinterTransport.Ieee488]),
        new("nl10", "Star NL-10 (Commodore cartridge)", PrinterKind.StarNl10, 4, PaperKind.A4, [PrinterTransport.Iec]),
        new("fx80", "Epson FX-80", PrinterKind.Fx80, 4, PaperKind.A4, [PrinterTransport.Iec, PrinterTransport.Centronics, PrinterTransport.Sio]),
        new("fx100", "Epson FX-100", PrinterKind.Fx100, 4, PaperKind.Fanfold, [PrinterTransport.Iec, PrinterTransport.Centronics]),
        new("sord-pt5", "Sord PT-5 (BASIC-F preview)", PrinterKind.SordPt5, 4, PaperKind.A4, [PrinterTransport.Centronics]),
        new("1520", "Commodore 1520 plotter", PrinterKind.Commodore1520, 6, PaperKind.A4, [PrinterTransport.Iec]),
    ];

    public static PrinterProfile? Find(string? id) =>
        All.FirstOrDefault(profile => string.Equals(profile.Id, id, StringComparison.OrdinalIgnoreCase));

    // Machine-specific previews are offered by their owning module.
    public static IReadOnlyList<PrinterProfile> For(PrinterTransport transport) =>
        [.. All.Where(profile => profile.Kind != PrinterKind.SordPt5 && profile.Transports.Contains(transport))];
}
