using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;
using System.Text.Json.Serialization;

namespace StudentProjects.Api.Services;

public sealed record ProgressFeatureVerification(
    [property: JsonPropertyName("level")] string Level,
    [property: JsonPropertyName("label")] string Label,
    [property: JsonPropertyName("reason")] string Reason,
    [property: JsonPropertyName("supported")] IReadOnlyList<string> Supported,
    [property: JsonPropertyName("missing")] IReadOnlyList<string> Missing,
    [property: JsonPropertyName("version")] string Version = "evidence-levels-v1");

public static partial class GitProgressFeatureReport
{
    private static bool SafeReviewText(string text) => !text.Any(c => char.IsControl(c) && c is not ('\r' or '\n' or '\t')) &&
        GitProgressEvidencePolicy.IsAiSafeDiffLine("+" + text);

    private static ProgressAiFeature ReviewFeature(string name, string summary, IReadOnlyList<ProgressFeatureReportStep> steps, string reason)
    {
        var feature = CreateFeature(name, summary, steps);
        return feature with { Verification = new("red", "Chưa đủ căn cứ xác minh", reason,
            [], ["Cần kiểm tra hoặc viết lại nhận xét theo đúng dòng thay đổi Git."]), VerificationStatus = reason };
    }

    // Explicitly separate review candidates from achievement evidence and downstream scoring.
    public static IReadOnlyList<object> BuildReviews(IEnumerable<ProgressAiFeature> features) =>
        features.GroupBy(f => NormalizeVerification(f.Name + " " + f.Summary)).Select(g => g.First()).Take(40)
            .Select((f, i) => (object)new { title = f.Name, description = f.Summary, area = "Cần kiểm tra lại",
                file = f.Citations.FirstOrDefault()?.File ?? "", evidence = "", featureId = $"RV{i + 1}",
                citations = f.Citations.Select(c => new { file = c.File, evidence = c.Evidence }).ToArray(),
                verification = f.Verification, source = "verification-review" }).ToArray();

