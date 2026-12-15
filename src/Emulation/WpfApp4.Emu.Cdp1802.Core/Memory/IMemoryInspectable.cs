namespace Embersail.Core.Memory;

/// <summary>Optional read-only inspection contract for debuggers and diagnostics.</summary>
public interface IMemoryInspectable
{
    /// <summary>Attempts to read a byte without triggering transfer side effects.</summary>
    /// <param name="offset">The device-local offset.</param>
    /// <param name="value">The inspected byte when the read succeeded.</param>
    /// <returns><see langword="true"/> when the value could be inspected.</returns>
    bool TryPeek(int offset, out byte value);
}
