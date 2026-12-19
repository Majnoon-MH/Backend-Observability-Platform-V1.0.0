namespace ObservabilityPlatform.E2ETests.Support;

internal static class RepositoryRoot
{
    /// <summary>The folder holding <c>ObservabilityPlatform.slnx</c>: the Docker build context.</summary>
    public static DirectoryInfo Find()
    {
        for (var directory = new DirectoryInfo(AppContext.BaseDirectory); directory is not null; directory = directory.Parent)
        {
            if (File.Exists(Path.Combine(directory.FullName, "ObservabilityPlatform.slnx")))
            {
                return directory;
            }
        }

        throw new InvalidOperationException("ObservabilityPlatform.slnx not found above " + AppContext.BaseDirectory);
    }
}
