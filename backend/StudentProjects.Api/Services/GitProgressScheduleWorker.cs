using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Services;

public sealed class GitProgressScheduleProcessor(StudentProjectsDbContext db,GitHubSnapshotClient github,
    AiGitProgressClient ai,TimeProvider clock)
{
    private DateTimeOffset Now => clock.GetUtcNow();
    private async Task<bool> AuthorizedAsync(GitProgressSchedule row,CancellationToken ct)
    {
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(p => p.Id == row.ProjectId,ct);
        if (project is null || project.Status is ProjectStatus.COMPLETED or ProjectStatus.CANCELLED) return false;
        return await db.Users.AsNoTracking().AnyAsync(u => u.Id == row.RequestedByUserId && u.IsActive &&
            (u.RoleId == RoleIds.Admin || u.RoleId == RoleIds.Lecturer && project.LecturerUserId == u.Id),ct);
    }
    private void Finish(GitProgressSchedule row,string outcome,string message)
    {
        row.LastOutcome = outcome;row.LastCheckedAt = Now;row.Message = message[..Math.Min(message.Length,1000)];row.LeaseUntil = null;row.ConcurrencyStamp = Guid.NewGuid();
        row.Status = outcome;row.FinishedAt = Now;
    }
    // Public for deterministic integration tests; production calls this from the hosted worker.
    public async Task TickAsync(CancellationToken ct)
    {
        // Retire persisted recurring jobs from the previous release before dispatching any work.
        var legacy = await db.GitProgressSchedules.Where(s => s.Mode != "ONCE" &&
            (s.Status == "PENDING" || s.Status == "DISPATCHING" || s.Status == "QUEUED")).Take(100).ToListAsync(ct);
        foreach (var row in legacy) {
            row.Status = "CANCELLED";row.FinishedAt = Now;row.LeaseUntil = null;row.ConcurrencyStamp = Guid.NewGuid();
            row.Message = "Chế độ tự động đã được bỏ. Lịch cũ đã dừng; báo cáo đã gửi được giữ lại.";
            try { await db.SaveChangesAsync(ct); } catch(DbUpdateConcurrencyException) { db.ChangeTracker.Clear(); }
        }
        db.ChangeTracker.Clear();
        var waiting = await db.GitProgressSchedules.AsNoTracking().Where(s => s.Mode == "ONCE" && s.Status == "QUEUED").OrderBy(s => s.CreatedAt).Select(s => s.Id).Take(50).ToListAsync(ct);
        foreach (var id in waiting) {
            db.ChangeTracker.Clear();
            var row = await db.GitProgressSchedules.FirstOrDefaultAsync(s => s.Id == id && s.Status == "QUEUED",ct);
            if (row is null) continue;
            var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == row.GitProgressRunId,ct);
            if (run is not null && run.Status is "PENDING" or "RUNNING") continue;
            Finish(row,run?.Status == "COMPLETED" ? "COMPLETED" : "FAILED",run?.Status == "COMPLETED"
                ? "Đã hoàn tất báo cáo so sánh và lưu vào lịch sử. Xem báo cáo để biết phạm vi AI đã xác minh."
                : run?.ErrorMessage ?? "Báo cáo so sánh không hoàn tất. Xem lịch sử để kiểm tra.");
            try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { /* cancelled or updated elsewhere */ }
        }
        db.ChangeTracker.Clear();var now = Now;
        var due = await db.GitProgressSchedules.AsNoTracking().Where(s => s.Mode == "ONCE" && (s.Status == "PENDING" && s.ScheduledAt <= now ||
            s.Status == "DISPATCHING" && s.LeaseUntil <= now)).OrderBy(s => s.ScheduledAt).Select(s => s.Id).Take(10).ToListAsync(ct);
        foreach (var id in due) { await DispatchAsync(id,ct); }
    }
    private async Task DispatchAsync(Guid id,CancellationToken ct)
    {
        db.ChangeTracker.Clear();var row = await db.GitProgressSchedules.FirstOrDefaultAsync(s => s.Id == id,ct);
        if (row is null || row.Mode != "ONCE" || !(row.Status == "PENDING" && row.ScheduledAt <= Now || row.Status == "DISPATCHING" && row.LeaseUntil <= Now)) return;
        row.Status = "DISPATCHING";row.LeaseUntil = Now.AddMinutes(5);row.ConcurrencyStamp = Guid.NewGuid();
        try { await db.SaveChangesAsync(ct); } catch (DbUpdateConcurrencyException) { return; }
        try {
            if (!await AuthorizedAsync(row,ct)) {
                Finish(row,"FAILED","Đã dừng lịch: Project đã kết thúc hoặc người đặt lịch không còn quyền kiểm tra.");
                await db.SaveChangesAsync(ct);return;
            }
            var link = await db.Repositories.AsNoTracking().FirstOrDefaultAsync(r => r.Id == row.RepositoryLinkId && r.ProjectId == row.ProjectId,ct);
            if (link is null || !GitHubUrl.TryParse(link.RepositoryUrl,out var owner,out var repo)) {
                Finish(row,"FAILED","Đã dừng lịch: repository không còn hợp lệ trong Project.");await db.SaveChangesAsync(ct);return;
            }
            // Resolve the most recent successful report NOW, never freeze a source chosen when creating the schedule.
            var source = await db.GitProgressRuns.AsNoTracking().Where(r => r.ProjectId == row.ProjectId && r.RepositoryLinkId == row.RepositoryLinkId && r.Status == "COMPLETED")
                .OrderByDescending(r => r.CreatedAt).ThenByDescending(r => r.CompletedAt).ThenByDescending(r => r.Id).FirstOrDefaultAsync(ct);
            if (source is null || !GitProgressEvidencePolicy.IsSha(source.HeadSha)) throw new AnalysisInputException("Chưa có báo cáo hoàn tất hợp lệ để làm mốc. Hãy so sánh thủ công trước.");
            row.SourceRunId = source.Id;row.BaseSha = source.HeadSha.ToLowerInvariant();row.HeadSha = "";row.Branch = "";row.GitProgressRunId = null;
            var latest = await github.ResolveDefaultHeadAsync(owner,repo,ct);
            row.HeadSha = latest.Sha;row.Branch = latest.Branch;
            if (!await AuthorizedAsync(row,ct)) { Finish(row,"FAILED","Quyền kiểm tra đã thay đổi; lịch đã dừng.");await db.SaveChangesAsync(ct);return; }
            if (row.BaseSha == row.HeadSha) {
                Finish(row,"NO_CHANGES","Không có commit mới so với Head của báo cáo hoàn tất mới nhất. Không gửi AI.");await db.SaveChangesAsync(ct);return;
            }
            var queued = await GitProgressQueue.PrepareAsync(db,row.ProjectId,row.RepositoryLinkId,row.RequestedByUserId,row.BaseSha,row.HeadSha,ai.AnalysisKey,ct);
            row.GitProgressRunId = queued.Run.Id;row.Status = "QUEUED";row.LeaseUntil = null;row.ConcurrencyStamp = Guid.NewGuid();
            row.Message = "Đã gửi yêu cầu so sánh. Báo cáo sẽ xuất hiện trong lịch sử của Project.";
            if (queued.Run.Status == "COMPLETED") Finish(row,"COMPLETED","Đã có báo cáo hoàn tất cho cặp commit này; sử dụng kết quả đã lưu.");
            // One transaction saves the comparison, assessment request and linked schedule state.
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when(ct.IsCancellationRequested) { throw; } // lease recovers after restart
        catch (DbUpdateConcurrencyException) { /* another owner/cancel won; no duplicate is committed */ }
        catch (Microsoft.Data.SqlClient.SqlException) { throw; }
        catch (DbUpdateException) { throw; } // roll back/retry the lease if another request inserted the pair
        catch (Exception ex) {
            // Do not persist partially prepared entities if the upstream service failed.
            Finish(row,"FAILED",ex is AnalysisInputException ? ex.Message : "Chưa kiểm tra được GitHub. Kiểm tra kết nối hoặc giới hạn truy cập, rồi đặt lịch mới nếu cần.");
            await db.SaveChangesAsync(ct);
        }
    }
}

public sealed class GitProgressScheduleWorker(IServiceScopeFactory scopes,ILogger<GitProgressScheduleWorker> logger,StudentProjects.Api.Operations.AutomationCoordinator coordinator) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        while(!stoppingToken.IsCancellationRequested) {
            try {
                await using var scope = scopes.CreateAsyncScope();
                await coordinator.Run("git-schedules",token=>scope.ServiceProvider.GetRequiredService<GitProgressScheduleProcessor>().TickAsync(token),stoppingToken);
            } catch (OperationCanceledException) when(stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex,"Git comparison schedules unavailable; verify the configured database schema (database/README.md)"); }
            try { await Task.Delay(TimeSpan.FromSeconds(10),stoppingToken); } catch(OperationCanceledException) { break; }
        }
    }
}
