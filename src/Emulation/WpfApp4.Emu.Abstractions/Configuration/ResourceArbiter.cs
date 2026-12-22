namespace WpfApp4.Emu.Abstractions.Configuration;

/// <summary>Rodzaj zasobu komputera.</summary>
public enum ResourceKind { PortRange, Irq, Dma, Memory }

public sealed record ResourceClaim(string Owner, ResourceKind Kind, int Start, int Length = 1)
{
    public int End => Kind is ResourceKind.PortRange or ResourceKind.Memory ? Start + Length - 1 : Start;

    public bool CollidesWith(ResourceClaim other) => Kind == other.Kind && (Kind is not (ResourceKind.PortRange or ResourceKind.Memory)
        ? Start == other.Start
        : Start <= other.End && other.Start <= End);
}

public sealed record ResourceConflict(ResourceClaim A, ResourceClaim B);

public interface IResourceArbiter
{
    IReadOnlyList<ResourceConflict> Check(IEnumerable<ResourceClaim> claims);
}

/// <summary>Domyślny arbiter: konflikt to dwa różne kafelki, które chcą tego samego IRQ/kanału DMA albo nachodzących portów.</summary>
public sealed class ResourceArbiter : IResourceArbiter
{
    /// <summary>Bezstanowa implementacja; wygodna, gdy nie ma DI.</summary>
    public static ResourceArbiter Instance { get; } = new();

    public IReadOnlyList<ResourceConflict> Check(IEnumerable<ResourceClaim> claims)
    {
        ArgumentNullException.ThrowIfNull(claims);
        var list = claims as ResourceClaim[] ?? claims.ToArray();
        var conflicts = new List<ResourceConflict>();
        for (var first = 0; first < list.Length; first++)
        {
            for (var second = first + 1; second < list.Length; second++)
            {
                var a = list[first];
                var b = list[second];
                if (string.Equals(a.Owner, b.Owner, StringComparison.Ordinal)) continue; // jedna karta nie konkuruje sama ze sobą
                if (a.CollidesWith(b)) conflicts.Add(new ResourceConflict(a, b));
            }
        }
        return conflicts;
    }
}
