using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Endpoints;

public static class GitProgressScheduleEndpoints
{
    public sealed record ScheduleInput(Guid RepositoryLinkId, string Mode, DateTimeOffset? ScheduledAt, int IntervalMinutes = 15);
    public static void MapGitProgressScheduleEndpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/v11").RequireAuthorization(p => p.RequireRole("Lecturer", "Admin"));
        api.MapGet("/projects/{projectId:guid}/git-checks", List);
        api.MapPost("/projects/{projectId:guid}/git-checks", Create);
        api.MapPost("/git-checks/{id:guid}/cancel", Cancel);
    }
    public static bool CanManage(Project project, ClaimsPrincipal user) => user.IsInRole("Admin") ||
        user.IsInRole("Lecturer") && project.LecturerUserId == WeeklyReportRules.Actor(user);
    private static async Task<IResult> List(Guid projectId, ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId, ct);
        if (project is null) return Results.NotFound();
        if (!CanManage(project,user)) return Results.Forbid();
        try {
            var query = db.GitProgressSchedules.AsNoTracking().Where(s => s.ProjectId == projectId && s.Mode == "ONCE");
            var total = await query.CountAsync(ct);
            var items = await query.OrderByDescending(s => s.Status == "PENDING" || s.Status == "DISPATCHING" || s.Status == "QUEUED").ThenByDescending(s => s.CreatedAt).Take(100).Select(s => new {
                s.Id,s.ProjectId,s.RepositoryLinkId,s.Mode,s.IntervalMinutes,s.ScheduledAt,s.CreatedAt,s.Status,
                s.SourceRunId,s.GitProgressRunId,s.BaseSha,s.HeadSha,s.Branch,s.Message,s.FinishedAt,s.LastCheckedAt,s.LastOutcome,
                repositoryUrl = db.Repositories.Where(r => r.Id == s.RepositoryLinkId).Select(r => r.RepositoryUrl).FirstOrDefault()
            }).ToListAsync(ct);
            return Results.Ok(new { items,total });
        } catch (DbException) { return SchemaMissing(); }
    }
    private static async Task<IResult> Create(Guid projectId, ScheduleInput input, ClaimsPrincipal user,
        StudentProjectsDbContext db, TimeProvider clock, CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == projectId,ct);
        if (project is null) return Results.NotFound();
        if (!CanManage(project,user)) return Results.Forbid();
        if (project.Status is ProjectStatus.CANCELLED or ProjectStatus.COMPLETED)
            return Results.Conflict(new { message = "Project đã kết thúc hoặc bị hủy; không thể tạo lịch kiểm tra." });
        var now = clock.GetUtcNow();
        if (input.Mode != "ONCE") return Results.BadRequest(new { message = "Chỉ hỗ trợ hẹn giờ chạy một lần. Chế độ tự động đã được bỏ." });
        if (input.ScheduledAt is null || input.ScheduledAt <= now || input.ScheduledAt > now.AddYears(2))
            return Results.BadRequest(new { message = "Chọn ngày giờ trong tương lai, tối đa 2 năm, theo giờ Việt Nam." });
        var repo = await db.Repositories.AsNoTracking().FirstOrDefaultAsync(r => r.Id == input.RepositoryLinkId && r.ProjectId == projectId,ct);
        if (repo is null) return Results.BadRequest(new { message = "Chọn repository thuộc đúng Project." });
        if (!GitHubUrl.TryParse(repo.RepositoryUrl,out _,out _)) return Results.BadRequest(new { message = "URL repository không hợp lệ." });
        if (!await db.GitProgressRuns.AnyAsync(r => r.ProjectId == projectId && r.RepositoryLinkId == repo.Id && r.Status == "COMPLETED",ct))
            return Results.Conflict(new { message = "Cần có ít nhất một báo cáo so sánh hoàn tất trong lịch sử để làm mốc cho lịch hẹn." });
        try {
            if (await db.GitProgressSchedules.AnyAsync(s => s.ProjectId == projectId && s.RepositoryLinkId == repo.Id && s.Mode == "ONCE" &&
                (s.Status == "PENDING" || s.Status == "DISPATCHING" || s.Status == "QUEUED"),ct))
                return Results.Conflict(new { message = "Repository của Project đã có lịch đang hoạt động đang chờ chạy. Hủy lịch hiện tại trước khi đặt lịch mới." });
            var row = new GitProgressSchedule { ProjectId = projectId,RepositoryLinkId = repo.Id,RequestedByUserId = WeeklyReportRules.Actor(user),
                Mode = "ONCE",IntervalMinutes = 0,
                ScheduledAt = input.ScheduledAt!.Value.ToUniversalTime(),CreatedAt = now };
            db.GitProgressSchedules.Add(row);
            db.AuditEntries.Add(new AuditEntry { ActorUserId = row.RequestedByUserId,Action = "GIT_CHECK_CREATED",EntityName = "GitProgressSchedule",EntityId = row.Id });
            await db.SaveChangesAsync(ct);
            return Results.Created($"/api/v1/v11/projects/{projectId}/git-checks",new { row.Id,row.Mode,row.ScheduledAt,row.Status });
        } catch (DbUpdateException) { return Results.Conflict(new { message = "Chưa tạo được lịch. Hãy làm mới danh sách; kiểm tra database hoặc lịch trùng nếu lỗi tiếp tục." }); }
        catch (DbException) { return SchemaMissing(); }
    }
    private static async Task<IResult> Cancel(Guid id, ClaimsPrincipal user,StudentProjectsDbContext db,TimeProvider clock,CancellationToken ct)
    {
        try {
            var row = await db.GitProgressSchedules.FirstOrDefaultAsync(s => s.Id == id,ct);
            if (row is null) return Results.NotFound();
            var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == row.ProjectId,ct);
            if (project is null || !CanManage(project,user)) return Results.Forbid();
            if (row.Status != "PENDING")
                return Results.Conflict(new { message = "Lịch đang xử lý hoặc đã kết thúc. Làm mới để xem trạng thái hiện tại." });
            row.Status = "CANCELLED";row.FinishedAt = clock.GetUtcNow();row.ConcurrencyStamp = Guid.NewGuid();
            row.Message = row.GitProgressRunId.HasValue ? "Đã dừng lịch. Báo cáo đã gửi vẫn tiếp tục xử lý." : "Đã hủy lịch kiểm tra.";
            db.AuditEntries.Add(new AuditEntry { ActorUserId = WeeklyReportRules.Actor(user),Action = "GIT_CHECK_CANCELLED",EntityName = "GitProgressSchedule",EntityId = row.Id });
            await db.SaveChangesAsync(ct);return Results.NoContent();
        } catch (DbUpdateConcurrencyException) { return Results.Conflict(new { message = "Lịch vừa được cập nhật. Làm mới rồi thử lại." }); }
        catch (Exception e) when(e is DbException or DbUpdateException) { return SchemaMissing(); }
    }
    private static IResult SchemaMissing() => Results.Json(new { message = "Chưa đọc được lịch hẹn. Kiểm tra database và chạy scripts/upgrade-git-progress-schedules.sql." },statusCode:503);
}