    public static ProgressFeatureVerification VerifyFeature(ProgressAiFeature feature,
        IReadOnlyList<ProgressEvidenceReference>? trustedEvidence = null)
    {
        var valid = feature.Citations.Where(c => IsSafeAddedEvidence(new("", c.File, c.Evidence)) &&
            (trustedEvidence is null || trustedEvidence.Any(e => e.File == c.File && e.Evidence == c.Evidence)))
            .DistinctBy(c => (c.File, c.Evidence)).ToArray();
        ProgressFeatureVerification Result(string level, string reason, IEnumerable<string> supported, IEnumerable<string> missing) =>
            new(level, level == "green" ? "Có bằng chứng triển khai" : level == "yellow" ? "Có bằng chứng một phần" : "Chưa đủ căn cứ xác minh",
                reason, supported.Distinct().Take(16).ToArray(), missing.Distinct().Take(16).ToArray());
        if (valid.Length == 0) return Result("red", "Không có dòng Git hợp lệ hỗ trợ nhận xét.", [], ["Cần dòng mã thay đổi phù hợp với công việc được mô tả."]);
        // Template disclaimers are not positive claims that tests passed or were added.
        var positive = Regex.Replace(feature.Name + ". " + feature.Summary,
            @"(?i)(?:chưa có bằng chứng|chưa xác minh|không chứng minh)[^.;]*", "");
        if (!SupportsText(positive, valid) || !SupportsFeatureOperation(feature.Name, positive, valid))
            return Result("red", "Tên hoặc mô tả nhóm không được các dòng Git trích dẫn hỗ trợ.", [], ["Đối chiếu lại đối tượng và hành động trong nhận xét."]);
        var text = NormalizeVerification(positive);
        var code = NormalizeVerification(string.Join("\n", valid.Select(c => c.Evidence[1..])));
        var missing = feature.UnverifiedSteps.Where(detail => !IsOptionalVerificationRequirement(detail, feature.Name)).ToList();
        if (valid.Length != feature.Citations.DistinctBy(c => (c.File, c.Evidence)).Count())
            missing.Add("Một số trích dẫn không hợp lệ hoặc không thuộc dữ liệu đã gửi.");
        foreach (var step in feature.Steps)
            if (!step.Citations.Any(c => valid.Contains(c) && SupportsStepEvidence(step.Detail, c)))
                missing.Add(step.Detail);
        var supported = feature.Steps.Where(s => s.Citations.Any(c => valid.Contains(c) && SupportsStepEvidence(s.Detail, c)))
            .Select(s => s.Detail).ToArray();
        var production = valid.Where(c => IsProductionPath(c.File) && !IsTestPath(c.File) &&
            !c.File.Contains("/Migrations/", StringComparison.OrdinalIgnoreCase) &&
            !Regex.IsMatch(c.File, @"(?i)\.(?:json|sql|ya?ml|csproj|props|targets|md)$")).ToArray();
        var behavior = production.Where(c => Regex.IsMatch(c.Evidence,
            @"(?i)(?:\bawait\b|\bif\s*\(|\breturn\s+|\.\w+\s*\(|@(?:submit|click)|v-model|v-for|\.value\s*=)") &&
            !Regex.IsMatch(c.Evidence, @"(?i)^\+\s*(?:public|private|internal|protected)\s+.*\b(?:Task|IResult|void)\b|\bMap(?:Get|Post|Put|Patch|Delete)\s*\(|\bAdd(?:Scoped|Singleton|Transient|MemoryCache|HttpClient)\s*[<(]")).ToArray();
        if (production.Length == 0)
            return Result("yellow", "Mới có khai báo, giao diện đơn lẻ, mã kiểm thử hoặc cấu hình; chưa đủ căn cứ cho xử lý chức năng.", supported,
                missing.Append("Cần mã xử lý cụ thể; mã kiểm thử không phải kết quả chạy test."));

        // Require evidence for each named action. Missing specialized rules alone do not downgrade verified behavior.
        var gates = new List<(string Pattern, string Description)>();
        void Need(string pattern, string description) => gates.Add((pattern, description));
        bool Has(string pattern) => Regex.IsMatch(text, pattern, RegexOptions.CultureInvariant);
        var frontendOnly = Has(@"giao dien|frontend|bieu mau") && !Has(@"backend|may chu|toan bo|luong") &&
            !production.Any(c => c.File.StartsWith("backend/", StringComparison.OrdinalIgnoreCase));
        var repo = Has(@"repositor|\brepo\b|kho ma nguon");
        var actionName = NormalizeVerification(feature.Name);
        bool Named(string pattern) => Regex.IsMatch(actionName, pattern, RegexOptions.CultureInvariant);
        if (repo && Named(@"go lien ket|xoa lien ket|unlink"))
        {
            Need(frontendOnly ? @"githubapi\.unlink\(" : @"repositories\.remove\(", "Mã xử lý gỡ liên kết repository.");
            if (!frontendOnly) Need(@"savechanges(?:async)?\(", "Lưu thay đổi gỡ liên kết.");
        }
        else if (repo && Named(@"lien ket|\blink\b") && !Named(@"danh sach.*(?:da lien ket|lien ket voi)"))
        {
            Need(frontendOnly ? @"githubapi\.link\(" : @"repositories\.(?:add|addasync)\(", "Mã xử lý thêm liên kết repository.");
            if (!frontendOnly) Need(@"savechanges(?:async)?\(", "Lưu liên kết vào cơ sở dữ liệu.");
        }
        if (repo && Has(@"(?:danh sach|liet ke|list)\s+(?:cac\s+)?repositor|repositor(?:y|ies) list"))
            Need(frontendOnly ? @"githubapi\.list\(" : @"repositories[^\n]*\.(?:where|tolist|select|toarray)", "Mã lấy danh sách repository theo phạm vi yêu cầu.");
        if (Has(@"\bcommits?\b")) Need(frontendOnly ? @"githubapi\.commits\(|commits\.value\s*=" : @"getcommits(?:async)?\(|fetchcommits\(", "Mã lấy commit thực sự, thay vì chỉ khai báo tuyến.");
        if (Has(@"nhanh|\bbranches\b")) Need(frontendOnly ? @"githubapi\.branches\(|branches\.value\s*=" : @"getbranches(?:async)?\(|fetchbranches\(", "Mã lấy danh sách nhánh.");
        if (Has(@"dang nhap|\blogin\b|sign.?in")) Need(@"verifyhashedpassword|passwordhasher\.verify\(|checkpassword|passwordsignin|validatecredentials|authenticateasync", "Mã kiểm tra thông tin đăng nhập.");
        if (Has(@"tao token|cap token|create.*token")) Need(@"createtoken\(|jwtsecuritytoken|jwt\.sign\(", "Mã tạo token theo mô tả.");
        if (Has(@"\bjwt\b")) Need(@"jwtsecuritytoken|signingcredentials|addjwtbearer|jwt\.sign", "Mã tạo hoặc kiểm tra JWT.");
        if (Has(@"phan quyen|authorization|role.based"))
        {
            Need(@"requireauthorization\(|requirerole\(|isinrole\(|canread\(|canmanage\(|claimtypes\.role", "Mã kiểm tra quyền theo phạm vi được mô tả.");
            foreach (var role in new[] { ("sinh vien", "student"), ("giang vien", "lecturer"), ("quan tri vien", "admin") })
                if (Has(role.Item1)) Need(@"\b" + role.Item2 + @"\b", "Bằng chứng cho vai trò " + role.Item1 + ".");
        }
        if (Has(@"cau truc (?:du an|ung dung)|kien truc|architecture") &&
            !Regex.IsMatch(code, @"namespace|\b(?:class|interface)\b|addscoped|addcontrollers|createapp|createrouter|projectreference"))
            missing.Add("Chưa có mã thể hiện thay đổi cấu trúc hoặc kiến trúc ứng dụng theo mô tả.");
        if (Has(@"quan ly (?:du an|do an)"))
        {
            Need(@"db\.projects\.(?:add|remove|update)|projectapi\.(?:create|update|remove)\(", "Thao tác quản lý dự án; projectId trong API khác chưa đủ.");
            if (!frontendOnly) Need(@"savechanges(?:async)?\(", "Lưu thay đổi dữ liệu dự án.");
            missing.Add("Mô tả quản lý dự án còn rộng; cần đối chiếu từng thao tác cụ thể.");
        }
        if (Has(@"quan ly de tai|tao de tai"))
        {
            Need(@"db\.topics\.(?:add|remove|update)|topics?api\.(?:create|update|remove)\(", "Thao tác quản lý đề tài.");
            if (!frontendOnly) Need(@"savechanges(?:async)?\(", "Lưu thay đổi dữ liệu đề tài.");
            if (Has(@"quan ly de tai")) missing.Add("Mô tả quản lý đề tài còn rộng; cần đối chiếu từng thao tác cụ thể.");
        }
        if (Has(@"thong bao|notification")) Need(@"notifications\.add\(|sendnotification\(|queue\(", "Mã tạo hoặc gửi thông báo.");
        if (Has(@"kiem tra|xac minh|validate|validation") && Has(@"deadline|han nop|ngay|quyen"))
            Need(@"\bif\s*\(|\bswitch\s*\(|tryparse|isinrole|canread\(|canmanage\(", "Điều kiện kiểm tra tương ứng.");
        if (Has(@"cap nhat trang thai|thay doi trang thai")) Need(@"\bstatus\s*=(?!=)", "Lệnh thay đổi trạng thái.");
        var matched = gates.Count(g => Regex.IsMatch(code, g.Pattern, RegexOptions.CultureInvariant));
        foreach (var gate in gates.Where(g => !Regex.IsMatch(code, g.Pattern, RegexOptions.CultureInvariant))) missing.Add(gate.Description);
        if (Has(@"frontend|giao dien") && Has(@"backend|may chu") &&
            (!production.Any(c => c.File.StartsWith("frontend/")) || !production.Any(c => c.File.StartsWith("backend/"))))
            missing.Add("Cần bằng chứng ở cả frontend và backend theo mô tả.");
        // A matching route is related evidence, but does not prove its handler.
        var declaredClientAction = frontendOnly && new[] {
            ("go lien ket|xoa lien ket|unlink", "unlink"), ("lien ket|link", "link"),
            ("danh sach|liet ke|list", "list"), ("commits?", "commits"), ("nhanh|branches", "branches")
        }.Any(action => Named(action.Item1) && Regex.IsMatch(code, @"\b" + action.Item2 + @"\s*:"));
        var relatedDeclaration = declaredClientAction || repo && Regex.IsMatch(code, @"map(?:get|post|delete)\([^\n]*repositories") ||
            Has(@"dang nhap|\blogin\b|sign.?in") && Regex.IsMatch(code, @"mapPost\([^\n]*(?:login|sign-in)", RegexOptions.IgnoreCase) ||
            Has(@"commits?") && code.Contains("/commits") || Has(@"nhanh|branches") && code.Contains("/branches");
        if (gates.Count > 0 && matched == 0 && !relatedDeclaration)
            return Result("red", "Các dòng trích dẫn chưa chứng minh hành động chính của chức năng.", supported, missing);
        if (behavior.Length == 0)
            return Result("yellow", "Mới có khai báo hoặc giao diện đơn lẻ; chưa đủ căn cứ cho xử lý chức năng.", supported,
                missing.Append("Cần mã xử lý cụ thể trong phạm vi chức năng."));
        if (missing.Count > 0)
            return Result("yellow", "Có dòng mã liên quan nhưng một số bước hoặc điều kiện vẫn cần kiểm tra thêm.", supported, missing);
        return Result("green", "Có mã xử lý cụ thể và các bước được đối chiếu trong phạm vi mô tả. Chưa xác minh chạy thực tế; chưa có kết quả chạy test để xác nhận pass.", supported, []);
    }

    private static string NormalizeVerification(string text) => string.Concat(text.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark)
        .Select(c => c is 'đ' or 'Đ' ? 'd' : char.ToLowerInvariant(c)));
}
