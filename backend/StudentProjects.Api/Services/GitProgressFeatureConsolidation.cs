using System.Text.Json;

namespace StudentProjects.Api.Services;

public sealed record ProgressFeatureStepGroup(string Name, string Summary, IReadOnlyList<string> StepIds);

public static partial class GitProgressFeatureReport
{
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
