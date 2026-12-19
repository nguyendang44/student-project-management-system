using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static class StaffTopicRequestsEndpoint
{
    public sealed record Row(Guid Id, string Source, Guid TopicId, string TopicTitle,
        string Description, string? Objective, string? ExpectedContent, string? ProposedTechnology,
        Guid StudentUserId, string StudentName, string? StudentCode, Guid? LecturerUserId,
        string? LecturerName, string PeriodName, string Status, bool IsCombined,
        string? DraftTitle, string? DraftDescription, string? DraftObjective, string? DraftExpectedContent,
        string? DraftProposedTechnology, string? RejectionReason, DateTimeOffset CreatedAt,
        DateTimeOffset UpdatedAt, Guid? ProjectId, bool CanReview);

    public static async Task<IResult> Get(ClaimsPrincipal user, StudentProjectsDbContext db,
        HttpResponse response, CancellationToken ct)
    {
        if (!Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var actor)) return Results.Unauthorized();
        var admin = user.IsInRole("Admin");
        if (!admin && !user.IsInRole("Lecturer")) return Results.Forbid();
        response.Headers.CacheControl = "no-store";
        var requestQuery = db.LecturerRequests.AsNoTracking();
        if (!admin) requestQuery = requestQuery.Where(r => r.LecturerUserId == actor);
        var requests = await requestQuery.ToListAsync(ct);
        // Preserve the legacy topic-registration visibility rules. No period selection is required to read.
        var registrationQuery = db.TopicRegistrations.AsNoTracking();
        if (!admin) registrationQuery = registrationQuery.Where(r => db.Topics.Any(t => t.Id == r.TopicId &&
            (t.Status == TopicStatus.PUBLISHED || t.ProposedByUserId == actor ||
             db.Users.Any(u => u.Id == t.ProposedByUserId && u.RoleId == RoleIds.Admin))));
        var registrations = await registrationQuery.ToListAsync(ct);
        var topicIds = requests.Select(r => r.TopicId).Concat(registrations.Select(r => r.TopicId)).Distinct().ToArray();
        var topics = await db.Topics.AsNoTracking().Where(t => topicIds.Contains(t.Id)).ToDictionaryAsync(t => t.Id, ct);
        var peopleIds = requests.SelectMany(r => new[] { r.StudentUserId, r.LecturerUserId })
            .Concat(registrations.Select(r => r.StudentUserId)).Concat(topics.Values.Select(t => t.ProposedByUserId)).Distinct().ToArray();
        var people = await db.Users.AsNoTracking().Where(u => peopleIds.Contains(u.Id))
            .Select(u => new { u.Id, u.FullName, u.RoleId }).ToDictionaryAsync(u => u.Id, ct);
        var codes = await db.Students.AsNoTracking().Where(s => peopleIds.Contains(s.UserId)).ToDictionaryAsync(s => s.UserId, s => s.StudentCode, ct);
        var periodIds = requests.Select(r => r.RegistrationPeriodId).Concat(registrations.Select(r => r.RegistrationPeriodId)).Distinct().ToArray();
        var periods = await db.RegistrationPeriods.AsNoTracking().Where(p => periodIds.Contains(p.Id)).ToDictionaryAsync(p => p.Id, p => p.Name, ct);
        var projectQuery = db.Projects.AsNoTracking().Where(p => topicIds.Contains(p.TopicId));
        if (!admin) projectQuery = projectQuery.Where(p => p.LecturerUserId == actor);
        var projects = await projectQuery.Select(p => new { p.Id, p.TopicId, p.StudentUserId, p.LecturerUserId,
            p.RegistrationPeriodId, p.AcceptedLecturerRequestId, p.CreatedAt,
            LecturerName = db.Users.Where(u => u.Id == p.LecturerUserId).Select(u => u.FullName).FirstOrDefault() }).ToListAsync(ct);
        var result = new List<Row>();
        foreach (var r in requests)
        {
            topics.TryGetValue(r.TopicId, out var t);
            // An exact accepted-request relationship avoids linking another period or another lecturer's project.
            var project = r.Status == RequestStatus.ACCEPTED
                ? projects.SingleOrDefault(p => p.AcceptedLecturerRequestId == r.Id && p.StudentUserId == r.StudentUserId &&
                    p.LecturerUserId == r.LecturerUserId && p.TopicId == r.TopicId && p.RegistrationPeriodId == r.RegistrationPeriodId) : null;
            result.Add(new Row(r.Id, "request", r.TopicId, t?.Title ?? "Chưa cập nhật", t?.Description ?? "",
                t?.Objective, t?.ExpectedContent, t?.ProposedTechnology, r.StudentUserId,
                people.GetValueOrDefault(r.StudentUserId)?.FullName ?? "Chưa cập nhật", codes.GetValueOrDefault(r.StudentUserId),
                r.LecturerUserId, people.GetValueOrDefault(r.LecturerUserId)?.FullName,
                periods.GetValueOrDefault(r.RegistrationPeriodId, "Chưa cập nhật"), r.Status.ToString(), r.IsCombined,
                r.DraftTitle, r.DraftDescription, r.DraftObjective, r.DraftExpectedContent, r.DraftProposedTechnology,
                r.RejectionReason, r.CreatedAt, r.UpdatedAt, project?.Id, !admin && r.LecturerUserId == actor && r.Status == RequestStatus.PENDING));
        }
        var confirmed = requests.Where(r => r.Status == RequestStatus.ACCEPTED)
            .Select(r => (r.TopicId, r.StudentUserId, r.RegistrationPeriodId)).ToHashSet();
        foreach (var r in registrations)
        {
            // Selecting a lecturer also creates an accepted topic-registration row. Show that outcome once.
            if (r.Status == RequestStatus.ACCEPTED && confirmed.Contains((r.TopicId, r.StudentUserId, r.RegistrationPeriodId))) continue;
            topics.TryGetValue(r.TopicId, out var t);
            var project = r.Status == RequestStatus.ACCEPTED
                ? projects.Where(p => p.TopicId == r.TopicId && p.StudentUserId == r.StudentUserId && p.RegistrationPeriodId == r.RegistrationPeriodId)
                    .OrderByDescending(p => p.CreatedAt).ThenBy(p => p.Id).FirstOrDefault() : null;
            var author = t is null ? null : people.GetValueOrDefault(t.ProposedByUserId);
            var canReview = !admin && r.Status == RequestStatus.PENDING && t is not null &&
                (author?.RoleId == RoleIds.Lecturer ? t.ProposedByUserId == actor :
                    t.Status == TopicStatus.PUBLISHED || t.ProposedByUserId == actor || author?.RoleId == RoleIds.Admin);
            result.Add(new Row(r.Id, "registration", r.TopicId, t?.Title ?? "Chưa cập nhật", t?.Description ?? "",
                t?.Objective, t?.ExpectedContent, t?.ProposedTechnology, r.StudentUserId,
                people.GetValueOrDefault(r.StudentUserId)?.FullName ?? "Chưa cập nhật", codes.GetValueOrDefault(r.StudentUserId),
                project?.LecturerUserId, project?.LecturerName,
                periods.GetValueOrDefault(r.RegistrationPeriodId, "Chưa cập nhật"), r.Status.ToString(), false,
                null, null, null, null, null, null, r.CreatedAt, r.UpdatedAt, project?.Id, canReview));
        }
        return Results.Ok(result.OrderByDescending(r => r.CreatedAt).ThenBy(r => r.Id));
    }
}
