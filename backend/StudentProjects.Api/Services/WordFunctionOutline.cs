using System.Text.RegularExpressions;
namespace StudentProjects.Api.Services;

/// <summary>Preserve explicit main sections; nested Input/Output/workflow are context, not functions.</summary>
public static class WordFunctionOutline
{
    public static string? Owner(string? section) => (section ?? "").Split('›').Select(s => s.Trim())
        .FirstOrDefault(s => Regex.IsMatch(s, @"^\d+\s*\.?\s+\S") && s.Length <= 120);
    public static string? Owner(WordDocumentItem item) => item.MainSection ?? Owner(item.Section);
    public static IReadOnlyList<WordReportedFunction>? Build(IReadOnlyList<WordDocumentItem> items)
    {
        var work = items.Where(i => i.Kind == "work").ToArray();
        if (work.Length == 0 || work.Any(i => Owner(i) is null)) return null;
        bool NonWork(string title) => Regex.IsMatch(title,
            @"(?i)^(?:\d+[.)]?\s*)?(?:phạm vi|kế hoạch|công việc tiếp theo|dự kiến|tuần sau|giới thiệu|tổng quan|mục lục|thông tin chung|tài liệu tham khảo|kết luận)\b");
        var explicitOwners = items.Where(i => i.MainSection is not null).Select(i => i.MainSection!)
            .Where(title => !NonWork(title)).Distinct(StringComparer.Ordinal).ToArray();
        // Every explicitly declared function section is retained, even if its
        // introduction/support paragraphs were classified as context.
        var owners = explicitOwners.Length > 0 ? explicitOwners : work.Select(i => Owner(i)!)
            .Where(title => !NonWork(title)).Distinct(StringComparer.Ordinal).ToArray();
        if (owners.Length == 0) return null;
        owners = items.Select(Owner).OfType<string>().Where(owners.Contains).Distinct().ToArray();
        return owners.Select((title, index) => new WordReportedFunction(index + 1,
            Regex.Replace(title, @"^\d+\s*\.?\s+", ""),
            items.Where(i => i.Kind != "plan" && Owner(i) == title).Select(i => i.Id).ToArray(),
            Regex.IsMatch(title, @"(?i)sửa đổi nhỏ|thay đổi nhỏ|hỗ trợ triển khai|bổ sung khác") ? "support" : "function")).ToArray();
    }
}
