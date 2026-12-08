using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Services;

/// <summary>
/// Resolves existing v0.8 notification event keys to internal, authorized deep links.
/// Works for historic notifications and does not require notification schema changes.
/// Missing/deleted objects or inaccessible Projects produce no link.
/// </summary>
public static class V08NotificationLinks
{
    public static async Task<Dictionary<string, string>> ResolveAsync(
        StudentProjectsDbContext db, ClaimsPrincipal user, Guid actor,
        IEnumerable<string> types, CancellationToken ct)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var keys = types.Distinct(StringComparer.Ordinal).ToArray();
        var milestoneIds = new HashSet<Guid>();
        var projectIds = new HashSet<Guid>();
        var criterionIds = new HashSet<Guid>();
        var submissionIds = new HashSet<Guid>();
        var reviewIds = new HashSet<Guid>();
        var auditIds = new HashSet<Guid>();
        var requestIds = new HashSet<Guid>();
        var requestEventIds = new HashSet<Guid>();
        var parsed = new Dictionary<string, (string Kind, Guid EventId)>(StringComparer.Ordinal);

        foreach (var type in keys)
        {
            var fields = type.Split(':');
            if (fields.Length < 3 || fields[0] != "V08" || !Guid.TryParseExact(fields[2], "N", out var id))
                continue;
            var kind = fields[1];
            if (kind == "REGDUE") { if(user.IsInRole("Student")) result[type]="/topic-registrations"; continue; }
            if (kind == "REQ") requestIds.Add(id);
            else if (kind == "REQEV") requestEventIds.Add(id);
            else if (kind is "DUE" or "LATE") milestoneIds.Add(id);
            else if (kind is "PDUE" or "PLATE" or "PRISK") projectIds.Add(id);
            else if (kind is "CDUE" or "CLATE" or "CREVIEW" or "CRISK") criterionIds.Add(id);
            else if (kind == "SUB") submissionIds.Add(id);
            else if (kind == "REVIEW") reviewIds.Add(id);
            else if (kind is "PLAN" or "MEET" or "MEETOK" or "PDEAD" or "CDEAD") auditIds.Add(id);
            else continue;
            parsed[type] = (kind, id);
        }
        if (parsed.Count == 0) return result;

        // V094_REQUEST_DEEPLINKS: request links need their own participant authorization;
        // a LecturerRequest can exist before any Project has been created.
        var requestEvents = await db.AuditEntries.AsNoTracking()
            .Where(a => requestEventIds.Contains(a.Id) && a.EntityName == "LecturerRequest")
            .Select(a => new { a.Id, a.EntityId, a.Action }).ToDictionaryAsync(a => a.Id, ct);
        foreach (var entry in requestEvents.Values)
            if (entry.EntityId.HasValue) requestIds.Add(entry.EntityId.Value);
        var isAdmin = user.IsInRole("Admin");
        var requestRows = await db.LecturerRequests.AsNoTracking()
            .Where(r => requestIds.Contains(r.Id) &&
                (r.StudentUserId == actor || r.LecturerUserId == actor || isAdmin))
            .Select(r => new { r.Id, r.StudentUserId, r.LecturerUserId })
            .ToDictionaryAsync(r => r.Id, ct);

        var submissions = await db.MilestoneSubmissions.AsNoTracking()
            .Where(s => submissionIds.Contains(s.Id))
            .Select(s => new { s.Id, s.MilestoneId }).ToDictionaryAsync(s => s.Id, ct);
        foreach (var submission in submissions.Values) milestoneIds.Add(submission.MilestoneId);

        var reviews = await db.ProjectEvaluations.AsNoTracking()
            .Where(r => reviewIds.Contains(r.Id))
            .Select(r => new { r.Id, r.ProjectId, r.MilestoneId }).ToDictionaryAsync(r => r.Id, ct);
        foreach (var review in reviews.Values)
            if (review.MilestoneId.HasValue) milestoneIds.Add(review.MilestoneId.Value);

        var audits = await db.AuditEntries.AsNoTracking()
            .Where(a => auditIds.Contains(a.Id))
            .Select(a => new { a.Id, a.EntityName, a.EntityId }).ToDictionaryAsync(a => a.Id, ct);
        var meetingIds = new HashSet<Guid>();
        foreach (var audit in audits.Values)
        {
            if (!audit.EntityId.HasValue) continue;
            if (audit.EntityName == "Milestone") milestoneIds.Add(audit.EntityId.Value);
            if (audit.EntityName == "Project") projectIds.Add(audit.EntityId.Value);
            if (audit.EntityName == "MilestoneCriterion") criterionIds.Add(audit.EntityId.Value);
            if (audit.EntityName == "GuidanceSession") meetingIds.Add(audit.EntityId.Value);
        }

        var criterionMilestones = criterionIds.Count == 0 ? new Dictionary<Guid, Guid>() :
            await db.MilestoneCriteria.AsNoTracking().Where(c => criterionIds.Contains(c.Id) && !c.IsDeleted)
                .ToDictionaryAsync(c => c.Id, c => c.MilestoneId, ct);
        foreach (var id in criterionMilestones.Values) milestoneIds.Add(id);

        var milestones = await db.Milestones.AsNoTracking()
            .Where(m => milestoneIds.Contains(m.Id))
            .Select(m => new { m.Id, m.ProjectId }).ToDictionaryAsync(m => m.Id, ct);
        var meetings = await db.GuidanceSessions.AsNoTracking()
            .Where(g => meetingIds.Contains(g.Id))
            .Select(g => new { g.Id, g.ProjectId }).ToDictionaryAsync(g => g.Id, ct);

