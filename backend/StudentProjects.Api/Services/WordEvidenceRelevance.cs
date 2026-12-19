using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StudentProjects.Api.Services;

/// <summary>Operation/source boundaries, not a proof that arbitrary code implements a claim.</summary>
public static class WordEvidenceRelevance
{
    private static bool Has(string value, string pattern) => Regex.IsMatch(value, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static string N(string value) => string.Concat(value.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(c => c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c)));
    private static bool TestFile(string file) => Has(N(file), @"(?:integrationtests|unittests|[/.\\]tests?[/.\\]|\.spec\.|\.test\.|tests?\.(?:cs|ts|js)$)");
    private static HashSet<string> Actions(string value, bool scope = false)
    {
        var s = N(value); var result = new HashSet<string>();
        void Add(string kind, string pattern) { if (Has(s, pattern)) result.Add(kind); }
        Add("unlink", @"go lien ket|xoa lien ket|githubapi\.unlink|repositories\.remove|mapdelete[^\n]*repositories|\bunlink\b|removelink");
        Add("link", @"githubapi\.link\(|repositories\.(?:add|addasync)\(|mappost[^\n]*repositories|\blink\s*:|submit[^\n]*[\""']link[\""']");
        if (!result.Contains("unlink")) Add("link", scope ? @"lien ket" : @"them lien ket|tao lien ket|lien ket thanh cong|gui yeu cau lien ket");
        Add("list", @"danh sach (?:cac )?repositor|liet ke repositor|tai lai danh sach|cap nhat danh sach|githubapi\.list|repositories[^\n]*(?:where|orderby)|mapget[^\n]*projects[^\n]*repositories|task<iresult> list\(");
        Add("commit", @"xem (?:danh sach )?commit|danh sach commit|getcommits|githubapi\.commits|commits\.value|/commits|task<iresult> commits\(|items\s*=\s*commits");
        Add("branch", @"xem (?:danh sach )?nhanh|danh sach nhanh|commits?\s+va\s+(?:nhanh|branches)|getbranches|githubapi\.branches|branches\.value|/branches|task<iresult> branches\(");
        return result;
    }
    public static IReadOnlyList<WordEvidence> Filter(string claim, string? section, IReadOnlyList<WordEvidence> evidence)
    {
        var text = N(claim); var scope = N((section ?? "").Split('›')[0]);
        var test = Has(text, @"kiem thu|test case|unit test|integration test|\[fact\]|\[theory\]") || Has(scope, @"kiem thu|test case|unit test|integration test");
        var files = Regex.Matches(claim, @"[\w.-]+\.(?:cs|vue|tsx?|jsx?|sql|ps1|cjs|json)\b", RegexOptions.IgnoreCase)
            .Select(m => m.Value).ToHashSet(StringComparer.OrdinalIgnoreCase);
        var wanted = Actions(claim); if (wanted.Count == 0) wanted = Actions(scope, scope: true);
        return evidence.Where(e => {
            // A production handler or invocation cannot establish that a test case was added.
            if (test != TestFile(e.File)) return false;
            if (test) return true;
            if (files.Count > 0 && !files.Any(f => e.File.EndsWith('/' + f, StringComparison.OrdinalIgnoreCase) || e.File.Equals(f, StringComparison.OrdinalIgnoreCase))) return false;
            if (wanted.Count == 0) return true;
            var direct = Actions(e.Evidence); if (direct.Count > 0) return direct.Overlaps(wanted);
            var owner = Actions(e.Title, scope: true);
            // Shared permission/save lines need the correct owning operation's report group.
            return owner.Count > 0 && owner.Overlaps(wanted);
        }).ToArray();
    }
}

public sealed record WordClaimFacet(int Id, int SourceId, string SourceText, string Text, string? Section, string? Location);
public static class WordClaimBreakdown
{
    public static IReadOnlyList<WordClaimFacet> Split(IReadOnlyList<WordReportLine> claims)
    {
        var result = new List<WordClaimFacet>();
        foreach (var claim in claims)
        {
            // Split only at explicit sentence/clause boundaries; keep the original source verbatim.
            var text = Regex.Replace(claim.Text, @"^\s*\d+(?:\.\d+)*[.)]\s+", "");
            var parts = Regex.Split(text, @"(?:;\s*|\r?\n+|(?<=[.!?])\s+(?=[A-ZÀ-Ỹ])|,\s+(?=(?:rồi|sau đó|nếu|Nếu|thông báo|tải lại|cập nhật|kiểm tra|lưu|xóa|tìm|ghi nhận|gửi|trả|truy vấn|sắp xếp)\b))")
                .Select(s => s.Trim()).Where(s => s.Length > 0).Distinct(StringComparer.Ordinal).ToArray();
            foreach (var part in parts)
                result.Add(new(result.Count + 1, claim.Id, claim.Text, part, claim.Section, claim.Location));
        }
        if (result.Count is < 1 or > 1000) throw new InvalidDataException("Số ý chi tiết vượt giới hạn đối chiếu; hãy chia báo cáo thành các phần.");
        return result;
    }
}
