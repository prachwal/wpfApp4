using System.Globalization;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;

namespace WpfApp4.Emu.Cpu.Cdp1802;

/// <summary>Computes a stable registry signature from the resolved handler table.</summary>
internal static class RegistrySignature
{
    /// <summary>Computes the SHA-256 signature of a handler table.</summary>
    /// <param name="handlers">The resolved handlers indexed by opcode.</param>
    /// <param name="suffix">Additional identity, such as the extension registry signature.</param>
    /// <returns>The lowercase hexadecimal signature.</returns>
    public static string Compute(ReadOnlySpan<OpcodeHandler> handlers, string? suffix = null)
    {
        var builder = new StringBuilder();
        for (var opcode = 0; opcode < handlers.Length; opcode++)
        {
            builder.Append(opcode.ToString("X2", CultureInfo.InvariantCulture))
                .Append(':')
                .Append(Describe(handlers[opcode]))
                .Append(';');
        }

        builder.Append("extended=").Append(suffix ?? string.Empty);
        return Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(builder.ToString())));
    }

    private static string Describe(OpcodeHandler handler)
    {
        var method = handler.Method;
        var text = new StringBuilder()
            .Append(method.DeclaringType?.FullName)
            .Append('.')
            .Append(method.Name);
        if (method.IsStatic || handler.Target is not { } target)
        {
            return text.ToString();
        }

        // Closures carry the configured register/opcode; the target field values are
        // part of the identity, otherwise two distinct bindings would hash the same.
        foreach (var field in target.GetType().GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic))
        {
            text.Append('|')
                .Append(field.Name)
                .Append('=')
                .Append(Convert.ToString(field.GetValue(target), CultureInfo.InvariantCulture));
        }

        return text.ToString();
    }
}
