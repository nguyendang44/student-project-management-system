using System.Text.RegularExpressions;

namespace StudentProjects.Api.Services;

// Hints identify a parent flow, never new evidence. Boundaries are read only
// from a continuous after-side hunk; common lines retain all possible parents.
public sealed class GitProgressFlowHints
{
    private readonly Dictionary<(string File, string Line), HashSet<string>> parents = new();
    private readonly HashSet<string> routes = new(StringComparer.Ordinal);
    public static GitProgressFlowHints Build(IReadOnlyList<ProgressFile> files)
    {
        var result = new GitProgressFlowHints();
        foreach (var file in files.Where(f => f.Path.EndsWith(".cs", StringComparison.OrdinalIgnoreCase) && GitProgressEvidencePolicy.SafePath(f.Path))) {
            string? current = null;
            foreach (var raw in (file.Patch ?? "").Replace("\r\n", "\n").Split('\n')) {
                if (raw.StartsWith("@@", StringComparison.Ordinal)) { current = null; continue; }
                if (raw.Length == 0 || raw[0] is not ('+' or ' ') || raw.StartsWith("+++", StringComparison.Ordinal)) continue;
                var code = raw[1..];
                if (Regex.IsMatch(code, @"^    (?:public|private|internal|protected)\s")) {
                    var method = Regex.Match(code, @"\b(?<method>[A-Za-z_]\w*)\s*\(");
                    current = method.Success ? file.Path + " :: " + method.Groups["method"].Value : null;
                }
                if (raw[0] != '+' || !GitProgressEvidencePolicy.IsAiSafeDiffLine(raw, file.Path)) continue;
                var route = Regex.Match(code, "\\bMap(?:Get|Post|Put|Patch|Delete)\\s*\\(\\s*\"[^\"]*\"\\s*,\\s*(?<method>[A-Za-z_]\\w*)");
                var parent = route.Success ? file.Path + " :: " + route.Groups["method"].Value : current;
                if (parent is null) continue;
                if (route.Success) result.routes.Add(parent);
                if (!result.parents.TryGetValue((file.Path, raw), out var candidates)) result.parents[(file.Path, raw)] = candidates = [];
                candidates.Add(parent);
            }
        }
        return result;
    }
    public string? SingleParent(IReadOnlyList<ProgressFeatureCitation> citations)
    {
        HashSet<string>? common = null;
        foreach (var c in citations) {
            if (!parents.TryGetValue((c.File, c.Evidence), out var scopes)) continue;
            if (common is null) common = new(scopes); else common.IntersectWith(scopes);
        }
        return common?.Count == 1 ? common.Single() : null;
    }
    public string[] For(IReadOnlyList<ProgressFeatureCitation> citations) => citations
        .Where(c => parents.ContainsKey((c.File, c.Evidence))).SelectMany(c => parents[(c.File, c.Evidence)])
        .Distinct(StringComparer.Ordinal).Take(8).ToArray();
    public bool IsInternalHelper(string? flow) => flow is not null && !routes.Contains(flow) &&
        Regex.IsMatch(flow, @" :: (?:Lock\w*|Actor|Role|Valid\w*|Apply\w*|\w*Projection)$");
}
