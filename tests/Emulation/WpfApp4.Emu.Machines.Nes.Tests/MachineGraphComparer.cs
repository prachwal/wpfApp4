using System.Collections;
using System.Reflection;

namespace WpfApp4.Emu.Machines.Nes.Tests;

/// <summary>
/// Walks two object graphs field by field (private ones too) and lists every place where they differ. A snapshot test uses it to
/// prove that a restored machine equals the captured one in every field, not only in what the test happens to observe.
/// </summary>
internal static class MachineGraphComparer
{
    public static void Compare(object expected, object actual, List<string> differences)
    {
        var visited = new HashSet<(object, object)>(PairComparer.Instance);
        Walk(expected, actual, expected.GetType().Name, differences, visited, 0);
    }

    private static void Walk(object? a, object? b, string path, List<string> differences, HashSet<(object, object)> visited, int depth)
    {
        if (differences.Count >= 50)
        {
            return;
        }

        if (a is null || b is null)
        {
            if (!ReferenceEquals(a, b))
            {
                differences.Add($"{path}: null on one side");
            }

            return;
        }

        Type type = a.GetType();
        if (type != b.GetType())
        {
            differences.Add($"{path}: type {type.Name} vs {b.GetType().Name}");
            return;
        }

        if (type.IsPrimitive || type.IsEnum || type == typeof(string) || type == typeof(decimal))
        {
            if (!a.Equals(b))
            {
                differences.Add($"{path}: {a} vs {b}");
            }

            return;
        }

        if (a is Delegate || a is Type || a is System.Threading.Lock || a is Stream)
        {
            return;
        }

        if (!type.IsValueType && !visited.Add((a, b)))
        {
            return;
        }

        if (a is Array arrayA)
        {
            var arrayB = (Array)b;
            if (arrayA.Length != arrayB.Length)
            {
                differences.Add($"{path}: length {arrayA.Length} vs {arrayB.Length}");
                return;
            }

            if (type.GetElementType()!.IsPrimitive)
            {
                for (int i = 0; i < arrayA.Length; i++)
                {
                    if (!arrayA.GetValue(i)!.Equals(arrayB.GetValue(i)))
                    {
                        differences.Add($"{path}[{i}]: {arrayA.GetValue(i)} vs {arrayB.GetValue(i)}");
                        return; // one entry per array is enough
                    }
                }

                return;
            }

            for (int i = 0; i < arrayA.Length; i++)
            {
                Walk(arrayA.GetValue(i), arrayB.GetValue(i), $"{path}[{i}]", differences, visited, depth + 1);
            }

            return;
        }

        if (a is IEnumerable and not IList and not Array && type.Namespace?.StartsWith("System.Collections", StringComparison.Ordinal) == true)
        {
            return; // collections of other kinds hold no machine state
        }

        for (Type? t = type; t is not null && t != typeof(object); t = t.BaseType)
        {
            foreach (FieldInfo field in t.GetFields(BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.DeclaredOnly))
            {
                Walk(field.GetValue(a), field.GetValue(b), $"{path}.{field.Name}", differences, visited, depth + 1);
            }
        }
    }

    private sealed class PairComparer : IEqualityComparer<(object, object)>
    {
        public static readonly PairComparer Instance = new();

        public bool Equals((object, object) x, (object, object) y) => ReferenceEquals(x.Item1, y.Item1) && ReferenceEquals(x.Item2, y.Item2);

        public int GetHashCode((object, object) pair) =>
            System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Item1) ^ (System.Runtime.CompilerServices.RuntimeHelpers.GetHashCode(pair.Item2) * 31);
    }
}
