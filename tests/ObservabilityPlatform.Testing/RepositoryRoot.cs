namespace ObservabilityPlatform.Testing;

/// <summary>Finds the repository root (the folder holding <c>ObservabilityPlatform.slnx</c>) from the test output folder.</summary>
public static class RepositoryRoot
{
    public const string SolutionFileName = "ObservabilityPlatform.slnx";

    private static readonly Lazy<DirectoryInfo> Root = new(Find);

    public static DirectoryInfo Directory => Root.Value;

    public static string Combine(params string[] relativeParts) =>
        Path.Combine([Directory.FullName, .. relativeParts]);

    private static DirectoryInfo Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, SolutionFileName)))
            {
                return directory;
            }
        }

        throw new InvalidOperationException($"{SolutionFileName} not found above {AppContext.BaseDirectory}.");
    }
}
