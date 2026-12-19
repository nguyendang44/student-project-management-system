using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static class StatisticsEndpoints
{
    public sealed record Option(Guid Id, string Name);
    public sealed record Count(string Key, int Value);
    public sealed record ProjectRow(Guid Id, string Title, string StudentName, string? StudentCode,
        string LecturerName, string PeriodName, string Status, decimal? Percent,
        DateTimeOffset? DeadlineAt, string Health, int? Reports, int? ComparedReports);
    public sealed record CapacityRow(Guid LecturerId, string Name, int CurrentStudents,
        int? MaxStudents, int? Remaining);

    public static async Task<IResult> Get(ClaimsPrincipal user, StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, TimeProvider clock, ILoggerFactory loggers,
        HttpResponse response, Guid? periodId, Guid? lecturerId, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Results.Unauthorized();
        var admin = user.IsInRole("Admin");
        if (!admin && !user.IsInRole("Lecturer")) return Results.Forbid();
        if (!admin && lecturerId.HasValue && lecturerId != actor) return Results.Forbid();
        response.Headers.CacheControl = "no-store";

        // All related queries below use this authorized project set. Query filters never widen it.
        var authorized = db.Projects.AsNoTracking();
        if (!admin) authorized = authorized.Where(p => p.LecturerUserId == actor);
        var all = await authorized.ToListAsync(ct);
        var visiblePeriods = all.Select(p => p.RegistrationPeriodId).Distinct().ToArray();
        var periodQuery = db.RegistrationPeriods.AsNoTracking();
        if (!admin) periodQuery = periodQuery.Where(p => visiblePeriods.Contains(p.Id));
        var periods = await periodQuery.OrderByDescending(p => p.StartsAt).ThenBy(p => p.Id)
            .Select(p => new Option(p.Id, p.Name)).ToListAsync(ct);
        if (periodId.HasValue && !periods.Any(p => p.Id == periodId))
            return Invalid("Đợt đăng ký không tồn tại hoặc không thuộc phạm vi được xem.");
        var lecturerQuery = from u in db.Users.AsNoTracking()
                            join r in db.Roles.AsNoTracking() on u.RoleId equals r.Id
                            where r.Name == "Lecturer" && (admin || u.Id == actor)
                            orderby u.FullName, u.Id
                            select new Option(u.Id, u.FullName);
        var lecturers = await lecturerQuery.ToListAsync(ct);
        if (lecturerId.HasValue && !lecturers.Any(l => l.Id == lecturerId))
            return Invalid("Không tìm thấy giảng viên trong phạm vi được xem.");
        var projects = all.Where(p => (!periodId.HasValue || p.RegistrationPeriodId == periodId) &&
            (!lecturerId.HasValue || p.LecturerUserId == lecturerId)).ToArray();
        var ids = projects.Select(p => p.Id).ToArray();
        var milestones = await db.Milestones.AsNoTracking().Where(m => ids.Contains(m.ProjectId)).ToListAsync(ct);
        var milestoneIds = milestones.Select(m => m.Id).ToArray();
        var criteria = await db.MilestoneCriteria.AsNoTracking().Where(c => !c.IsDeleted && milestoneIds.Contains(c.MilestoneId)).ToListAsync(ct);
        var criterionIds = criteria.Select(c => c.Id).ToArray();
        var assessments = await db.MilestoneCriterionAssessments.AsNoTracking().Where(a => criterionIds.Contains(a.CriterionId) &&
            (a.Source != "AI" || a.Note == MilestoneAutoAssessment.EvidenceVersion)).ToListAsync(ct);
        var topicIds = projects.Select(p => p.TopicId).Distinct().ToArray();
        var titles = await db.Topics.AsNoTracking().Where(t => topicIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Title, ct);
        var peopleIds = projects.SelectMany(p => new[] { p.StudentUserId, p.LecturerUserId }).Distinct().ToArray();
        var people = await db.Users.AsNoTracking().Where(u => peopleIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var studentIds = projects.Select(p => p.StudentUserId).Distinct().ToArray();
        var codes = await db.Students.AsNoTracking().Where(s => studentIds.Contains(s.UserId)).ToDictionaryAsync(s => s.UserId, s => s.StudentCode, ct);

        // Count submissions once, even when a Word was compared multiple times. No document bytes or AI calls.
        Dictionary<Guid, (int Total, int Compared)>? reports = null;
        try
        {
            var reportRows = await weekly.Reports.AsNoTracking().Where(w => ids.Contains(w.ProjectId))
                .Select(w => new { w.ProjectId, Compared = weekly.Comparisons.Any(c => c.ProjectId == w.ProjectId && c.WeeklyReportId == w.Id) }).ToListAsync(ct);
            reports = reportRows.GroupBy(w => w.ProjectId).ToDictionary(g => g.Key, g => (g.Count(), g.Count(w => w.Compared)));
        }
        catch (DbException e)
        {
            loggers.CreateLogger("Statistics").LogWarning(e, "Weekly report statistics unavailable; core statistics remain available.");
        }
        var now = clock.GetUtcNow();
        var today = now.ToOffset(TimeSpan.FromHours(7)).Date;
        var periodNames = periods.ToDictionary(p => p.Id, p => p.Name);
        var byProject = milestones.ToLookup(m => m.ProjectId);
        var byMilestone = criteria.ToLookup(c => c.MilestoneId);
        var byCriterion = assessments.ToLookup(a => a.CriterionId);
        var rows = projects.Select(p =>
        {
            var plan = byProject[p.Id].ToArray();
            var items = plan.SelectMany(m => byMilestone[m.Id]).ToArray();
            var evidence = items.SelectMany(c => byCriterion[c.Id]);
            var percent = ProjectEvidenceProgress.Calculate(plan, items, evidence);
            var active = p.Status != ProjectStatus.COMPLETED && p.Status != ProjectStatus.CANCELLED;
            var warning = ProgressDeadlinePolicy.Evaluate(p.StartAt, p.DeadlineAt, percent, now, active);
            var health = !active ? "closed" :
                p.DeadlineAt.HasValue && p.DeadlineAt.Value.ToOffset(TimeSpan.FromHours(7)).Date < today && percent != 100m ? "overdue" :
                warning?.Code == "DUE_TODAY" ? "today" :
                warning?.Level is "danger" or "warning" ? "risk" :
                !percent.HasValue ? "unknown" : "normal";
            var count = reports?.GetValueOrDefault(p.Id) ?? (Total: 0, Compared: 0);
            return new ProjectRow(p.Id, titles.GetValueOrDefault(p.TopicId, "Chưa cập nhật tên đồ án"),
                people.GetValueOrDefault(p.StudentUserId, "Chưa cập nhật"), codes.GetValueOrDefault(p.StudentUserId),
                people.GetValueOrDefault(p.LecturerUserId, "Chưa cập nhật"), periodNames.GetValueOrDefault(p.RegistrationPeriodId, "Chưa cập nhật"),
                p.Status.ToString(), percent, p.DeadlineAt, health, reports is null ? null : count.Total, reports is null ? null : count.Compared);
        }).OrderBy(p => p.Title).ThenBy(p => p.Id).ToArray();
        var activeRows = rows.Where(p => p.Status != "COMPLETED" && p.Status != "CANCELLED").ToArray();
        var known = activeRows.Where(p => p.Percent.HasValue).ToArray();
        var activeIds = activeRows.Select(p => p.Id).ToHashSet();
        var activeMilestones = milestones.Where(m => activeIds.Contains(m.ProjectId)).ToArray();
        var pendingGuidance = await db.GuidanceSessions.AsNoTracking().CountAsync(g => ids.Contains(g.ProjectId) &&
            activeIds.Contains(g.ProjectId) && g.LecturerConfirmedAt == null && g.ReviewStatus != "CHANGES_REQUESTED", ct);
        var selectedLecturers = lecturers.Where(l => !lecturerId.HasValue || l.Id == lecturerId).ToArray();
        var capacityIds = selectedLecturers.Select(l => l.Id).ToArray();
        var limits = await db.LecturerCapacities.AsNoTracking().Where(c => capacityIds.Contains(c.LecturerUserId))
            .GroupBy(c => c.LecturerUserId).Select(g => new { Id = g.Key, Maximum = g.Max(c => c.MaxStudents) }).ToDictionaryAsync(c => c.Id, c => c.Maximum, ct);
        // Capacity is global, intentionally independent of the selected period.
        var occupancy = await db.Projects.AsNoTracking().Where(p => capacityIds.Contains(p.LecturerUserId) &&
            p.Status != ProjectStatus.COMPLETED && p.Status != ProjectStatus.CANCELLED)
            .GroupBy(p => p.LecturerUserId).Select(g => new { Id = g.Key, Count = g.Count() }).ToDictionaryAsync(p => p.Id, p => p.Count, ct);
        var capacity = selectedLecturers.Select(l => new CapacityRow(l.Id, l.Name, occupancy.GetValueOrDefault(l.Id),
            limits.TryGetValue(l.Id, out var max) ? max : null,
            limits.TryGetValue(l.Id, out var limit) ? Math.Max(0, limit - occupancy.GetValueOrDefault(l.Id)) : null)).ToArray();
        return Results.Ok(new
        {
            GeneratedAt = now, Scope = admin ? "system" : "lecturer", PeriodId = periodId,
            LecturerId = admin ? lecturerId : actor, Periods = periods, Lecturers = lecturers,
            Summary = new
            {
                Total = rows.Length, Active = activeRows.Length, Completed = rows.Count(p => p.Status == "COMPLETED"),
                Overdue = activeRows.Count(p => p.Health == "overdue"), AtRisk = activeRows.Count(p => p.Health is "risk" or "today"),
                AverageProgress = known.Length == 0 ? (decimal?)null : Math.Round(known.Average(p => p.Percent!.Value), 1),
                KnownProgress = known.Length, UnknownProgress = activeRows.Length - known.Length,
                Reports = reports is null ? (int?)null : reports.Values.Sum(r => r.Total),
                ComparedReports = reports is null ? (int?)null : reports.Values.Sum(r => r.Compared),
                PendingReports = reports is null ? (int?)null : reports.Values.Sum(r => r.Total - r.Compared),
                PendingPlans = activeMilestones.Count(m => m.ProposalStatus == "PENDING_REVIEW"),
                PendingReviews = activeMilestones.Count(m => m.ProposalStatus == "CONFIRMED" && m.Status == MilestoneStatus.SUBMITTED),
                PendingGuidance = pendingGuidance
            },
            Statuses = Enum.GetValues<ProjectStatus>().Select(s => new Count(s.ToString(), rows.Count(p => p.Status == s.ToString()))),
            Progress = new[] {
                new Count("unknown", activeRows.Length - known.Length), new Count("low", known.Count(p => p.Percent < 25)),
                new Count("medium", known.Count(p => p.Percent >= 25 && p.Percent < 50)),
                new Count("high", known.Count(p => p.Percent >= 50 && p.Percent < 100)), new Count("done", known.Count(p => p.Percent >= 100)) },
            ReportsAvailable = reports is not null, Projects = rows, Capacities = capacity
        });
    }

    private static IResult Invalid(string message) => Results.BadRequest(new { code = "INVALID_STATISTICS_FILTER", message });
}
