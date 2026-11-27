namespace WpfApp4.Emu.Abstractions.Configuration;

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
