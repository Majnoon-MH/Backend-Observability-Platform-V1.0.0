using System.Collections;
using System.Globalization;
using System.Reflection;

namespace ObservabilityPlatform.IntegrationTests.Persistence.Support;

/// <summary>
/// Compares two object graphs through their public properties, so a round trip proves that every property is mapped,
/// including properties added later. Values with their own equality (primitives, strings, records, IPAddress) compare
/// with Equals; collections compare regardless of order; other objects (entities) compare property by property, and
/// collections of entities match items by their <c>Id</c>.
/// </summary>
internal static class StateComparison
{
    private const int MaxDepth = 5;

    /// <param name="actual">The object read back.</param>
    /// <param name="expected">The object that was stored.</param>
    /// <param name="ignoredProperties">Top-level properties the caller compares itself (such as jsonb text).</param>
    public static void ShouldHaveSameStateAs<T>(this T actual, T expected, params string[] ignoredProperties)
        where T : class
    {
        ArgumentNullException.ThrowIfNull(expected);
        var differences = new List<string>();
        foreach (var property in expected.GetType().GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length == 0 && !ignoredProperties.Contains(property.Name))
            {
                Compare(property.GetValue(actual), property.GetValue(expected), $"{typeof(T).Name}.{property.Name}", differences, depth: 1);
            }
        }

        differences.ShouldBeEmpty();
    }

    private static void Compare(object? actual, object? expected, string path, List<string> differences, int depth)
    {
        if (expected is null || actual is null)
        {
            if (expected is not null || actual is not null)
            {
                differences.Add($"{path}: expected {Describe(expected)} but was {Describe(actual)}");
            }

            return;
        }

        var type = expected.GetType();
        if (HasValueEquality(type))
        {
            if (!expected.Equals(actual))
            {
                differences.Add($"{path}: expected {Describe(expected)} but was {Describe(actual)}");
            }

            return;
        }

        if (expected is IEnumerable expectedItems)
        {
            CompareCollections([.. ((IEnumerable)actual).Cast<object?>()], [.. expectedItems.Cast<object?>()], path, differences, depth);
            return;
        }

        if (depth >= MaxDepth)
        {
            differences.Add($"{path}: the object graph is too deep to compare");
            return;
        }

        foreach (var property in type.GetProperties(BindingFlags.Public | BindingFlags.Instance))
        {
            if (property.GetIndexParameters().Length == 0)
            {
                Compare(property.GetValue(actual), property.GetValue(expected), $"{path}.{property.Name}", differences, depth + 1);
            }
        }
    }

    private static void CompareCollections(List<object?> actual, List<object?> expected, string path, List<string> differences, int depth)
    {
        if (actual.Count != expected.Count)
        {
            differences.Add($"{path}: expected {expected.Count} items but found {actual.Count}");
            return;
        }

        var idProperty = expected.FirstOrDefault()?.GetType() is { } itemType && !HasValueEquality(itemType)
            ? itemType.GetProperty("Id")
            : null;
        if (idProperty is not null)
        {
            foreach (var expectedItem in expected)
            {
                var id = idProperty.GetValue(expectedItem);
                var match = actual.SingleOrDefault(item => Equals(idProperty.GetValue(item), id));
                Compare(match, expectedItem, $"{path}[{id}]", differences, depth + 1);
            }

            return;
        }

        // Sets, dictionaries and rows read back from the database don't keep their order: compare as multisets.
        var remaining = actual.ToList();
        foreach (var expectedItem in expected)
        {
            var index = remaining.FindIndex(item => Matches(item, expectedItem, depth));
            if (index < 0)
            {
                differences.Add($"{path}: missing {Describe(expectedItem)}");
            }
            else
            {
                remaining.RemoveAt(index);
            }
        }
    }

    private static bool Matches(object? actual, object? expected, int depth)
    {
        var differences = new List<string>();
        Compare(actual, expected, string.Empty, differences, depth + 1);
        return differences.Count == 0;
    }

    private static bool HasValueEquality(Type type) =>
        type.IsPrimitive || type.IsEnum || type == typeof(string)
        || type.GetMethod(nameof(Equals), [typeof(object)])?.DeclaringType != typeof(object);

    private static string Describe(object? value) => value switch
    {
        null => "null",
        string text => $"\"{text}\"",
        DateTimeOffset time => time.ToString("O", CultureInfo.InvariantCulture),
        _ => Convert.ToString(value, CultureInfo.InvariantCulture) ?? value.GetType().Name,
    };
}
