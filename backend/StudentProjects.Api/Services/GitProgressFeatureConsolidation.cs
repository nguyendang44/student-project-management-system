using System.Text.Json;

namespace StudentProjects.Api.Services;

public sealed record ProgressFeatureStepGroup(string Name, string Summary, IReadOnlyList<string> StepIds);

public static partial class GitProgressFeatureReport
{
    // Bundle IDs refer to whole already-screened features. The model never
    // rewrites their implementation steps or source citations during a merge.
    public static IReadOnlyList<ProgressAiFeature>? ConsolidateBundles(IReadOnlyList<ProgressAiFeature> features,
        IReadOnlyList<ProgressFeatureBundleGroup> groups) => ConsolidateBundles(features, groups, out _);

    public static IReadOnlyList<ProgressFeatureBundleGroup> BundleSelection(IReadOnlyList<ProgressAiFeature> features,
        IReadOnlyList<string> mergeWith)
    {
        var allowed = Enumerable.Range(1, features.Count - 1).Select(i => $"F{i}").ToHashSet(StringComparer.Ordinal);
        if (mergeWith.Any(id => !allowed.Contains(id))) throw new ProgressGroupingAssignmentException("unknown-id");
        if (mergeWith.Distinct(StringComparer.Ordinal).Count() != mergeWith.Count) throw new ProgressGroupingAssignmentException("duplicate-id");
        var selected = mergeWith.ToHashSet(StringComparer.Ordinal);
        // A prior v1 rename may equal a later incoming name. Apply the same
        // exact-name deduplication already used by Merge, instead of making
        // two valid original labels fail the new selection protocol forever.
        static string Key(string name) => System.Text.RegularExpressions.Regex.Replace(name, @"[^\p{L}\p{N}]+", " ").Trim();
        var incomingName = Key(features[^1].Name);
        for (var i = 0; i < features.Count - 1; i++)
            if (StringComparer.OrdinalIgnoreCase.Equals(Key(features[i].Name), incomingName)) selected.Add($"F{i + 1}");
        var joined = new List<string>(); var groups = new List<ProgressFeatureBundleGroup>();
        for (var i = 0; i < features.Count - 1; i++) {
            var id = $"F{i + 1}";
            if (selected.Contains(id)) joined.Add(id);
            else groups.Add(new(features[i].Name, features[i].Summary, [id]));
        }
        joined.Add($"F{features.Count}");
        var canonical = joined.Count > 1 ? features[int.Parse(joined[0][1..]) - 1] : features[^1];
        groups.Add(new(canonical.Name, canonical.Summary, joined));
        return groups;
    }

