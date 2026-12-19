using System.Security.Claims;
using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static partial class V08Endpoints
{
    public static void MapV08Endpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1/v08").RequireAuthorization(p => p.RequireRole("Student", "Lecturer", "Admin"));
        api.MapGet("/notifications", Notifications);
        api.MapPost("/notifications/{id:guid}/read", ReadNotification);
        api.MapPost("/notifications/read-all", ReadAll);
        api.MapPost("/notifications/read", MarkNotificationsRead);
        api.MapGet("/dashboard", Dashboard);
        api.MapGet("/admin-dashboard", AdminDashboard).RequireAuthorization(p => p.RequireRole("Admin"));
        api.MapGet("/proposal-archive", ProposalArchive).RequireAuthorization(p => p.RequireRole("Admin"));
        api.MapGet("/projects/{projectId:guid}/guidance", Guidance);
        api.MapPost("/projects/{projectId:guid}/guidance", CreateGuidance);
        api.MapPost("/guidance/{id:guid}/confirm", ConfirmGuidance);
        api.MapGet("/projects/{projectId:guid}/guidance-context", GuidanceContext);
        api.MapPut("/guidance/{id:guid}", UpdateGuidance);
        api.MapPost("/guidance/{id:guid}/review", ReviewGuidance);
        api.MapPost("/guidance/{id:guid}/task", CreateGuidanceTask);
    }

    /// <summary>Keep the original module URLs working by reusing the v0.8 handlers.</summary>
    public static void MapLegacyV08Endpoints(this IEndpointRouteBuilder app)
    {
        var api = app.MapGroup("/api/v1").RequireAuthorization(p => p.RequireRole("Student", "Lecturer", "Admin"));
        api.MapGet("/dashboard", Dashboard);
        api.MapGet("/notifications", Notifications);
        api.MapGet("/notifications/{id:guid}", GetNotification);
    }
    private static Guid Actor(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    private static bool CanRead(Project p, ClaimsPrincipal user) => user.IsInRole("Admin") ||
        (user.IsInRole("Student") && p.StudentUserId == Actor(user)) ||
        (user.IsInRole("Lecturer") && p.LecturerUserId == Actor(user));
    private static bool CanWrite(Project p, ClaimsPrincipal user) =>
        (user.IsInRole("Student") && p.StudentUserId == Actor(user)) ||
        (user.IsInRole("Lecturer") && p.LecturerUserId == Actor(user));
    private static IResult Bad(string message) => Results.BadRequest(new { code = "INVALID_DATA", message });

    private static async Task<IResult> Notifications(ClaimsPrincipal user, StudentProjectsDbContext db,
        V08NotificationEngine engine, WeeklyReportsDbContext weekly, int? page, int? pageSize, CancellationToken ct)
    {
        var actor = Actor(user);
        if (actor == Guid.Empty) return Results.Unauthorized();
        var currentPage = page ?? 1; var size = pageSize ?? 50;
        if (currentPage is < 1 or > 100000 || size is < 1 or > 100) return Bad("Trang hoặc kích thước danh sách không hợp lệ.");
        await engine.RefreshAsync(ct);
        var total = await db.Notifications.AsNoTracking().CountAsync(n => n.RecipientUserId == actor && n.Type.StartsWith("V08:"), ct);
        var rows = await db.Notifications.AsNoTracking().Where(n => n.RecipientUserId == actor && n.Type.StartsWith("V08:"))
            .OrderByDescending(n => n.CreatedAt).ThenByDescending(n => n.Id).Skip((currentPage - 1) * size).Take(size)
            .Select(n => new { n.Id, n.Type, n.Message, n.IsRead, n.CreatedAt }).ToListAsync(ct);
        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.RecipientUserId == actor && !n.IsRead && n.Type.StartsWith("V08:"), ct);
        // V0804_NOTIFICATION_LINKS: resolve historic notifications to their original objects, with permission checks.
        var targets = await V08NotificationLinks.ResolveAsync(db, user, actor, rows.Select(n => n.Type), ct);
        var weeklyTargets = await WeeklyNotificationLinks.ResolveAsync(db, weekly, user, actor, rows.Select(n => n.Type), ct);
        foreach (var pair in weeklyTargets) targets[pair.Key] = pair.Value;
        var linked = rows.Select(n => new { n.Id, n.Type, n.Message, n.IsRead, n.CreatedAt,
            TargetUrl = targets.TryGetValue(n.Type, out var destination) ? destination : (string?)null });
        return Results.Ok(new { Items = linked, UnreadCount = unread, Total = total, Page = currentPage, PageSize = size, HasMore = currentPage * size < total });
    }

    private static async Task<IResult> GetNotification(Guid id, ClaimsPrincipal user,
        StudentProjectsDbContext db, CancellationToken ct)
    {
        var actor = Actor(user);
        if (actor == Guid.Empty) return Results.Unauthorized();
        var item = await db.Notifications.AsNoTracking()
            .Where(n => n.Id == id && n.RecipientUserId == actor && n.Type.StartsWith("V08:"))
            .Select(n => new { n.Id, n.Type, n.Message, n.IsRead, n.CreatedAt, n.UpdatedAt })
            .SingleOrDefaultAsync(ct);
        return item is null ? Results.NotFound() : Results.Ok(item);
    }
    private static async Task<IResult> ReadNotification(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var n = await db.Notifications.FirstOrDefaultAsync(n => n.Id == id && n.RecipientUserId == Actor(user) && n.Type.StartsWith("V08:"), ct);
        if (n == null) return Results.NotFound();
        n.IsRead = true;
        n.UpdatedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        return Results.NoContent();
    }
    private static async Task<IResult> ReadAll(ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var actor = Actor(user);
        if (actor == Guid.Empty) return Results.Unauthorized();
        var pending = db.Notifications.Where(n => n.RecipientUserId == actor && !n.IsRead && n.Type.StartsWith("V08:"));
        var now = DateTimeOffset.UtcNow;
        if (db.Database.IsRelational())
            await pending.ExecuteUpdateAsync(s => s.SetProperty(x => x.IsRead, true).SetProperty(x => x.UpdatedAt, now), ct);
        else
        {
            foreach (var row in await pending.ToListAsync(ct)) { row.IsRead = true; row.UpdatedAt = now; }
            await db.SaveChangesAsync(ct);
        }
        var unread = await db.Notifications.AsNoTracking().CountAsync(n => n.RecipientUserId == actor && !n.IsRead && n.Type.StartsWith("V08:"), ct);
        return Results.Ok(new { UnreadCount = unread });
    }
    private static async Task<IResult> Dashboard(ClaimsPrincipal user, StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var actor = Actor(user);
        var query = db.Projects.AsNoTracking();
        if (user.IsInRole("Student")) query = query.Where(p => p.StudentUserId == actor);
        else if (user.IsInRole("Lecturer")) query = query.Where(p => p.LecturerUserId == actor);
        else if (!user.IsInRole("Admin")) return Results.Forbid();
        var projects = await query.ToListAsync(ct);
        var ids = projects.Select(p => p.Id).ToArray();
        var milestones = await db.Milestones.AsNoTracking().Where(m => ids.Contains(m.ProjectId)).ToListAsync(ct);
        var now = DateTimeOffset.UtcNow;
        var pendingPlans = milestones.Count(m => m.ProposalStatus == "PENDING_REVIEW");
        var pendingReviews = milestones.Count(m => m.ProposalStatus == "CONFIRMED" && m.Status == MilestoneStatus.SUBMITTED);
        var revisions = milestones.Count(m => m.ProposalStatus == "CHANGES_REQUESTED" || m.Status == MilestoneStatus.REVISION_REQUIRED);
        var activeProjects = projects.Where(p => p.Status != ProjectStatus.COMPLETED && p.Status != ProjectStatus.CANCELLED).ToArray();
        var milestoneIds = milestones.Select(m => m.Id).ToArray();
        var criteria = await db.MilestoneCriteria.AsNoTracking().Where(c => !c.IsDeleted && milestoneIds.Contains(c.MilestoneId)).ToListAsync(ct);
        var criterionIds = criteria.Select(c => c.Id).ToArray();
        var assessments = await db.MilestoneCriterionAssessments.AsNoTracking().Where(a => criterionIds.Contains(a.CriterionId) &&
            (a.Source != "AI" || a.Note == MilestoneAutoAssessment.EvidenceVersion)).ToListAsync(ct);
        var topicIds = projects.Select(p => p.TopicId).Distinct().ToArray();
        var titles = await db.Topics.AsNoTracking().Where(t => topicIds.Contains(t.Id))
            .ToDictionaryAsync(t => t.Id, t => t.Title, ct);
        var studentIds = projects.Select(p => p.StudentUserId).Distinct().ToArray();
        var students = await db.Users.AsNoTracking().Where(u => studentIds.Contains(u.Id))
            .ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var today = now.ToOffset(TimeSpan.FromHours(7)).Date;
        var schedules = activeProjects.Select(p =>
        {
            var percent = ProjectEvidenceProgress.Calculate(milestones.Where(m => m.ProjectId == p.Id), criteria, assessments);
            return new { p.Id, ProjectId = p.Id, Title = titles.GetValueOrDefault(p.TopicId, "Đồ án"), StudentName = students.GetValueOrDefault(p.StudentUserId, "Chưa có tên sinh viên"),
                p.StartAt, p.DeadlineAt, Percent = percent,
                Warning = ProgressDeadlinePolicy.Evaluate(p.StartAt, p.DeadlineAt, percent, now) };
        }).OrderBy(p => p.DeadlineAt ?? DateTimeOffset.MaxValue).ToArray();
        var overdue = schedules.Count(p => p.DeadlineAt.HasValue &&
            p.DeadlineAt.Value.ToOffset(TimeSpan.FromHours(7)).Date < today && p.Percent != 100m);
        var upcoming = schedules.Where(p => p.DeadlineAt.HasValue &&
            p.DeadlineAt.Value.ToOffset(TimeSpan.FromHours(7)).Date >= today &&
            p.DeadlineAt.Value.ToOffset(TimeSpan.FromHours(7)).Date <= today.AddDays(7)).ToArray();
        var pendingGuidance = await db.GuidanceSessions.AsNoTracking().CountAsync(g => ids.Contains(g.ProjectId) && g.LecturerConfirmedAt == null && g.ReviewStatus != "CHANGES_REQUESTED", ct);
        object? lecturerOverview = null;
        if (user.IsInRole("Lecturer"))
        {
            var activeIds = activeProjects.Select(p => p.Id).ToHashSet();
            var projectById = activeProjects.ToDictionary(p => p.Id);
            string Student(Guid id) => students.GetValueOrDefault(projectById[id].StudentUserId, "Chưa có tên sinh viên");
            string ProjectTitle(Guid id) => titles.GetValueOrDefault(projectById[id].TopicId, "Đồ án");
            var activeMilestones = milestones.Where(m => activeIds.Contains(m.ProjectId)).ToArray();
            var reviews = activeMilestones.Where(m => m.ProposalStatus == "CONFIRMED" && m.Status == MilestoneStatus.SUBMITTED)
                .OrderBy(m => m.DeadlineAt).ThenBy(m => m.Id).Select(m => new { m.ProjectId, MilestoneId = m.Id, Title = m.Title, StudentName = Student(m.ProjectId) }).ToArray();
            var plans = activeMilestones.Where(m => m.ProposalStatus == "PENDING_REVIEW")
                .OrderBy(m => m.DeadlineAt).ThenBy(m => m.Id).Select(m => new { m.ProjectId, MilestoneId = m.Id, Title = m.Title, StudentName = Student(m.ProjectId) }).ToArray();
            var activeArray = activeIds.ToArray();
            var guidance = await db.GuidanceSessions.AsNoTracking().Where(g => activeArray.Contains(g.ProjectId) && g.LecturerConfirmedAt == null && g.ReviewStatus != "CHANGES_REQUESTED")
                .OrderBy(g => g.MeetingAt).ThenBy(g => g.Id).Select(g => new { g.Id, g.ProjectId, g.MeetingAt }).ToListAsync(ct);
            var limits = await db.LecturerCapacities.AsNoTracking().Where(c => c.LecturerUserId == actor)
                .Select(c => c.MaxStudents).ToListAsync(ct);
            int? weeklyPending = null;
            object[] weeklyItems = [];
            try
            {
                // Count uploaded reports without a saved comparison attached to that submission.
                // Never fetch FileContent, call Ollama, or treat a standalone comparison as a submitted report assessment.
                var pending = weekly.Reports.AsNoTracking().Where(w => activeArray.Contains(w.ProjectId) &&
                    !weekly.Comparisons.Any(c => c.ProjectId == w.ProjectId && c.WeeklyReportId == w.Id));
                weeklyPending = await pending.CountAsync(ct);
                var newest = await pending.OrderByDescending(w => w.CreatedAt).ThenByDescending(w => w.Id).Take(10)
                    .Select(w => new { w.Id, w.ProjectId, w.Title, w.CreatedAt }).ToListAsync(ct);
                weeklyItems = newest.Select(w => (object)new { w.Id, w.ProjectId, w.Title, StudentName = Student(w.ProjectId) }).ToArray();
            }
            catch (DbException) { weeklyPending = null; weeklyItems = []; /* Missing tables or unavailable DB: never show a false zero. */ }
            lecturerOverview = new
            {
                ActiveProjectCount = activeProjects.Length, PendingReviews = reviews.Length, PendingPlans = plans.Length,
                PendingGuidance = guidance.Count, WeeklyPending = weeklyPending,
                Capacity = new { CurrentStudents = activeProjects.Length, MaxStudents = limits.Count == 0 ? (int?)null : limits.Max() },
                Reviews = reviews.Take(10), Plans = plans.Take(10), WeeklyItems = weeklyItems,
                Guidance = guidance.Take(10).Select(g => new { g.ProjectId, EntryId = g.Id, Title = ProjectTitle(g.ProjectId), StudentName = Student(g.ProjectId) }),
                UpcomingMilestones = activeMilestones.Where(m => m.ProposalStatus == "CONFIRMED" && m.Status != MilestoneStatus.APPROVED &&
                    // Compare instants within Vietnam calendar boundaries; an unset MaxValue deadline must not be converted to UTC+7.
                    m.DeadlineAt >= new DateTimeOffset(today, TimeSpan.FromHours(7)) &&
                    m.DeadlineAt < new DateTimeOffset(today.AddDays(8), TimeSpan.FromHours(7)))
                    .OrderBy(m => m.DeadlineAt).ThenBy(m => m.Id).Take(10)
                    .Select(m => new { m.ProjectId, MilestoneId = m.Id, Title = m.Title, StudentName = Student(m.ProjectId), m.DeadlineAt })
            };
        }
        var studentOverview = user.IsInRole("Student") ? await StudentDashboardData.BuildAsync(db, weekly, actor,
            projects, milestones, criteria, assessments, now, ct) : null;
        return Results.Ok(new {
            ProjectCount = projects.Count, PendingPlans = pendingPlans, PendingReviews = pendingReviews,
            Revisions = revisions, Overdue = overdue, UpcomingCount = upcoming.Length, Upcoming = upcoming, Schedules = schedules,
            AtRisk = schedules.Count(p => p.Warning is not null && (p.Warning.Level is "warning" or "danger") && p.Warning.Code != "OVERDUE"),
            PendingGuidance = pendingGuidance, LecturerOverview = lecturerOverview, StudentOverview = studentOverview
        });
    }
}
