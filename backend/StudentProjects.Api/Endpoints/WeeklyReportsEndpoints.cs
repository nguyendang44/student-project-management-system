using System.Security.Claims;
using System.Data.Common;
using System.Data;
using System.Xml;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static class WeeklyReportsEndpoints
{
    public static void MapWeeklyReportsEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/v11").RequireAuthorization(p => p.RequireRole("Student", "Lecturer", "Admin"));
        api.MapGet("/projects/{projectId:guid}/weekly-reports", List);
        api.MapPost("/projects/{projectId:guid}/weekly-reports", Submit)
            .RequireAuthorization(p => p.RequireRole("Student"));
        api.MapGet("/weekly-reports/{id:guid}/file", Download);
        api.MapDelete("/weekly-reports/{id:guid}", Delete);
    }

    private static async Task<IResult> List(Guid projectId, ClaimsPrincipal user,
        StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == projectId, ct);
        if (project is null) return Results.NotFound();
        if (!WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
        var query = weekly.Reports.AsNoTracking().Where(x => x.ProjectId == projectId);
        var total = await query.CountAsync(ct);
        // Never load file bytes into a report-history response.
        var items = await query.OrderByDescending(x => x.CreatedAt).ThenByDescending(x => x.Id).Take(100)
            .Select(x => new { x.Id, x.ProjectId, x.StudentUserId, x.GitProgressRunId, x.Title,
                x.WeekStart, x.WeekEnd, x.Summary, x.FileName, x.FileSize, x.CreatedAt }).ToListAsync(ct);
        var ids = items.Select(i => i.Id).ToArray();
        var latest = new Dictionary<Guid, WordComparisonHistory>();
        var comparisonStateKnown = false;
        try {
            var rows = await weekly.Comparisons.AsNoTracking().Where(c => c.WeeklyReportId != null && ids.Contains(c.WeeklyReportId.Value))
                .OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.Id)
                .Select(c => new WordComparisonHistory { Id = c.Id, WeeklyReportId = c.WeeklyReportId, Score = c.Score, CompletedAt = c.CompletedAt }).ToListAsync(ct);
            latest = rows.GroupBy(c => c.WeeklyReportId!.Value).ToDictionary(g => g.Key, g => g.First());
            comparisonStateKnown = true;
        } catch (DbException) { /* Existing uploads stay accessible before the additive history schema is applied. */ }
        return Results.Ok(new { total, items = items.Select(i => new {
            i.Id, i.ProjectId, i.StudentUserId, i.GitProgressRunId, i.Title, i.WeekStart, i.WeekEnd, i.Summary, i.FileName, i.FileSize, i.CreatedAt,
            hasComparison = comparisonStateKnown ? (bool?)latest.ContainsKey(i.Id) : null,
            canDelete = comparisonStateKnown && (user.IsInRole("Admin") || user.IsInRole("Lecturer") ||
                WeeklyReportRules.CanSubmit(project, user) && i.StudentUserId == WeeklyReportRules.Actor(user) && !latest.ContainsKey(i.Id)),
            lastComparisonId = latest.TryGetValue(i.Id, out var c) ? (Guid?)c.Id : null,
            lastComparisonScore = latest.TryGetValue(i.Id, out var score) ? (decimal?)score.Score : null,
            lastComparedAt = latest.TryGetValue(i.Id, out var date) ? (DateTimeOffset?)date.CompletedAt : null }) });
    }

    private static async Task<IResult> Submit(Guid projectId, HttpRequest request, ClaimsPrincipal user,
        StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == projectId, ct);
        if (project is null) return Results.NotFound();
        if (!WeeklyReportRules.CanSubmit(project, user)) return Results.Forbid();
        if (project.Status == StudentProjects.Domain.Enums.ProjectStatus.CANCELLED)
            return Results.Conflict(new { message = "Không thể nộp báo cáo cho đồ án đã hủy." });
        var preferences = await StudentProjects.Api.Configuration.SystemPreferencesStore.Runtime(db,ct);
        var maxMb=preferences.Values.WeeklyReportMaxMb;
        var maxBytes=maxMb*1024*1024;
        var maxRequest = maxBytes + 32 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest)
            return Results.Json(new { message = $"File Word tối đa {maxMb} MB." }, statusCode: 413);
        if (!request.HasFormContentType) return Results.BadRequest(new { message = "Hãy gửi thông tin tuần và một file Word .docx." });
        try
        {
            var form = await request.ReadFormAsync(ct);
            var title = form["title"].ToString().Trim();
            var summary = form["summary"].ToString().Trim();
            if (title.Length is 0 or > 200 || summary.Length > 4000)
                throw new InvalidDataException("Tên báo cáo cần từ 1–200 ký tự; ghi chú tối đa 4.000 ký tự.");
            var dates = WeeklyReportRules.Dates(form["weekStart"].ToString(), form["weekEnd"].ToString());
            Guid? reportId = null;
            var reportValue = form["gitProgressRunId"].ToString();
            if (!string.IsNullOrEmpty(reportValue))
            {
                if (!Guid.TryParse(reportValue, out var parsed) || !await db.GitProgressRuns.AsNoTracking()
                        .AnyAsync(x => x.Id == parsed && x.ProjectId == projectId && x.Status == "COMPLETED", ct))
                    throw new InvalidDataException("Báo cáo Git đính kèm phải đã hoàn tất và thuộc đúng đồ án.");
                reportId = parsed;
            }
            var file = form.Files.GetFile("file");
            if (form.Files.Count != 1 || file is null) throw new InvalidDataException("Chọn đúng một file Word .docx.");
            var bytes = await WeeklyReportRules.ReadWordAsync(file, ct, maxBytes);
            var item = new WeeklyReport {
                ProjectId = projectId, StudentUserId = WeeklyReportRules.Actor(user), GitProgressRunId = reportId,
                Title = title, WeekStart = dates.Start, WeekEnd = dates.End, Summary = summary,
                FileName = WeeklyReportRules.FileName(file.FileName), FileContent = bytes, FileSize = bytes.Length
            };
            weekly.Reports.Add(item);
            await weekly.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/v11/weekly-reports/{item.Id}/file", new {
                item.Id, item.ProjectId, item.StudentUserId, item.GitProgressRunId, item.Title,
                item.WeekStart, item.WeekEnd, item.Summary, item.FileName, item.FileSize, item.CreatedAt
            });
        }
        catch (Exception e) when (e is InvalidDataException or XmlException or ArgumentException)
        {
            return Results.BadRequest(new { message = e is InvalidDataException ? e.Message : "File Word hoặc thông tin báo cáo không hợp lệ." });
        }
        catch (BadHttpRequestException e) when (e.StatusCode == 413)
        {
            return Results.Json(new { message = $"File Word tối đa {maxMb} MB." }, statusCode: 413);
        }
    }

    private static async Task<IResult> Delete(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        try {
            // SQL Server serializes the eligibility check and deletion against concurrent
            // comparison inserts. Tests use the nonrelational provider without a transaction.
            await using var transaction = weekly.Database.IsRelational()
                ? await weekly.Database.BeginTransactionAsync(IsolationLevel.Serializable, ct) : null;
            var item = await weekly.Reports.AsNoTracking().Where(x => x.Id == id)
                .Select(x => new { x.ProjectId, x.StudentUserId }).FirstOrDefaultAsync(ct);
            if (item is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == item.ProjectId, ct);
            if (project is null || !WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
            var canManage = user.IsInRole("Admin") || user.IsInRole("Lecturer") && project.LecturerUserId == WeeklyReportRules.Actor(user);
            if (!canManage && (!WeeklyReportRules.CanSubmit(project, user) || item.StudentUserId != WeeklyReportRules.Actor(user)))
                return Results.Forbid();
            var assessments = await weekly.Comparisons.AsNoTracking().Where(x => x.WeeklyReportId == id).Select(x => x.Id).ToListAsync(ct);
            if (!canManage && assessments.Count > 0) return Results.Conflict(new {
                message = "Bản Word đã có kết quả đối chiếu được lưu. Sinh viên không thể xóa; hãy liên hệ giảng viên." });
            // Preserve historical scores, original text and citations. Only detach the
            // optional file link before removing the submission and binary Word file.
            if (assessments.Count > 0) await WordComparisonAnnotation.CaptureSourceAsync(weekly, assessments, "submitted", ct);
            foreach (var assessmentId in assessments) {
                var history = new WordComparisonHistory { Id = assessmentId };
                weekly.Attach(history);
                weekly.Entry(history).Property(x => x.WeeklyReportId).CurrentValue = null;
                weekly.Entry(history).Property(x => x.WeeklyReportId).IsModified = true;
            }
            if (assessments.Count > 0) await weekly.SaveChangesAsync(ct);
            weekly.Reports.Remove(new WeeklyReport { Id = id });
            await weekly.SaveChangesAsync(ct);
            if (transaction is not null) await transaction.CommitAsync(ct);
            return Results.NoContent();
        }
        catch (Exception e) when (e is DbException or DbUpdateException) {
            return Results.Json(new { message = "Chưa xóa được bản Word. Dữ liệu có thể vừa thay đổi; hãy làm mới và thử lại. Kiểm tra database nếu lỗi tiếp tục." }, statusCode: 409);
        }
    }

    private static async Task<IResult> Download(Guid id, HttpContext http, ClaimsPrincipal user,
        StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var item = await weekly.Reports.AsNoTracking().Where(x => x.Id == id)
            .Select(x => new { x.ProjectId, x.FileName }).FirstOrDefaultAsync(ct);
        if (item is null) return Results.NotFound();
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == item.ProjectId, ct);
        if (project is null) return Results.NotFound();
        if (!WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
        var file = await weekly.Reports.AsNoTracking().Where(x => x.Id == id).Select(x => new { x.FileContent }).FirstOrDefaultAsync(ct);
        if (file is null) return Results.NotFound();
        http.Response.Headers.CacheControl = "no-store";
        http.Response.Headers.XContentTypeOptions = "nosniff";
        return Results.File(file.FileContent, WeeklyReportRules.ContentType, fileDownloadName: item.FileName);
    }
}