    public static IReadOnlyList<ProgressAiFeature>? ConsolidateBundles(IReadOnlyList<ProgressAiFeature> features,
        IReadOnlyList<ProgressFeatureBundleGroup> groups, out string? rejection)
    {
        rejection = null;
        var index = features.Select((f, i) => (Id: $"F{i + 1}", Feature: f)).ToDictionary(x => x.Id, x => x.Feature);
        var assigned = groups.SelectMany(g => g.FeatureIds).ToArray();
        if (groups.Count == 0) { rejection = "empty-assignment"; return null; }
        if (assigned.Any(id => !index.ContainsKey(id))) { rejection = "unknown-id"; return null; }
        if (assigned.Distinct(StringComparer.Ordinal).Count() != assigned.Length) { rejection = "duplicate-id"; return null; }
        if (assigned.Length != index.Count) { rejection = "missing-id"; return null; }
        var output = new List<ProgressAiFeature>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups) {
            if (group.FeatureIds.Count > 1 && !group.FeatureIds.Contains($"F{features.Count}")) { rejection = "changed-prior-groups"; return null; }
            if (group.FeatureIds.Count == 1) {
                var original = index[group.FeatureIds[0]];
                if (!names.Add(original.Name)) { rejection = "duplicate-name"; return null; }
                output.Add(original); continue;
            }
            var selected = group.FeatureIds.Select(id => index[id]).ToArray();
            // Clear, distinct user operations must not disappear inside a
            // generic management label merely because they share a code file.
            var goals = selected.Select(f => BundleGoal(f.Name)).Where(x => x.Length > 0).Distinct().ToArray();
            if (goals.Length > 1) { rejection = "different-objectives"; return null; }
            var steps = selected.SelectMany(f => f.Steps).DistinctBy(s => s.Detail + System.Text.Json.JsonSerializer.Serialize(s.Citations)).ToArray();
            var citations = steps.SelectMany(s => s.Citations).DistinctBy(c => (c.File, c.Evidence)).ToArray();
            var name = Clean(group.Name, 100); var summary = Clean(group.Summary, 320);
            if (goals.Length == 1 && BundleGoal(name) != goals[0]) { rejection = "changed-objective"; return null; }
            if (name.Length < 4 || summary.Length < 25 || !names.Add(name)) { rejection = "invalid-label"; return null; }
            if (!SafeReviewText(name) || !SafeReviewText(summary) || CompletionClaim.IsMatch(name + " " + summary)) { rejection = "unsafe-label"; return null; }
            if (!SupportsText(name + ". " + summary, citations) || !SupportsFeatureOperation(name, summary, citations)) { rejection = "unsupported-label"; return null; }
            var feature = CreateFeature(name, summary, steps, selected.SelectMany(f => f.UnverifiedSteps).Distinct().ToArray());
            if (feature.Verification?.Level == "red") { rejection = "verification-rejected"; return null; }
            output.Add(feature);
        }
        return output;
    }

    private static string BundleGoal(string name)
    {
        var text = NormalizeVerification(name);
        var operation = System.Text.RegularExpressions.Regex.IsMatch(text, @"tai xuong|download") ? "download" :
            System.Text.RegularExpressions.Regex.IsMatch(text, @"di chuyen|\bmove\b") ? "move" :
            System.Text.RegularExpressions.Regex.IsMatch(text, @"sao chep|\bclone\b|\bcopy\b") ? "clone" : "";
        if (operation.Length == 0) return "";
        var target = System.Text.RegularExpressions.Regex.IsMatch(text, @"tai lieu|document|tep tin|\bfile\b") ? "document" :
            System.Text.RegularExpressions.Regex.IsMatch(text, @"thu muc|\bfolder\b") ? "folder" :
            System.Text.RegularExpressions.Regex.IsMatch(text, @"workspace|khong gian") ? "workspace" : "";
        return operation + ":" + target;
    }

    public static IReadOnlyList<(string Id, ProgressFeatureReportStep Step)> ConsolidationSteps(IReadOnlyList<ProgressAiFeature> features) =>
        features.SelectMany(f => f.Steps).DistinctBy(s => s.Detail + JsonSerializer.Serialize(s.Citations))
            .Select((s, i) => ($"S{i + 1}", s)).ToArray();

    // The model can regroup only existing screened steps. Every step must appear
    // exactly once; an invented ID, omitted step or duplicate assignment rejects
    // the consolidation without losing the original findings.
    public static IReadOnlyList<ProgressAiFeature>? Consolidate(IReadOnlyList<ProgressAiFeature> features,
        IReadOnlyList<ProgressFeatureStepGroup> groups)
    {
        var steps = ConsolidationSteps(features).ToDictionary(x => x.Id, x => x.Step);
        var assigned = groups.SelectMany(g => g.StepIds).ToArray();
        if (groups.Count == 0 || assigned.Length != steps.Count ||
            assigned.Distinct(StringComparer.Ordinal).Count() != assigned.Length || assigned.Any(id => !steps.ContainsKey(id))) return null;
        var result = new List<ProgressAiFeature>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (var group in groups)
        {
            var name = Clean(group.Name, 100);
            var summary = Clean(group.Summary, 320);
            var selected = group.StepIds.Select(id => steps[id]).ToArray();
            var citations = selected.SelectMany(s => s.Citations).DistinctBy(c => (c.File, c.Evidence)).ToArray();
            if (name.Length < 4 || summary.Length < 25 || !names.Add(name) ||
                !SafeReviewText(name) || !SafeReviewText(summary) || CompletionClaim.IsMatch(name + " " + summary) ||
                !SupportsText(name + ". " + summary, citations) || !SupportsFeatureOperation(name, summary, citations)) return null;
            var missing = features.Where(f => f.Steps.Any(s => selected.Any(t => t.Detail == s.Detail &&
                t.Citations.SequenceEqual(s.Citations)))).SelectMany(f => f.UnverifiedSteps).Distinct().ToArray();
            result.Add(CreateFeature(name, summary, selected, missing));
        }
        return result;

    }

    public static IReadOnlyList<ProgressAiFeature> BuildSupportingWork(IReadOnlyList<ProgressEvidenceReference> evidence)
    {
        var lines = evidence.Where(e => GitProgressInputPolicy.IsSupportingPath(e.File) && IsSafeAddedEvidence(e))
            .DistinctBy(e => (e.File, e.Evidence)).ToArray();
        if (lines.Length == 0) return [];
        var steps = lines.GroupBy(e => e.File.Contains("/components/ui/", StringComparison.OrdinalIgnoreCase)
                ? "Điều chỉnh các thành phần giao diện dùng chung."
                : e.File.Contains("/Migrations/", StringComparison.OrdinalIgnoreCase)
                    ? "Bổ sung thay đổi cấu trúc dữ liệu trong tệp nâng cấp."
                    : "Điều chỉnh cấu hình, định dạng hoặc tài liệu hỗ trợ ứng dụng.")
            .Select(g => new ProgressFeatureReportStep(g.Key,
                g.Select(e => new ProgressFeatureCitation(e.File, e.Evidence)).ToArray())).ToArray();
        var feature = CreateFeature("Các bổ sung và thay đổi nhỏ",
            "Các thay đổi giao diện dùng chung, dữ liệu hoặc cấu hình hỗ trợ; không tách từng thành phần thành chức năng nghiệp vụ.", steps);
        return [feature with { Verification = new("yellow", "Có bằng chứng một phần",
            "Đây là nhóm thay đổi hỗ trợ, có dòng Git đối chiếu; không xác nhận chức năng chạy đúng hoặc test pass.",
            steps.Select(s => s.Detail).ToArray(), ["Chưa có kết quả chạy kiểm thử thực tế."]) }];
    }
}
