using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static class WordComparisonNoteEndpoints
{
    public sealed record NoteInput(string? Text, Guid? ExpectedVersion);
    public static void MapWordComparisonNoteEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/v11").RequireAuthorization(p => p.RequireRole("Student", "Lecturer", "Admin"));
        api.MapGet("/projects/{projectId:guid}/word-comparison-annotations", List);
        api.MapGet("/word-comparisons/{id:guid}/note", Get);
        api.MapPut("/word-comparisons/{id:guid}/note", Save).RequireAuthorization(p => p.RequireRole("Lecturer"));
    }
    private static object Output(WordComparisonAnnotation row) => new { row.ComparisonId, row.SourceKind, row.Text,
        row.ActorName, row.UpdatedAt, row.Version };
    private static IResult Missing() => Results.Json(new { message = "Chưa bật phần nhận xét. Chạy scripts/upgrade-word-comparison-annotations.sql trong database ứng dụng rồi thử lại." }, statusCode: 503);
    private static IResult Conflict() => Results.Conflict(new { message = "Nhận xét vừa thay đổi. Tải lại nhận xét trước khi lưu; nội dung đang soạn vẫn được giữ." });
    private static async Task<IResult> List(Guid projectId, ClaimsPrincipal user, StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return Results.NotFound();
        if (!WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
        try
        {
            var ids = await weekly.Comparisons.AsNoTracking().Where(c => c.ProjectId == projectId)
                .OrderByDescending(c => c.CompletedAt).ThenByDescending(c => c.Id).Take(100).Select(c => c.Id).ToArrayAsync(ct);
            var items = await weekly.Annotations.AsNoTracking().Where(a => ids.Contains(a.ComparisonId)).ToListAsync(ct);
            return Results.Ok(new { items = items.Select(Output) });
        }
        catch (DbException) { return Missing(); }
    }
    private static async Task<IResult> Get(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        try
        {
            var metadata = await weekly.Comparisons.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.ProjectId, c.WeeklyReportId }).FirstOrDefaultAsync(ct);
            if (metadata is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == metadata.ProjectId, ct);
            if (project is null || !WeeklyReportRules.CanRead(project, user)) return Results.Forbid();
            var note = await weekly.Annotations.AsNoTracking().FirstOrDefaultAsync(a => a.ComparisonId == id, ct);
            return Results.Ok(new { comparisonId = id, projectId = project.Id,
                canWrite = user.IsInRole("Lecturer") && project.LecturerUserId == WeeklyReportRules.Actor(user),
                note = note is null ? null : Output(note) });
        }
        catch (DbException) { return Missing(); }
    }
    private static async Task<IResult> Save(Guid id, NoteInput input, ClaimsPrincipal user, StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var text = input.Text?.Trim();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000 || text.Any(c => char.IsControl(c) && c is not ('\n' or '\r' or '\t')))
            return Results.BadRequest(new { message = "Nhận xét cần từ 1 đến 4000 ký tự, không chứa ký tự điều khiển." });
        try
        {
            var metadata = await weekly.Comparisons.AsNoTracking().Where(c => c.Id == id).Select(c => new { c.ProjectId, c.WeeklyReportId }).FirstOrDefaultAsync(ct);
            if (metadata is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == metadata.ProjectId, ct);
            var actor = WeeklyReportRules.Actor(user);
            if (project is null || !user.IsInRole("Lecturer") || project.LecturerUserId != actor) return Results.Forbid();
            var row = await weekly.Annotations.FirstOrDefaultAsync(a => a.ComparisonId == id, ct);
            if (row?.Version != input.ExpectedVersion) return Conflict();
            if (row is null) { row = new() { ComparisonId = id, SourceKind = metadata.WeeklyReportId.HasValue ? "submitted" : "unknown" }; weekly.Annotations.Add(row); }
            row.Text = text; row.ActorUserId = actor;
            row.ActorName = await db.Users.Where(u => u.Id == actor).Select(u => u.FullName).SingleAsync(ct);
            row.UpdatedAt = DateTimeOffset.UtcNow; row.Version = Guid.NewGuid();
            try { await weekly.SaveChangesAsync(ct); }
            catch (DbUpdateException) { return Conflict(); }
            return Results.Ok(Output(row));
        }
        catch (DbException) { return Missing(); }
    }
}
