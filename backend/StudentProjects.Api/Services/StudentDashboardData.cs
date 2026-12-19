using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Services;

public sealed record StudentDashboardAction(string Kind, Guid Id, string Title, string Detail,
    DateTimeOffset? DeadlineAt = null, Guid? MilestoneId = null, Guid? EntryId = null);
public sealed record StudentDashboardCalendarItem(string Kind, Guid Id, string Title, DateTimeOffset At,
    Guid? MilestoneId = null, Guid? EntryId = null);
public sealed record StudentDashboardFeedback(string Kind, Guid Id, string LecturerName, string Text,
    DateTimeOffset At, Guid? MilestoneId = null, Guid? EntryId = null);
public sealed record StudentDashboardProject(Guid ProjectId, string Title, string LecturerName, string Status,
    bool IsActive, DateTimeOffset? StartAt, DateTimeOffset? DeadlineAt, decimal? Percent,
    ProgressDeadlineWarning? Warning, int OpenMilestones, int RevisionCount, int? WeeklyReportCount,
    Guid? NextMilestoneId, IReadOnlyList<StudentDashboardAction> Actions,
    IReadOnlyList<StudentDashboardCalendarItem> Upcoming, StudentDashboardFeedback? LatestFeedback);
public sealed record StudentDashboardOverview(DateTimeOffset GeneratedAt, DateOnly WeekStart, DateOnly WeekEnd,
    bool WeeklyReportsAvailable, IReadOnlyList<StudentDashboardProject> Projects);

