using System.Globalization;

namespace ObservabilityPlatform.UnitTests.Domain;

/// <summary>
/// Seeded property-based checks (D-031): a property is checked against many generated inputs. The seed is fixed, so a
/// run is reproducible, and a failure names the run, the seed and the input.
/// </summary>
internal static class PropertyCheck
{
    public const int DefaultRuns = 1_000;

    public static void ForAll<T>(int seed, Func<Random, T> generate, Action<T> property, int runs = DefaultRuns)
    {
        var random = new Random(seed);
        for (var run = 0; run < runs; run++)
        {
            var input = generate(random);
            try
            {
                property(input);
            }
            catch (Exception exception)
            {
                throw new InvalidOperationException(
                    string.Create(CultureInfo.InvariantCulture, $"Property failed on run {run} (seed {seed}) for input <{input}>: {exception.Message}"),
                    exception);
            }
        }
    }

    public static T Pick<T>(this Random random, IReadOnlyList<T> items) => items[random.Next(items.Count)];

    public static bool Chance(this Random random, double probability) => random.NextDouble() < probability;

    public static string Chars(this Random random, string alphabet, int minLength, int maxLength)
    {
        var length = random.Next(minLength, maxLength + 1);
        return string.Create(length, (random, alphabet), static (span, state) =>
        {
            for (var index = 0; index < span.Length; index++)
            {
                span[index] = state.alphabet[state.random.Next(state.alphabet.Length)];
            }
        });
    }
}
