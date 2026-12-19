using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace StudentProjects.Api.Services;

/// <summary>Conservative domain checks for report claims, separate from Milestone scoring.</summary>
internal static class GitProgressWordSupport
{
    private sealed record Requirement(string Pattern, string Related);
    private static List<Requirement> Requirements(string text)
    {
        var claim = Normalize(text); var requirements = new List<Requirement>();
        bool Has(string pattern) => Match(claim, pattern);
        void Need(string pattern, string related) => requirements.Add(new(pattern, related));
        var uiOnly = Has("giao dien|frontend|bieu mau") && !Has(@"backend|\bapi\b\s+(?:tra|luu|ghi|kiem tra)|may chu|luong");
        if (Has(@"(?:chuc nang|luong|them|tao|xay dung|hien thuc).*dang nhap|\blogin\b|sign.in")) Need("verifyhashedpassword|passwordhasher\\.verify|checkpassword|passwordsignin|validatecredentials|authenticate", "login|sign.in|credential|password");
        if (Has(@"\bjwt\b")) Need("addjwtbearer|jwtsecuritytoken|tokenvalidationparameters|signingcredentials|jwt\\.sign", "jwt|bearer");
        if (Has("repositor|github|kho ma nguon"))
        {
            if (Has("go lien ket|xoa lien ket|unlink"))
            { Need(uiOnly ? @"githubapi\.unlink\(" : @"repositories\.remove\(", @"mapdelete[^\n]*repositories|unlink"); if (!uiOnly) Need(@"savechanges(?:async)?\(", @"mapdelete[^\n]*repositories|unlink"); }
            else if (Has(@"(?:them |tao |bo sung |xay dung |hien thuc |^)lien ket|chuc nang lien ket|thao tac lien ket"))
            { Need(uiOnly ? @"githubapi\.link\(" : @"repositories\.(?:add|addasync)\(", @"mappost[^\n]*repositories|githubapi\.link\(|\blink\s*:"); if (!uiOnly) Need(@"savechanges(?:async)?\(", @"mappost[^\n]*repositories|\blink\b"); }
            if (Has(@"danh sach (?:cac )?repositor|liet ke repositor"))
                Need(uiOnly ? @"githubapi\.list\(|\blist\s*:" : @"repositories[^\n]*\.(?:where|tolist|select)", @"mapget[^\n]*projects[^\n]*repositories|githubapi\.list\(");
        }
        if (Has(@"\bcommits?\b")) Need(uiOnly ? @"githubapi\.commits\(|commits\.value\s*=" : @"getcommits|fetchcommits", @"/commits|\bcommits\s*:");
        if (Has(@"\bnhanh\b|\bbranches\b")) Need(uiOnly ? @"githubapi\.branches\(|branches\.value\s*=" : @"getbranches|fetchbranches", @"/branches|\bbranches\s*:");
        if (Has("quan ly (do an|du an)")) Need(@"db\.projects\b|projectapi\.", @"/projects[\""']|projectapi\.");
        if (Has("quan ly de tai")) Need(@"db\.topics\b|topics?api\.", @"/topics|topics?api\.");
        if (Has(@"\bquyen\b|sinh vien.*phu trach")) Need("canread|canmanage|requireauthorization|authorize|isinrole|roleid|studentuserid|lectureruserid|forbid", "canread|canmanage|forbid|authorize");
        if (Has(@"\b404\b|notfound")) Need("notfound|not_found|status404", "notfound");
        if (Has(@"\b403\b|forbidden")) Need("forbid|status403", "forbid");
        if (Has(@"\b409\b|conflict")) Need("conflict|status409", "conflict");
        if (Has(@"\b204\b|nocontent")) Need("nocontent|status204", "nocontent");
        if (Has(@"\b201\b")) Need("results.created|status201", "results.created");
        if (Has(@"\b200\b")) Need("results.ok|status200", "results.ok");
        if (Has("sap xep|moi nhat truoc")) Need("orderby|sort\\(|sortby", "orderby|sort");
        if (Has("audit|ghi nhan thao tac")) Need("audit|logevent|logactivity", "audit");
        if (Has("tai lai danh sach|lam moi danh sach")) Need("githubapi.list|load|refresh", "githubapi.list|load|refresh");
        if (Has("thong bao")) Need("message|notice|toast|alert|success|error", "message|notice|toast|alert|success|error");
        if (Has("cache|bo nho dem|luu tam")) Need(@"trygetvalue|memorycache|cache\.(?:set|get|try)|cacheentry", @"getcommits|getbranches|getrepository");
        if (Has("https")) Need(@"https|urischemehttps|scheme", @"tryparse");
        if (Has("query|fragment|thong tin dang nhap") && Has("url|duong dan|github")) Need(@"query|fragment|userinfo", @"tryparse");
        if (Has("kiem thu|test case")) Need(@"assert\.|public\s+(?:async\s+)?task|\bit\(|\btest\(", @"test|spec");
        return requirements;
    }
    public static IReadOnlyList<WordEvidence> Select(string claim, IReadOnlyList<WordEvidence> evidence)
    {
        var requirements = Requirements(claim);
        return requirements.Select(r => evidence.FirstOrDefault(e => Match(Normalize(e.Evidence), r.Pattern))).OfType<WordEvidence>()
            .Concat(evidence).DistinctBy(e => e.Id).Take(12).ToArray();
    }
    public static WordComparisonRow Validate(WordComparisonRow row)
    {
        var filtered = WordEvidenceRelevance.Filter(row.Claim, row.Section, row.Evidence);
        row = row with { Evidence = filtered };
        var testClaim = Match(Normalize(row.Claim + " " + (row.Section ?? "").Split('›')[0]), "kiem thu|test case|unit test|integration test");
        if (row.Status == "missing" || filtered.Count == 0)
            return row with { Status = "missing", Evidence = [], Reason = filtered.Count == 0
                ? "Chưa có dòng Git phù hợp với thao tác/loại bằng chứng. Các dòng gán chéo chức năng không được dùng."
                : "AI chưa tìm thấy dòng Git hỗ trợ ý này." };
        var requirements = testClaim ? new List<Requirement>() : Requirements(row.Claim);
        if (testClaim && Match(Normalize(row.Claim), "assert|doi chieu.*status"))
            requirements.Add(new(@"assert\.|expect\(", "public.*task|test|spec"));
        var code = Normalize(string.Join("\n", filtered.Select(e => e.Evidence)));
        var matched = requirements.Count(r => Match(code, r.Pattern));
        var status = row.Status;
        if (matched != requirements.Count)
            status = matched > 0 || requirements.Any(r => Match(code, r.Related)) ? "partial" : "missing";
        return row with { Status = status, Evidence = status == "missing" ? [] : filtered,
            Reason = status == "full" ? "Các dòng Git được dẫn hỗ trợ ý này trong phạm vi báo cáo đã chọn; chưa xác nhận chạy thực tế."
                : status == "partial" ? "Có dòng Git liên quan, nhưng chưa đủ căn cứ cho tất cả điều kiện/hành động trong ý này."
                : "Các dòng còn lại chưa chứng minh được hành động/điều kiện mà ý này yêu cầu." };
    }
    private static bool Match(string text, string pattern) => Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(100));
    private static string Normalize(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(c => c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c)));
}
