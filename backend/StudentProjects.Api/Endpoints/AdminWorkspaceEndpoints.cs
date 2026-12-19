using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;
public static partial class V08Endpoints
{
    private static async Task<IResult> AdminDashboard(ClaimsPrincipal user, StudentProjectsDbContext db,
        TimeProvider clock, HttpResponse response, CancellationToken ct)
    {
        if (!user.IsInRole("Admin")) return Results.Forbid();
        response.Headers.CacheControl = "no-store";
        var now = clock.GetUtcNow();
        var today = now.ToOffset(TimeSpan.FromHours(7)).Date;
        var accounts = await db.Users.AsNoTracking().Select(u => new { u.Id, u.FullName, u.RoleId, u.IsActive }).ToListAsync(ct);
        var people = accounts.ToDictionary(u => u.Id, u => u.FullName);
        var periods = await db.RegistrationPeriods.AsNoTracking().OrderBy(p => p.EndsAt).ThenBy(p => p.Id).ToListAsync(ct);
        var periodNames = periods.ToDictionary(p => p.Id, p => p.Name);
        var projects = await db.Projects.AsNoTracking().Where(p => p.Status != ProjectStatus.CANCELLED && p.Status != ProjectStatus.COMPLETED).ToListAsync(ct);
        var projectIds = projects.Select(p => p.Id).ToArray();
        var milestones = await db.Milestones.AsNoTracking().Where(m => projectIds.Contains(m.ProjectId)).ToListAsync(ct);
        var milestoneIds = milestones.Select(m => m.Id).ToArray();
        var criteria = await db.MilestoneCriteria.AsNoTracking().Where(c => !c.IsDeleted && milestoneIds.Contains(c.MilestoneId)).ToListAsync(ct);
        var criterionIds = criteria.Select(c => c.Id).ToArray();
        var assessments = await db.MilestoneCriterionAssessments.AsNoTracking().Where(a => criterionIds.Contains(a.CriterionId) &&
            (a.Source == "REVIEW" || a.Source == "AI" && a.Note == MilestoneAutoAssessment.EvidenceVersion)).ToListAsync(ct);
        var topicIds = projects.Select(p => p.TopicId).ToArray();
        var topics = await db.Topics.AsNoTracking().Where(t => topicIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, t => t.Title, ct);
        var byProject = milestones.ToLookup(m => m.ProjectId);
        var byMilestone = criteria.ToLookup(c => c.MilestoneId);
        var byCriterion = assessments.ToLookup(a => a.CriterionId);
        var rows = projects.Select(p =>
        {
            var plan = byProject[p.Id].ToArray();
            var items = plan.SelectMany(m => byMilestone[m.Id]).ToArray();
            var percent = ProjectEvidenceProgress.Calculate(plan, items, items.SelectMany(c => byCriterion[c.Id]));
            var missingPlan = !plan.Any(m => m.ProposalStatus == "CONFIRMED");
            var missingSchedule = !p.StartAt.HasValue || !p.DeadlineAt.HasValue || p.StartAt > p.DeadlineAt;
            var warning = ProgressDeadlinePolicy.Evaluate(p.StartAt, p.DeadlineAt, percent, now, true);
            var health = warning?.Code == "OVERDUE" ? "overdue" : warning?.Code == "DUE_TODAY" ? "today" :
                warning?.Level is "warning" or "danger" ? "risk" : missingSchedule || missingPlan || percent is null ? "unknown" : "normal";
            var attention = missingSchedule || missingPlan || warning is not null || percent is null;
            return new { p.Id, title = topics.GetValueOrDefault(p.TopicId, "Chưa cập nhật tên đồ án"),
                p.StudentUserId, studentName = people.GetValueOrDefault(p.StudentUserId, "Chưa cập nhật"),
                p.LecturerUserId, lecturerName = people.GetValueOrDefault(p.LecturerUserId, "Chưa cập nhật"),
                periodId = p.RegistrationPeriodId, periodName = periodNames.GetValueOrDefault(p.RegistrationPeriodId, "Chưa cập nhật"),
                p.StartAt, p.DeadlineAt, percent, health, attention, missingPlan, missingSchedule, warning };
        }).OrderByDescending(p => p.health == "overdue").ThenByDescending(p => p.health == "today")
          .ThenByDescending(p => p.health == "risk").ThenBy(p => p.DeadlineAt).ThenBy(p => p.title).ThenBy(p => p.Id).ToArray();
        // Match the existing lecturer-wide capacity policy; a missing limit is not a full lecturer.
        var limits = await db.LecturerCapacities.AsNoTracking().GroupBy(c => c.LecturerUserId)
            .Select(g => new { Id = g.Key, Maximum = g.Max(c => c.MaxStudents) }).ToDictionaryAsync(c => c.Id, c => c.Maximum, ct);
        var occupancy = projects.GroupBy(p => p.LecturerUserId).ToDictionary(g => g.Key, g => g.Count());
        var activeLecturers = accounts.Where(u => u.RoleId == RoleIds.Lecturer && u.IsActive).ToArray();
        var capacities = activeLecturers.Select(u => new { lecturerId = u.Id, name = u.FullName,
            currentStudents = occupancy.GetValueOrDefault(u.Id), maxStudents = limits.TryGetValue(u.Id, out var limit) ? limit : (int?)null,
            remaining = limits.TryGetValue(u.Id, out var max) ? Math.Max(0, max - occupancy.GetValueOrDefault(u.Id)) : (int?)null
        }).OrderBy(c => c.name).ThenBy(c => c.lecturerId).ToArray();
        var activePeriods = periods.Where(p => p.IsOpen && p.StartsAt <= now && p.EndsAt > now).ToArray();
        return Results.Ok(new
        {
            generatedAt = now,
            summary = new { students = accounts.Count(u => u.RoleId == RoleIds.Student), lecturers = accounts.Count(u => u.RoleId == RoleIds.Lecturer),
                activeProjects = rows.Length, attentionProjects = rows.Count(p => p.attention),
                missingSchedule = rows.Count(p => p.missingSchedule), missingPlan = rows.Count(p => p.missingPlan),
                fullLecturers = capacities.Count(c => c.remaining == 0),
                closingPeriods = activePeriods.Count(p => (p.EndsAt.ToOffset(TimeSpan.FromHours(7)).Date - today).Days <= 7) },
            projects = rows, capacities,
            periods = periods.Select(p => new { p.Id, p.Name, p.StartsAt, p.EndsAt, p.IsOpen,
                active = p.IsOpen && p.StartsAt <= now && p.EndsAt > now,
                daysRemaining = (p.EndsAt.ToOffset(TimeSpan.FromHours(7)).Date - today).Days }),
            lecturers = accounts.Where(u => u.RoleId == RoleIds.Lecturer).OrderBy(u => u.FullName).ThenBy(u => u.Id).Select(u => new { u.Id, name = u.FullName })
        });
    }

