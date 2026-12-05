namespace StudentProjects.Api.Services;

/// <summary>Tool instructions are neither student features nor application evidence.</summary>
public static class GitProgressInputPolicy
{
    public static bool IsToolingPath(string path)
    {
        var parts = path.Replace('\\', '/').ToLowerInvariant().Split('/');
        return parts.Any(p => p is ".agents" or ".claude" or ".codex" or ".cursor" or ".windsurf") ||
            parts.LastOrDefault() is "agents.md" or "claude.md" or "skill.md" ||
            path.StartsWith(".github/instructions/", StringComparison.OrdinalIgnoreCase) ||
            path.EndsWith("copilot-instructions.md", StringComparison.OrdinalIgnoreCase);
    }

    public static bool IsSupportingPath(string path) =>
        path.Contains("/components/ui/", StringComparison.OrdinalIgnoreCase) ||
        path.Contains("/Migrations/", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".md", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".css", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".scss", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".json", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".yml", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".yaml", StringComparison.OrdinalIgnoreCase) ||
        path.EndsWith(".csproj", StringComparison.OrdinalIgnoreCase);

    public static int Priority(string path) => IsSupportingPath(path) ? 2 :
        GitProgressEvidencePolicy.IsAnalysisSourcePath(path) ? 0 : 1;
}
