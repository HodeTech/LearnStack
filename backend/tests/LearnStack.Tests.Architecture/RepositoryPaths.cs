namespace LearnStack.Tests.Architecture;

/// <summary>
/// Resolves repository-relative paths from the test's runtime location
/// (`backend/tests/.../bin/Debug/netX.0/`) by walking up until the
/// repo root marker is found.
/// </summary>
internal static class RepositoryPaths
{
    public static string RepoRoot()
    {
        for (var current = new DirectoryInfo(AppContext.BaseDirectory); current is not null; current = current.Parent)
        {
            if (IsRepository(current.FullName)) return current.FullName;
        }

        // Shadow-copy runners can move the entire test output outside the checkout.
        foreach (var key in new[] { "LEARNSTACK_REPO_ROOT", "GITHUB_WORKSPACE" })
        {
            var root = Environment.GetEnvironmentVariable(key);
            if (string.IsNullOrWhiteSpace(root)) continue;
            if (Path.IsPathFullyQualified(root) && IsRepository(root)) return Path.GetFullPath(root);
            throw new InvalidOperationException($"{key} must name the absolute path to the LearnStack checkout.");
        }
        throw new InvalidOperationException("Cannot locate LearnStack. Set LEARNSTACK_REPO_ROOT for shadow-copy test runs.");
    }

    private static bool IsRepository(string root) =>
        File.Exists(Path.Combine(root, "CLAUDE.md"))
        && Directory.Exists(Path.Combine(root, "docs"))
        && File.Exists(Path.Combine(root, "backend", "LearnStack.slnx"));

    public static string BackendSrc() => Path.Combine(RepoRoot(), "backend", "src");

    public static string FrontendApps() => Path.Combine(RepoRoot(), "frontend", "apps");
}