    private static async Task<IResult> ProposalArchive(ClaimsPrincipal user, StudentProjectsDbContext db, HttpResponse response,
        string? search, string? status, DateOnly? from, DateOnly? to, int? page, int? pageSize, CancellationToken ct)
    {
        if (!user.IsInRole("Admin")) return Results.Forbid();
        response.Headers.CacheControl = "no-store";
        var current = page ?? 1; var size = pageSize ?? 8;
        if (current is < 1 or > 100000 || size is < 1 or > 100 || search?.Length > 200 || from > to || to == DateOnly.MaxValue)
            return Bad("Bộ lọc hoặc trang không hợp lệ.");
        var query = db.Topics.AsNoTracking().Where(t =>
            db.AuditEntries.Any(a => a.EntityName == "Topic" && a.EntityId == t.Id && a.Action == "TOPIC_PROPOSED") ||
            !db.LecturerRequests.Any(r => r.TopicId == t.Id && r.IsCombined) &&
            (t.Status == TopicStatus.PENDING_APPROVAL || t.Status == TopicStatus.REJECTED));
        var storedStatuses = await query.Select(t => t.Status).Distinct().ToListAsync(ct);
        var availableStatuses = storedStatuses.Select(s => s.ToString()).OrderBy(s => s).ToArray();
        if (!string.IsNullOrWhiteSpace(status))
        {
            if (!Enum.TryParse<TopicStatus>(status, out var parsed) || !Enum.IsDefined(parsed)) return Bad("Trạng thái không hợp lệ.");
            query = query.Where(t => t.Status == parsed);
        }
        if (from.HasValue) { var start = new DateTimeOffset(from.Value.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)); query = query.Where(t => t.CreatedAt >= start); }
        if (to.HasValue) { var end = new DateTimeOffset(to.Value.AddDays(1).ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7)); query = query.Where(t => t.CreatedAt < end); }
        var records = from t in query
                      join u in db.Users.AsNoTracking() on t.ProposedByUserId equals u.Id into authors
                      from u in authors.DefaultIfEmpty()
                      select new { t.Id, t.Title, t.Description, t.Objective, t.ExpectedContent, t.ProposedTechnology, t.CreatedAt,
                          status = t.Status.ToString(), proposedBy = u == null ? "Chưa có dữ liệu người đề xuất" : u.FullName,
                          legacyOriginKnown = db.AuditEntries.Any(a => a.EntityName == "Topic" && a.EntityId == t.Id && a.Action == "TOPIC_PROPOSED") };
        if (!string.IsNullOrWhiteSpace(search))
        {
            var text = search.Trim();
            records = records.Where(t => t.Title.Contains(text) || t.proposedBy.Contains(text));
        }
        var total = await records.CountAsync(ct);
        var items = await records.OrderByDescending(t => t.CreatedAt).ThenBy(t => t.Id).Skip((current - 1) * size).Take(size).ToListAsync(ct);
        return Results.Ok(new { items, total, page = current, pageSize = size, statuses = availableStatuses });
    }
}
