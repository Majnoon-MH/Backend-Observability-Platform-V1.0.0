using System.Text.RegularExpressions;
using ObservabilityPlatform.Testing;

namespace ObservabilityPlatform.UnitTests.Documentation;

/// <summary>The test classes and methods that exist in the repository, for documents that name them as proofs.</summary>
internal static partial class TestSources
{
    private static readonly Lazy<ILookup<string, string>> MethodsByClass = new(Read);

    public static bool HasClass(string name) => MethodsByClass.Value.Contains(name);

    /// <summary>Several projects can hold a class of the same name; the method may be in any of them.</summary>
    public static bool HasMethod(string className, string method) => MethodsByClass.Value[className].Contains(method);

    private static ILookup<string, string> Read() =>
        Directory.EnumerateDirectories(RepositoryRoot.Combine("tests"))
            .SelectMany(project => Directory.EnumerateDirectories(project).Where(folder => Path.GetFileName(folder) is not ("bin" or "obj"))
                .SelectMany(folder => Directory.EnumerateFiles(folder, "*.cs", SearchOption.AllDirectories))
                .Concat(Directory.EnumerateFiles(project, "*.cs")))
            .SelectMany(ReadFile)
            .ToLookup(item => item.Class, item => item.Method, StringComparer.Ordinal);

    /// <summary>One item per test method, and one without a method for the class itself.</summary>
    private static IEnumerable<(string Class, string Method)> ReadFile(string path)
    {
        var current = string.Empty;
        foreach (var line in File.ReadLines(path))
        {
            if (TestClass().Match(line) is { Success: true } declared)
            {
                current = declared.Groups["name"].Value;
                yield return (current, string.Empty);
            }
            else if (TestMethod().Match(line) is { Success: true } method)
            {
                yield return (current, method.Groups["name"].Value);
            }
        }
    }

    [GeneratedRegex(@"^public sealed (partial )?class (?<name>\w+Tests)\b")]
    private static partial Regex TestClass();

    [GeneratedRegex(@"^    public (async )?(void|Task) (?<name>\w+)\(")]
    private static partial Regex TestMethod();
}