public static class StudentDashboardData
{
    // Read only: reuse the evidence policy used by the existing dashboard and never infer progress
    // from student-entered percentages, report uploads, or a count of Git commits.
    public static async Task<StudentDashboardOverview> BuildAsync(StudentProjectsDbContext db,
        WeeklyReportsDbContext weekly, Guid actor, IReadOnlyCollection<Project> visibleProjects,
        IReadOnlyCollection<Milestone> allMilestones, IReadOnlyCollection<MilestoneCriterion> allCriteria,
        IReadOnlyCollection<MilestoneCriterionAssessment> allAssessments, DateTimeOffset now, CancellationToken ct)
    {
        var projects = visibleProjects.Where(p => p.StudentUserId == actor).ToArray();
        var ids = projects.Select(p => p.Id).ToArray();
        var milestones = allMilestones.Where(m => ids.Contains(m.ProjectId)).ToArray();
        var milestoneIds = milestones.Select(m => m.Id).ToArray();
        var today = DateOnly.FromDateTime(now.ToOffset(TimeSpan.FromHours(7)).Date);
        var monday = today.AddDays(-(((int)today.DayOfWeek + 6) % 7));
        var sunday = monday.AddDays(6);
        var topicIds = projects.Select(p => p.TopicId).Distinct().ToArray();
        var topics = await db.Topics.AsNoTracking().Where(t => topicIds.Contains(t.Id))
            .Select(t => new { t.Id, t.Title }).ToListAsync(ct);
        var journals = await db.GuidanceSessions.AsNoTracking().Where(g => ids.Contains(g.ProjectId))
            .Select(g => new { g.Id, g.ProjectId, g.CreatedByUserId, g.CreatedAt, g.Feedback, g.NextActions,
                g.NextActionDeadlineAt, g.NextCriterionId, g.MilestoneId, g.ReviewStatus, g.LecturerConfirmedAt }).ToListAsync(ct);
        var journalIds = journals.Select(g => g.Id).ToArray();
        var reviews = await db.ProjectEvaluations.AsNoTracking().Where(r => ids.Contains(r.ProjectId) && r.MilestoneId.HasValue && milestoneIds.Contains(r.MilestoneId.Value) && r.Feedback != null && r.Feedback != "")
            .Select(r => new { r.Id, r.ProjectId, r.MilestoneId, r.LecturerUserId, r.Feedback, r.CreatedAt }).ToListAsync(ct);
        // A student resubmission updates the journal timestamp but must not make an old comment
        // look like a fresh lecturer response. Use the lecturer review audit timestamp instead.
        var audits = await db.AuditEntries.AsNoTracking().Where(a => a.EntityName == "GuidanceSession" &&
            a.EntityId.HasValue && journalIds.Contains(a.EntityId.Value) &&
            (a.Action == "GUIDANCE_LOG_CONFIRMED" || a.Action == "GUIDANCE_LOG_CHANGES_REQUESTED"))
            .Select(a => new { a.EntityId, a.ActorUserId, a.CreatedAt }).ToListAsync(ct);
        var userIds = projects.Select(p => p.LecturerUserId).Concat(reviews.Select(r => r.LecturerUserId))
            .Concat(audits.Where(a => a.ActorUserId.HasValue).Select(a => a.ActorUserId!.Value)).Distinct().ToArray();
        var names = await db.Users.AsNoTracking().Where(u => userIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var weeklyAvailable = true;
        Dictionary<Guid, int> weeklyCounts = [];
        try
        {
            // This is the number of uploaded reports covering any day of this calendar week,
            // not an invented reporting requirement or deadline. Never load FileContent.
            weeklyCounts = await weekly.Reports.AsNoTracking().Where(w => ids.Contains(w.ProjectId) &&
                w.StudentUserId == actor && w.WeekStart <= sunday && w.WeekEnd >= monday)
                .GroupBy(w => w.ProjectId).Select(g => new { ProjectId = g.Key, Count = g.Count() })
                .ToDictionaryAsync(g => g.ProjectId, g => g.Count, ct);
        }
        catch (DbException) { weeklyAvailable = false; }

        // Compare instants instead of converting a possibly unset MaxValue deadline.
        var upcomingStart = new DateTimeOffset(today.ToDateTime(TimeOnly.MinValue), TimeSpan.FromHours(7));
        var upcomingEnd = upcomingStart.AddDays(8);
        bool DueSoon(DateTimeOffset at) => at >= upcomingStart && at < upcomingEnd;
        var rows = new List<StudentDashboardProject>();
        foreach (var project in projects.OrderBy(p => p.Status is ProjectStatus.COMPLETED or ProjectStatus.CANCELLED)
                     .ThenByDescending(p => p.CreatedAt).ThenBy(p => p.Id))
        {
            var active = project.Status is not (ProjectStatus.COMPLETED or ProjectStatus.CANCELLED);
            var planned = milestones.Where(m => m.ProjectId == project.Id).ToArray();
            var percent = ProjectEvidenceProgress.Calculate(planned, allCriteria, allAssessments);
            bool IsOpen(Milestone m) => m.ProposalStatus == "CONFIRMED" &&
                (ProjectEvidenceProgress.Calculate([m], allCriteria, allAssessments) ?? 0m) < 100m;
            var open = planned.Where(IsOpen).OrderBy(m => m.DeadlineAt).ThenBy(m => m.Id).ToArray();
            var revision = planned.Where(m => m.ProposalStatus == "CHANGES_REQUESTED" || m.Status == MilestoneStatus.REVISION_REQUIRED).ToArray();
            var journalRevision = journals.Where(g => g.ProjectId == project.Id && !g.LecturerConfirmedAt.HasValue && g.ReviewStatus == "CHANGES_REQUESTED").ToArray();
            var actions = new List<StudentDashboardAction>();
            if (active)
            {
                foreach (var m in revision.OrderBy(m => m.DeadlineAt))
                    actions.Add(new(m.ProposalStatus == "CHANGES_REQUESTED" ? "plan-revision" : "revision", m.Id,
                        m.Title, m.ProposalStatus == "CHANGES_REQUESTED" ? "Sửa kế hoạch theo góp ý giảng viên." : "Chỉnh sửa kết quả và nộp lại cho giảng viên.", m.DeadlineAt, m.Id));
                foreach (var g in journalRevision)
                    actions.Add(new("guidance-revision", g.Id, "Bổ sung nhật ký hướng dẫn", g.Feedback, g.NextActionDeadlineAt, g.MilestoneId, g.Id));
                foreach (var m in open.Where(m => m.Status is not (MilestoneStatus.SUBMITTED or MilestoneStatus.REVISION_REQUIRED)))
                    actions.Add(new("milestone", m.Id, m.Title, "Tiếp tục đầu việc và bổ sung kết quả thực hiện.", m.DeadlineAt, m.Id));
                if (planned.Length == 0)
                    actions.Add(new("plan", project.Id, "Lập kế hoạch Milestone", "Đề xuất các mốc công việc gửi giảng viên hướng dẫn."));
                if (weeklyAvailable && weeklyCounts.GetValueOrDefault(project.Id) == 0)
                    actions.Add(new("weekly", project.Id, "Nộp báo cáo tuần", "Chưa có bản Word cho tuần này. Nộp theo kỳ báo cáo của bạn."));
            }
            var upcoming = new List<StudentDashboardCalendarItem>();
            if (active)
            {
                if (project.DeadlineAt is { } deadline && DueSoon(deadline))
                    upcoming.Add(new("project", project.Id, "Hạn hoàn thành đồ án", deadline));
                foreach (var m in open.Where(m => DueSoon(m.DeadlineAt)))
                    upcoming.Add(new("milestone", m.Id, m.Title, m.DeadlineAt, m.Id));
                foreach (var g in journals.Where(g => g.ProjectId == project.Id && g.NextActionDeadlineAt.HasValue &&
                             !string.IsNullOrWhiteSpace(g.NextActions) && DueSoon(g.NextActionDeadlineAt.Value)))
                {
                    if (g.NextCriterionId.HasValue)
                    {
                        var criterion = allCriteria.FirstOrDefault(c => c.Id == g.NextCriterionId && !c.IsDeleted);
                        if (criterion is null || MilestoneCriterionProgress.EffectiveOutcome(criterion, allAssessments) == "full") continue;
                    }
                    upcoming.Add(new("guidance", g.Id, g.NextActions, g.NextActionDeadlineAt!.Value, g.MilestoneId, g.Id));
                }
            }
            var feedback = reviews.Where(r => r.ProjectId == project.Id && !string.IsNullOrWhiteSpace(r.Feedback))
                .Select(r => new StudentDashboardFeedback("milestone", r.Id, names.GetValueOrDefault(r.LecturerUserId, "Giảng viên"),
                    r.Feedback!, r.CreatedAt, r.MilestoneId)).ToList();
            foreach (var g in journals.Where(g => g.ProjectId == project.Id && !string.IsNullOrWhiteSpace(g.Feedback)))
            {
                var review = audits.Where(a => a.EntityId == g.Id).OrderByDescending(a => a.CreatedAt).FirstOrDefault();
                if (review is null && !g.LecturerConfirmedAt.HasValue && g.CreatedByUserId != project.LecturerUserId) continue;
                var author = review?.ActorUserId ?? project.LecturerUserId;
                feedback.Add(new("guidance", g.Id, names.GetValueOrDefault(author, "Giảng viên"), g.Feedback,
                    review?.CreatedAt ?? g.LecturerConfirmedAt ?? g.CreatedAt, g.MilestoneId, g.Id));
            }
            rows.Add(new(project.Id, topics.FirstOrDefault(t => t.Id == project.TopicId)?.Title ?? "Đồ án chưa đặt tên",
                names.GetValueOrDefault(project.LecturerUserId, "Chưa có tên giảng viên"), project.Status.ToString(), active,
                project.StartAt, project.DeadlineAt, percent,
                ProgressDeadlinePolicy.Evaluate(project.StartAt, project.DeadlineAt, percent, now, active),
                active ? open.Length : 0, active ? revision.Length + journalRevision.Length : 0,
                weeklyAvailable ? weeklyCounts.GetValueOrDefault(project.Id) : null,
                active ? open.FirstOrDefault(m => m.Status != MilestoneStatus.SUBMITTED)?.Id : null,
                actions, upcoming.OrderBy(x => x.At).ThenBy(x => x.Id).ToArray(),
                feedback.OrderByDescending(f => f.At).ThenByDescending(f => f.Id).FirstOrDefault()));
        }
        return new(now, monday, sunday, weeklyAvailable, rows);
    }
}
