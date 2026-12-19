using System.Text.RegularExpressions;

namespace StudentProjects.Api.Services;

public static partial class GitProgressFeatureReport
{
    public static bool IsTechnicalFragment(ProgressAiFeature f)
    {
        if (f.Citations.Any(c => IsTestPath(c.File))) return false;
        var name = NormalizeVerification(f.Name);
        if (name.StartsWith("kiem tra", StringComparison.Ordinal) && f.Citations.Any(c =>
            Regex.IsMatch(c.Evidence, @"\bMap(?:Get|Post|Put|Patch|Delete)\s*\(|@click=|@submit|\bIResult>\s+\w+\s*\("))) return false;
        return Regex.IsMatch(name, @"^(?:kiem tra(?: xem)?\b|bat dau giao dich\b|bo sung join\b|bo sung sap xep\b|cap nhat chi muc\b|bo sung (?:cac )?truong\b|them (?:cac )?truong\b|bo sung (?:cac )?bien\b|bo sung trang thai\b|xu ly loi va ket thuc tai\b|cap nhat cau truc bang\b)") ||
            (Regex.IsMatch(name, @"^cap nhat giao dien") && f.Citations.All(c => Regex.IsMatch(c.Evidence, @"\b(?:ref|interface|type|const|let)\b|^[+]\s*\w+\s*[?:]")));
    }

    public static (IReadOnlyList<ProgressAiFeature> Business, IReadOnlyList<ProgressAiFeature> Support) CollapseTechnicalFragments(
        IReadOnlyList<ProgressAiFeature> features, GitProgressFlowHints hints)
    {
        bool Technical(ProgressAiFeature f) => IsTechnicalFragment(f) || hints.IsInternalHelper(hints.SingleParent(f.Citations));
        var business = new List<ProgressAiFeature>();
        foreach (var original in features.Where(f => !Technical(f))) {
            var flow = hints.SingleParent(original.Citations);
            var same = flow is null ? -1 : business.FindIndex(f => hints.SingleParent(f.Citations) == flow);
            if (same < 0) { business.Add(original); continue; }
            var prior = business[same];
            var combined = CreateFeature(prior.Name, prior.Summary,
                prior.Steps.Concat(original.Steps).DistinctBy(s => s.Detail + System.Text.Json.JsonSerializer.Serialize(s.Citations)).ToArray(),
                prior.UnverifiedSteps.Concat(original.UnverifiedSteps).Distinct().ToArray());
            if (combined.Verification?.Level != "red") business[same] = combined;
            else business.Add(original);
        }
        var remaining = new List<ProgressAiFeature>();
        foreach (var detail in features.Where(Technical)) {
            var flow = hints.SingleParent(detail.Citations);
            var candidates = flow is null ? [] : business.Select((f, i) => (f, i))
                .Where(x => hints.SingleParent(x.f.Citations) == flow).ToArray();
            if (candidates.Length == 1) {
                var original = candidates[0].f;
                var merged = CreateFeature(original.Name, original.Summary,
                    original.Steps.Concat(detail.Steps).DistinctBy(s => s.Detail + System.Text.Json.JsonSerializer.Serialize(s.Citations)).ToArray(),
                    original.UnverifiedSteps.Concat(detail.UnverifiedSteps).Distinct().ToArray());
                if (merged.Verification?.Level != "red") { business[candidates[0].i] = merged; continue; }
            }
            remaining.Add(detail);
        }
        if (remaining.Count == 0) return (business, []);
        var steps = remaining.SelectMany(f => f.Steps).DistinctBy(s => s.Detail + System.Text.Json.JsonSerializer.Serialize(s.Citations)).ToArray();
        var support = CreateFeature("Các bổ sung và thay đổi nhỏ",
            "Các kiểm tra nội bộ, xử lý lỗi, thay đổi cấu trúc dữ liệu và chi tiết hỗ trợ chưa đủ ngữ cảnh để gắn chắc chắn vào một chức năng chính.", steps);
        support = support with { Verification = new("yellow", "Có bằng chứng một phần",
            "Có dòng Git cho các chi tiết hỗ trợ; không tính từng điều kiện, giao dịch hoặc chỉ mục là chức năng riêng.",
            steps.Select(s => s.Detail).ToArray(), ["Cần kiểm tra ngữ cảnh của các chi tiết chưa gắn được với luồng chức năng."]) };
        return (business, [support]);
    }

    public static IReadOnlyList<ProgressAiFeature> MergeSupportGroups(IReadOnlyList<ProgressAiFeature> groups)
    {
        if (groups.Count < 2) return groups;
        var combined = Merge(groups).Single();
        return [combined with { Verification = new("yellow", "Có bằng chứng một phần",
            "Nhóm chi tiết hỗ trợ có dòng Git; không tách từng kiểm tra, chỉ mục hoặc thành phần dùng chung thành chức năng riêng.",
            combined.Steps.Select(s => s.Detail).ToArray(), groups.SelectMany(f => f.Verification?.Missing ?? []).Distinct().ToArray()) }];
    }
}
