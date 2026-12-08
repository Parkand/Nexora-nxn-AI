namespace CodeFlow.Domain;

public sealed class ProjectPaths
{
    public static ProjectPaths Default { get; } = new([], [], []);
    private readonly HashSet<string> denied, reviewed, protectedPaths;
    public ProjectPaths(IEnumerable<string> deny, IEnumerable<string> protect, IEnumerable<string> approved)
    {
        denied = new(deny, StringComparer.OrdinalIgnoreCase);
        protectedPaths = new(protect, StringComparer.OrdinalIgnoreCase);
        reviewed = new(approved, StringComparer.Ordinal);
    }

    internal void Check(string path)
    {
        var parts = path.ToLowerInvariant().Split('/');
        var name = parts[^1];
        var prefixes = Enumerable.Range(1,parts.Length).Select(count => string.Join("/",parts.Take(count))).ToArray();
        if (prefixes.Any(denied.Contains) || parts.Any(part => part is "deploy" or "ci" or "secrets") ||
            name is "jenkinsfile" or "azure-pipelines.yml" or "id_rsa" or "id_ed25519" or "credentials.json" ||
            name.EndsWith(".snk") || name.EndsWith(".jks"))
            throw new Rejected("HARD_DENY");
        if ((prefixes.Any(protectedPaths.Contains) || parts.Any(part => part is "test" or "tests" or "build") ||
            name is "package.json" or "global.json" or "dockerfile" or "nuget.config" or "cargo.toml" or "pyproject.toml" ||
            new[]{".csproj",".targets",".props",".lock",".lock.json","-lock.json","tests.cs",".test.ts",".spec.ts"}.Any(ext => name.EndsWith(ext,StringComparison.Ordinal))) &&
            !reviewed.Contains(path)) throw new Rejected("PROTECTED_PATH");
    }
}