        // A notification belongs to its recipient, but the target Project is checked again:
        // access may have changed since the event was created.
        var accessible = user.IsInRole("Admin")
            ? await db.Projects.AsNoTracking().Select(p => p.Id).ToHashSetAsync(ct)
            : await db.Projects.AsNoTracking()
                .Where(p => p.StudentUserId == actor || p.LecturerUserId == actor)
                .Select(p => p.Id).ToHashSetAsync(ct);

        foreach (var (type, entry) in parsed)
        {
            if (entry.Kind is "REQ" or "REQEV")
            {
                var requestId = entry.EventId;
                string? action = null;
                if (entry.Kind == "REQEV")
                {
                    if (!requestEvents.TryGetValue(entry.EventId, out var requestEvent) ||
                        requestEvent.EntityId is not Guid originalId) continue;
                    requestId = originalId;
                    action = requestEvent.Action;
                }
                if (!requestRows.TryGetValue(requestId, out var request)) continue;
                if (user.IsInRole("Student") && request.StudentUserId != actor) continue;
                if (user.IsInRole("Lecturer") && request.LecturerUserId != actor) continue;
                if (action == "LECTURER_OFFERED_SUPERVISION" && user.IsInRole("Student"))
                    result[type] = $"/lecturer-confirmation?requestId={requestId:D}";
                else if (action == "JOINT_APPLICATION_REVISION_REQUIRED" && user.IsInRole("Student"))
                    result[type] = $"/topic-registrations?revisionId={requestId:D}";
                else
                    result[type] = $"/lecturer-requests?requestId={requestId:D}";
                continue;
            }
            Guid projectId = Guid.Empty;
            Guid milestoneId = Guid.Empty;
            Guid meetingId = Guid.Empty;
            string page = "";
            var criterionId = entry.EventId;
            if (entry.Kind == "CDEAD" && audits.TryGetValue(entry.EventId, out var criterionAudit) &&
                criterionAudit.EntityName == "MilestoneCriterion" && criterionAudit.EntityId.HasValue)
                criterionId = criterionAudit.EntityId.Value;
            if ((entry.Kind is "CDUE" or "CLATE" or "CDEAD" or "CREVIEW" or "CRISK") &&
                criterionMilestones.TryGetValue(criterionId, out var criterionMilestoneId) &&
                milestones.TryGetValue(criterionMilestoneId, out var criterionMilestone))
            {
                projectId = criterionMilestone.ProjectId;
                milestoneId = criterionMilestone.Id;
                page = "progress";
            }
            else if (entry.Kind == "PRISK" && projectIds.Contains(entry.EventId))
            {
                projectId = entry.EventId;
                page = "progress";
            }
            else if ((entry.Kind is "PDUE" or "PLATE") && projectIds.Contains(entry.EventId))
            {
                projectId = entry.EventId;
                page = "milestones";
            }
            else if (entry.Kind == "PDEAD" && audits.TryGetValue(entry.EventId, out var deadlineAudit) &&
                deadlineAudit.EntityName == "Project" && deadlineAudit.EntityId is Guid deadlineProjectId)
            {
                projectId = deadlineProjectId;
                page = "milestones";
            }
            else if ((entry.Kind is "DUE" or "LATE") && milestones.TryGetValue(entry.EventId, out var direct))
            {
                projectId = direct.ProjectId;
                milestoneId = direct.Id;
                page = user.IsInRole("Student") ? "progress" : "milestones";
            }
            else if (entry.Kind == "SUB" && submissions.TryGetValue(entry.EventId, out var submission)
                && milestones.TryGetValue(submission.MilestoneId, out var submittedMilestone))
            {
                projectId = submittedMilestone.ProjectId;
                milestoneId = submittedMilestone.Id;
                page = "evaluations";
            }
            else if (entry.Kind == "REVIEW" && reviews.TryGetValue(entry.EventId, out var review))
            {
                // A project-level review without a Milestone cannot identify the
                // exact result page, so do not create a misleading deep link.
                if (!review.MilestoneId.HasValue ||
                    !milestones.TryGetValue(review.MilestoneId.Value, out var reviewed) ||
                    reviewed.ProjectId != review.ProjectId) continue;
                projectId = reviewed.ProjectId;
                milestoneId = reviewed.Id;
                page = "submissions";
            }
            else if ((entry.Kind is "PLAN" or "MEET" or "MEETOK")
                && audits.TryGetValue(entry.EventId, out var audit) && audit.EntityId.HasValue)
            {
                if (entry.Kind == "PLAN" && audit.EntityName == "Milestone"
                    && milestones.TryGetValue(audit.EntityId.Value, out var planned))
                {
                    projectId = planned.ProjectId;
                    milestoneId = planned.Id;
                    page = "milestones";
                }
                else if ((entry.Kind is "MEET" or "MEETOK") && audit.EntityName == "GuidanceSession"
                    && meetings.TryGetValue(audit.EntityId.Value, out var meeting))
                {
                    projectId = meeting.ProjectId;
                    meetingId = meeting.Id;
                    page = "guidance";
                }
            }
            if (projectId == Guid.Empty || !accessible.Contains(projectId) || page.Length == 0) continue;
            var link = $"/{page}?projectId={projectId:D}";
            if (milestoneId != Guid.Empty) link += $"&milestoneId={milestoneId:D}";
            if (meetingId != Guid.Empty) link += $"&entryId={meetingId:D}";
            result[type] = link;
        }
        return result;
    }
}
