using System.Globalization;
using System.Security.Claims;
using System.Text;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Application.Contracts;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static partial class TopicEndpoints
{
    private static async Task<IResult> ListStaffTopics(ClaimsPrincipal user, StudentProjectsDbContext db,
        HttpResponse response, string? search, string? status, int? page, int? pageSize, CancellationToken ct)
    {
        if (!user.IsInRole("Lecturer") && !user.IsInRole("Admin")) return Results.Forbid();
        var current = page ?? 1; var size = pageSize ?? 10;
        if (current is < 1 or > 100000 || size is < 1 or > 100 || search?.Length > 200)
            return Invalid("Bộ lọc hoặc phân trang không hợp lệ.");
        var query = VisibleTopics(db, user);
        if (!string.IsNullOrEmpty(status))
        {
            if (!Enum.TryParse<TopicStatus>(status, out var wanted) || !Enum.IsDefined(wanted)) return Invalid("Trạng thái đề tài không hợp lệ.");
            query = query.Where(t => t.Status == wanted);
        }
        response.Headers.CacheControl = "no-store";
        // Search the complete authorized result before paging, including the proposer, without depending on SQL collation.
        var rows = await ProjectTopics(db, query).ToListAsync(ct);
        var terms = NormalizeTopicSearch(search ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries);
        var found = rows.Where(t => terms.All(term => NormalizeTopicSearch(t.Title + " " + t.ProposedBy).Contains(term)))
            .ToArray();
        return Results.Ok(new TopicPage(found.Skip((current - 1) * size).Take(size).ToList(), found.Length, current, size));
    }

    private static string NormalizeTopicSearch(string value) => new string(value.Normalize(NormalizationForm.FormD)
        .Where(c => CharUnicodeInfo.GetUnicodeCategory(c) != UnicodeCategory.NonSpacingMark).ToArray())
        .Replace('đ', 'd').Replace('Đ', 'D').ToLowerInvariant().Trim();
}
