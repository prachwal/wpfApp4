namespace WpfApp4.Emu.Machines.Cpc;

/// <summary>Model Amstrad CPC: 464 (64 KB, bez napędu) albo 6128 (128 KB, napęd DDI-1/FDC).</summary>
public sealed record CpcModel(string Key, string DisplayName, int RamKb, bool HasFloppy)
{
    public static readonly CpcModel Cpc464 = new("cpc464", "Amstrad CPC 464", 64, false);
    public static readonly CpcModel Cpc664 = new("cpc664", "Amstrad CPC 664", 64, true);
    public static readonly CpcModel Cpc6128 = new("cpc6128", "Amstrad CPC 6128", 128, true);

    public static CpcModel? For(string key) => key switch
    {
        "cpc464" => Cpc464,
        "cpc664" => Cpc664,
        "cpc6128" => Cpc6128,
        _ => null
    };
}
