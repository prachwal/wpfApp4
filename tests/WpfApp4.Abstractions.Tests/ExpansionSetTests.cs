using System.ComponentModel;
using System.Globalization;
using Microsoft.Extensions.DependencyInjection;
using WpfApp4.Services;
using Xunit;

namespace WpfApp4.Abstractions.Tests;

public sealed class ExpansionSetTests
{
    private sealed class Loc : ILocalizationService
    {
        public CultureInfo CurrentCulture => CultureInfo.InvariantCulture;
        public string this[string key] => GetString(key);
        public event PropertyChangedEventHandler? PropertyChanged { add { } remove { } }
        public event EventHandler<CultureInfo>? LanguageChanged { add { } remove { } }
        public string GetString(string key) => "L:" + key;
        public string Format(string key, params object[] args) => GetString(key);
        public string GetThemeDisplayName(AppTheme theme) => theme.ToString();
        public void SetLanguage(string cultureName) { }
    }

    private sealed class Host
    {
        public bool Attached { get; set; }
        public bool Accept { get; set; } = true;
        public string? Reason { get; set; }
    }

    private static ExpansionDefinition<Host> Device(string id, ExpansionScope scope = ExpansionScope.Copy, string? nameKey = null) =>
        new(new ExpansionInfo("test", id, id.ToUpperInvariant(), ExpansionBus.Centronics, scope, NameKey: nameKey),
            h => h.Attached,
            (h, on) => { if (!h.Accept) return false; h.Attached = on; return true; },
            h => h.Reason);

    private static ExpansionSet<Host> Set(Host host, Action? changed, params ExpansionDefinition<Host>[] definitions) =>
        new(host, definitions, new Loc(), changed ?? (() => { }));

    [Fact]
    public void Expansions_MapsInfoAndLocalizesNameKeyAndReason()
    {
        Host host = new() { Attached = true, Reason = "Reason.Key" };
        ExpansionSet<Host> set = Set(host, null,
            Device("fx80", nameKey: "Name.Key"),
            new(new ExpansionInfo("test", "plain", "Plain", ExpansionBus.Iec), h => false, (_, _) => true));

        Assert.Collection(set.Expansions,
            first =>
            {
                Assert.Equal("fx80", first.Id);
                Assert.Equal("L:Name.Key", first.Name);
                Assert.False(first.IsAvailable);
                Assert.True(first.IsAttached);
                Assert.Equal("L:Reason.Key", first.UnavailableReason);
            },
            second =>
            {
                Assert.Equal("Plain", second.Name);
                Assert.True(second.IsAvailable);
                Assert.False(second.IsAttached);
                Assert.Null(second.UnavailableReason);
            });
    }

    [Fact]
    public void CopyExpansionIds_OnlyCopyScope()
    {
        ExpansionSet<Host> set = Set(new Host(), null,
            Device("zxnet"),
            Device("kempston", ExpansionScope.MachineType),
            Device("spectranet"));

        Assert.Equal(["zxnet", "spectranet"], set.CopyExpansionIds);
    }

    [Fact]
    public void SetAttached_UnknownOrUnavailable_ReturnsFalseWithoutChanged()
    {
        int changes = 0;
        Host host = new() { Reason = "blocked" };
        ExpansionSet<Host> set = Set(host, () => changes++, Device("fx80"));

        Assert.False(set.SetAttached("missing", true));
        Assert.False(set.SetAttached("fx80", true));
        Assert.False(host.Attached);
        Assert.Equal(0, changes);

        host.Reason = null;
        host.Accept = false;
        Assert.False(set.SetAttached("fx80", true));
        Assert.Equal(0, changes);
    }

    [Fact]
    public void SetAttached_Success_RaisesChangedOnce()
    {
        int changes = 0;
        Host host = new();
        ExpansionSet<Host> set = Set(host, () => changes++, Device("fx80"));

        Assert.True(set.SetAttached("fx80", true));

        Assert.True(host.Attached);
        Assert.Equal(1, changes);
    }

    [Fact]
    public void SetAttached_ResetsMachineFlag_InvokesResetOnceAfterChange()
    {
        List<string> order = [];
        Host host = new();
        ExpansionDefinition<Host> reset = new(
            new ExpansionInfo("test", "melodik", "Melodik", ExpansionBus.ExpansionPort, ResetsMachine: true),
            h => h.Attached,
            (h, on) => { order.Add("set"); h.Attached = on; return true; });
        ExpansionSet<Host> set = new(host, [reset], new Loc(), () => order.Add("changed"), () => order.Add("reset"));

        Assert.True(set.SetAttached("melodik", true));

        Assert.Equal(["set", "reset", "changed"], order);
    }

    [Fact]
    public void SetAttached_WithoutFlag_DoesNotReset()
    {
        int resets = 0;
        Host host = new();
        ExpansionSet<Host> set = new(host, [Device("fx80")], new Loc(), () => { }, () => resets++);

        Assert.True(set.SetAttached("fx80", true));

        Assert.Equal(0, resets);
    }

    [Fact]
    public void SetAttached_FailedChange_DoesNotReset()
    {
        int resets = 0;
        Host host = new() { Accept = false };
        ExpansionDefinition<Host> reset = new(
            new ExpansionInfo("test", "melodik", "Melodik", ExpansionBus.ExpansionPort, ResetsMachine: true),
            h => h.Attached,
            (h, on) => { if (!h.Accept) return false; h.Attached = on; return true; });
        ExpansionSet<Host> set = new(host, [reset], new Loc(), () => { }, () => resets++);

        Assert.False(set.SetAttached("melodik", true));

        Assert.Equal(0, resets);
    }

    [Fact]
    public void SetAttached_IdIsCaseInsensitive()
    {
        Host host = new();
        ExpansionSet<Host> set = Set(host, null, Device("fx80"));

        Assert.True(set.SetAttached("FX80", true));
        Assert.True(host.Attached);
    }

    [Fact]
    public void AddExpansions_RegistersEachInfo()
    {
        ServiceCollection services = new();
        services.AddExpansions([Device("fx80"), Device("fx100")]);

        using ServiceProvider provider = services.BuildServiceProvider();
        Assert.Equal(["fx80", "fx100"], provider.GetServices<ExpansionInfo>().Select(i => i.Id));
    }
}
