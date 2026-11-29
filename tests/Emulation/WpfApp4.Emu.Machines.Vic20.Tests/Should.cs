namespace WpfApp4.Emu.Machines.Vic20.Tests;

/// <summary>Przeniesione testy VIC-I używają składni FluentAssertions; to jej potrzebny wycinek na Assert, bez nowego pakietu.</summary>
internal static class ShouldExtensions
{
    public static Value<T> Should<T>(this T value) => new(value);
    public static Items<T> Should<T>(this T[] value) => new(value);
    public static Items<T> Should<T>(this IReadOnlyList<T> value) => new(value);
    public static Items<T> Should<T>(this IEnumerable<T> value) => new([.. value]);
    public static ActionAssert Should(this Action action) => new(action);

    internal readonly struct Value<T>(T actual)
    {
        public void Be(object expected, string because = "") => Assert.True(Equals(actual, expected is IConvertible ? Convert.ChangeType(expected, Nullable.GetUnderlyingType(typeof(T)) ?? typeof(T), System.Globalization.CultureInfo.InvariantCulture) : expected), $"oczekiwano {expected}, jest {actual}. {because}");
        public void BeTrue(string because = "") => Assert.True(actual is true, because);
        public void NotBeNull(string because = "") => Assert.True(actual is not null, because);
        public void Contain(string expected, string because = "") => Assert.True(((string)(object)actual!).Contains(expected, StringComparison.Ordinal), $"brak \"{expected}\" w: {actual}. {because}");
        public void BeFalse(string because = "") => Assert.True(actual is false, because);
        public void BeApproximately(double expected, double precision, string because = "") => Assert.InRange(Number(actual!), expected - precision, expected + precision);
        public void BeCloseTo(double expected, double precision, string because = "") => BeApproximately(expected, precision, because);
        public void BeInRange(double min, double max, string because = "") => Assert.InRange(Number(actual!), min, max);
        public void BeGreaterThan(double limit, string because = "") => Assert.True(Number(actual!) > limit, $"{actual} <= {limit}. {because}");
        public void BeGreaterThanOrEqualTo(double limit, string because = "") => Assert.True(Number(actual!) >= limit, $"{actual} < {limit}. {because}");
        public void NotBe(T unexpected, string because = "") => Assert.False(EqualityComparer<T>.Default.Equals(actual, unexpected), $"nie powinno byc {unexpected}. {because}");
        public void BeLessThan(double limit, string because = "") => Assert.True(Number(actual!) < limit, $"{actual} >= {limit}. {because}");
        private static double Number(object value) => Convert.ToDouble(value, System.Globalization.CultureInfo.InvariantCulture);
    }

    internal readonly struct Items<T>(IReadOnlyList<T> actual)
    {
        public void Equal(params T[] expected) => Assert.Equal(expected, actual);
        public void Equal(IEnumerable<T> expected, string because = "") => Assert.Equal(expected, actual);
        public void BeInAscendingOrder(string because = "") => Assert.Equal(actual.Order(), actual);
        public void HaveCount(int count, string because = "") => Assert.Equal(count, actual.Count);
        public void BeEmpty(string because = "") => Assert.Empty(actual);
        public void Contain(T expected, string because = "") => Assert.Contains(expected, actual);
        public void OnlyContain(Func<T, bool> predicate, string because = "") => Assert.All(actual, item => Assert.True(predicate(item), because));
    }

    internal readonly struct ActionAssert(Action action)
    {
        public void Throw<TException>() where TException : Exception => Assert.ThrowsAny<TException>(action);
    }
}
