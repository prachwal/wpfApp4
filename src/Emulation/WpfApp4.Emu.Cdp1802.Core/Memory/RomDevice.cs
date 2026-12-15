using System.Security.Cryptography;

namespace Embersail.Core.Memory;

/// <summary>Read-only memory device holding a private copy of a firmware image.</summary>
public sealed class RomDevice : IMemoryDevice, IMemoryInspectable
{
    private readonly byte[] image;

    /// <summary>Initializes a new instance of the <see cref="RomDevice"/> class.</summary>
    /// <param name="contents">The firmware bytes copied into the device.</param>
    /// <param name="writePolicy">The behaviour for writes addressed to the device.</param>
    public RomDevice(ReadOnlySpan<byte> contents, RomWritePolicy writePolicy = RomWritePolicy.Ignore)
    {
        if (contents.IsEmpty || contents.Length > 65536)
        {
            throw new ArgumentException("ROM contents must contain between 1 and 65536 bytes.", nameof(contents));
        }

        image = contents.ToArray();
        WritePolicy = writePolicy;
        Fingerprint = Convert.ToHexStringLower(SHA256.HashData(image));
    }

    /// <summary>Gets the policy applied to writes.</summary>
    public RomWritePolicy WritePolicy { get; }

    /// <summary>Gets the lowercase SHA-256 fingerprint of the image.</summary>
    public string Fingerprint { get; }

    /// <inheritdoc />
    public int Size => image.Length;

    /// <summary>Gets a read-only view of the firmware image.</summary>
    public ReadOnlySpan<byte> Image => image;

    /// <inheritdoc />
    public byte Read(int offset)
    {
        ValidateOffset(offset);
        return image[offset];
    }

    /// <inheritdoc />
    public void Write(int offset, byte value)
    {
        ValidateOffset(offset);
        if (WritePolicy == RomWritePolicy.Throw)
        {
            throw new InvalidOperationException($"Write to read-only memory at offset {offset} is not allowed.");
        }
    }

    /// <inheritdoc />
    public bool TryPeek(int offset, out byte value)
    {
        if (offset < 0 || offset >= image.Length)
        {
            value = 0;
            return false;
        }

        value = image[offset];
        return true;
    }

    private void ValidateOffset(int offset)
    {
        if (offset < 0 || offset >= image.Length)
        {
            throw new ArgumentOutOfRangeException(nameof(offset), "Offset is outside the device.");
        }
    }
}
