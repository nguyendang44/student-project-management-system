using System.Data.Common;
using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static class WordComparisonHistoryEndpoints
{
    public sealed record RenameInput(string? Title);
    public sealed record SaveInput(string SelectionToken, IReadOnlyList<string> Receipts);
    public static void MapWordComparisonHistoryEndpoints(this IEndpointRouteBuilder app)
    {
        app.MapWordComparisonNoteEndpoints();
        var api = app.MapGroup("/api/v1/v11").RequireAuthorization(p => p.RequireRole("Student", "Lecturer", "Admin"));
        api.MapGet("/projects/{projectId:guid}/word-comparisons", List);
        api.MapGet("/word-comparisons/{id:guid}", Get);
        api.MapPatch("/word-comparisons/{id:guid}", Rename).RequireAuthorization(p => p.RequireRole("Lecturer", "Admin"));
        api.MapDelete("/word-comparisons/{id:guid}", Delete).RequireAuthorization(p => p.RequireRole("Lecturer", "Admin"));
        api.MapPost("/word-comparisons", Save).RequireAuthorization(p => p.RequireRole("Lecturer"));
    }
    private static async Task<IResult> List(Guid projectId, ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return Results.NotFound();
        if (!WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
        var canDelete = user.IsInRole("Admin") || user.IsInRole("Lecturer") && project.LecturerUserId == WeeklyReportRules.Actor(user);
        try {
            var query = weekly.Comparisons.AsNoTracking().Where(c => c.ProjectId == projectId);
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.Id).Take(100)
                .Select(c => new { c.Id, c.ProjectId, c.WeeklyReportId, c.GitProgressRunId, c.FileName, c.Title,
                    c.ActorName, c.BaseSha, c.HeadSha, c.ModelName, c.RuleVersion, c.CreatedAt, c.CompletedAt,
                    c.Score, c.Full, c.Partial, c.Missing, canDelete, canRename = canDelete }).ToListAsync(ct);
            var runIds = items.Select(c => c.GitProgressRunId).ToArray();
            var repositories = await (from run in db.GitProgressRuns.AsNoTracking()
                join repository in db.Repositories.AsNoTracking() on run.RepositoryLinkId equals repository.Id
                where run.ProjectId == projectId && repository.ProjectId == projectId && runIds.Contains(run.Id)
                select new { RunId = run.Id, RepositoryId = repository.Id, repository.RepositoryUrl }).ToListAsync(ct);
            return Results.Ok(new { items, total, repositories });
        }
        catch (DbException) { return SchemaMissing(); }
    }
    private static async Task<IResult> Get(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        try {
            var projectId = await weekly.Comparisons.AsNoTracking().Where(c => c.Id == id).Select(c => (Guid?)c.ProjectId).FirstOrDefaultAsync(ct);
            if (projectId is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null || !WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
            var row = await weekly.Comparisons.AsNoTracking().FirstOrDefaultAsync(c => c.Id == id, ct);
            if (row is null) return Results.NotFound();
            return Results.Ok(new { row.Id, row.ProjectId, row.WeeklyReportId, row.FileName, row.Title, row.FileHash,
                row.ActorName, row.GitProgressRunId, row.BaseSha, row.HeadSha, row.ModelName, row.RuleVersion,
                row.CreatedAt, row.CompletedAt, row.Score, row.Full, row.Partial, row.Missing,
                selection = JsonSerializer.Deserialize<WordFunctionSelection>(row.SelectionJson, WordComparisonProofs.Json),
                result = JsonSerializer.Deserialize<WordComparisonResult>(row.ResultJson, WordComparisonProofs.Json) });
        }
        catch (DbException) { return SchemaMissing(); }
    }
    private static async Task<IResult> Rename(Guid id, RenameInput input, ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var title = input.Title?.Trim();
        if (string.IsNullOrWhiteSpace(title) || title.Length > 200 || title.Any(char.IsControl))
            return Results.BadRequest(new { message = "Tên kết quả phải có từ 1 đến 200 ký tự, không chứa ký tự điều khiển." });
        try {
            var metadata = await weekly.Comparisons.AsNoTracking().Where(c => c.Id == id)
                .Select(c => new { c.ProjectId }).FirstOrDefaultAsync(ct);
            if (metadata is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == metadata.ProjectId, ct);
            if (project is null || !user.IsInRole("Admin") &&
                (!user.IsInRole("Lecturer") || project.LecturerUserId != WeeklyReportRules.Actor(user)))
                return Results.Forbid();
            // Only the display title is mutable; never overwrite the saved evidence or score.
            var row = new WordComparisonHistory { Id = id, Title = title };
            weekly.Attach(row);
            weekly.Entry(row).Property(c => c.Title).IsModified = true;
            await weekly.SaveChangesAsync(ct);
            return Results.Ok(new { row.Id, row.Title });
        }
        catch (DbUpdateConcurrencyException) { return Results.NotFound(); }
        catch (Exception e) when (e is DbException or DbUpdateException) { return SchemaMissing(); }
    }

    private static async Task<IResult> Delete(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        try {
            // Authorize using metadata; never load the Word/result JSON just to delete a snapshot.
            var projectId = await weekly.Comparisons.AsNoTracking().Where(c => c.Id == id)
                .Select(c => (Guid?)c.ProjectId).FirstOrDefaultAsync(ct);
            if (projectId is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
            if (project is null || !user.IsInRole("Admin") &&
                (!user.IsInRole("Lecturer") || project.LecturerUserId != WeeklyReportRules.Actor(user)))
                return Results.Forbid();
            try { if (await WordComparisonAnnotation.AvailableAsync(weekly, ct)) weekly.Annotations.RemoveRange(await weekly.Annotations.Where(a => a.ComparisonId == id).ToListAsync(ct)); }
            catch (DbException) { /* The optional annotation table has not been installed. */ }
            weekly.Comparisons.Remove(new WordComparisonHistory { Id = id });
            await weekly.SaveChangesAsync(ct);
            // Latest percentage and student file-delete eligibility are derived from
            // remaining comparisons on the next GET. The original Word is untouched.
            return Results.NoContent();
        }
        catch (DbUpdateConcurrencyException) { return Results.NotFound(); }
        catch (Exception e) when (e is DbException or DbUpdateException) {
            return Results.Json(new { message = "Chưa xóa được kết quả đối chiếu. Hãy làm mới lịch sử và thử lại; kiểm tra database nếu lỗi tiếp tục." }, statusCode: 409);
        }
    }

    private static async Task<IResult> Save(HttpRequest request, ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, IConfiguration config, CancellationToken ct)
    {
        const int maxRequest = 32 * 1024 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest) return Results.BadRequest(new { message = "Kết quả quá lớn để lưu; hãy chia báo cáo thành các phần." });
        WordSelectionTicket ticket; WordComparisonResult result;
        try {
            var input = await request.ReadFromJsonAsync<SaveInput>(ct) ?? throw WordComparisonProofs.Invalid();
            ticket = WordComparisonProofs.Read<WordSelectionTicket>(input.SelectionToken, "selection", config);
            WordComparisonProofs.Check(ticket, ticket.RunId, WeeklyReportRules.Actor(user));
            result = WordComparisonProofs.Complete(ticket, input.Receipts, config);
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException)
        { return Results.BadRequest(new { message = "Kết quả chưa đủ hoặc chứng thực lượt đối chiếu không hợp lệ. Chưa lưu tỷ lệ mới." }); }
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == ticket.ProjectId, ct);
        if (project is null || project.LecturerUserId != WeeklyReportRules.Actor(user)) return Results.Forbid();
        if (!await db.GitProgressRuns.AnyAsync(r => r.Id == ticket.RunId && r.ProjectId == ticket.ProjectId && r.Status == "COMPLETED", ct))
            return Results.Conflict(new { message = "Báo cáo Git không còn hợp lệ để lưu kết quả." });
        var gitReport = await db.GitProgressRuns.AsNoTracking().SingleAsync(r => r.Id == ticket.RunId, ct);
        if (!GitProgressCoverage.HasWordEvidence(gitReport.EvidenceJson))
            return Results.Conflict(new { message = GitProgressCoverage.NoWordEvidence });
        result = GitProgressCoverage.AnnotateWord(result, gitReport);
        try {
            var existing = await weekly.Comparisons.AsNoTracking().FirstOrDefaultAsync(c => c.Id == ticket.Id, ct);
            if (existing is not null) return Results.Ok(new { existing.Id, existing.Score, existing.CompletedAt });
            if (ticket.WeeklyReportId is Guid weeklyId && !await weekly.Reports.AsNoTracking()
                .AnyAsync(w => w.Id == weeklyId && w.ProjectId == ticket.ProjectId, ct))
                return Results.Conflict(new { message = "Bản Word đã bị xóa. Chưa lưu kết quả mới; hãy chọn lại bản nộp đang có." });
            var row = new WordComparisonHistory { Id = ticket.Id, ProjectId = ticket.ProjectId, WeeklyReportId = ticket.WeeklyReportId,
                GitProgressRunId = ticket.RunId, ActorUserId = ticket.ActorId,
                ActorName = await db.Users.Where(u => u.Id == ticket.ActorId).Select(u => u.FullName).FirstAsync(ct),
                FileName = ticket.FileName, FileHash = ticket.FileHash, BaseSha = ticket.BaseSha, HeadSha = ticket.HeadSha,
                ModelName = ticket.Model, RuleVersion = ticket.Rule, CreatedAt = ticket.CreatedAt, CompletedAt = DateTimeOffset.UtcNow,
                Score = result.Score, Full = result.Full, Partial = result.Partial, Missing = result.Missing,
                SelectionJson = JsonSerializer.Serialize(ticket.Selection, WordComparisonProofs.Json),
                ResultJson = JsonSerializer.Serialize(result, WordComparisonProofs.Json) };
            weekly.Comparisons.Add(row);
            await WordComparisonAnnotation.CaptureSourceAsync(weekly, [row.Id], ticket.WeeklyReportId.HasValue ? "submitted" : "direct", ct);
            try { await weekly.SaveChangesAsync(ct); }
            catch (DbUpdateException) {
                // Concurrent retries of the same complete run are idempotent; never overwrite a saved snapshot.
                weekly.Entry(row).State = EntityState.Detached;
                var saved = await weekly.Comparisons.AsNoTracking().FirstOrDefaultAsync(c => c.Id == ticket.Id, ct);
                if (saved is not null) return Results.Ok(new { saved.Id, saved.Score, saved.CompletedAt });
                if (ticket.WeeklyReportId is Guid removed && !await weekly.Reports.AsNoTracking().AnyAsync(w => w.Id == removed, ct))
                    return Results.Conflict(new { message = "Bản Word vừa bị xóa. Chưa lưu kết quả mới; hãy chọn lại bản nộp đang có." });
                throw;
            }
            return Results.Ok(new { row.Id, row.Score, row.CompletedAt });
        }
        catch (Exception e) when (e is DbException or DbUpdateException) { return SchemaMissing(); }
    }
    private static IResult SchemaMissing() => Results.Json(new {
        message = "Chưa đọc/lưu được lịch sử đối chiếu. Kiểm tra database và chạy scripts/upgrade-word-comparison-history.sql trong database ứng dụng." }, statusCode: 503);
}
