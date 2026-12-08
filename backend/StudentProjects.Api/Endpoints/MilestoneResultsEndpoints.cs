using System.Security.Claims;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static partial class ProjectProgressV07Endpoints
{
    private static async Task<IResult> History(Guid id, ClaimsPrincipal principal,
        StudentProjectsDbContext db, CancellationToken ct)
    {
        var item = await db.Milestones.AsNoTracking().SingleOrDefaultAsync(m => m.Id == id, ct);
        if (item is null) return Results.NotFound();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == item.ProjectId, ct);
        if (project is null) return Results.NotFound();
        if (!CanRead(project, principal)) return Results.Forbid();
        var progress = await db.ProgressUpdates.AsNoTracking().Where(x => x.MilestoneId == id)
            .OrderBy(x => x.CreatedAt).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.PercentComplete, x.WorkDone, x.Note, x.CreatedAt }).ToListAsync(ct);
        var submissions = await db.MilestoneSubmissions.AsNoTracking().Where(x => x.MilestoneId == id)
            .OrderBy(x => x.SubmittedAt).ThenBy(x => x.Id)
            .Select(x => new { x.Id, x.ResultSummary, x.DocumentReference, x.SubmittedAt }).ToListAsync(ct);
        var reviews = await (from x in db.ProjectEvaluations.AsNoTracking().Where(x => x.MilestoneId == id)
            join u in db.Users.AsNoTracking() on x.LecturerUserId equals u.Id into users
            from u in users.DefaultIfEmpty()
            orderby x.CreatedAt, x.Id
            select new { x.Id, x.SubmissionId, x.Feedback, x.IsApproved, x.CreatedAt,
                x.LecturerUserId, LecturerName = u == null ? null : u.FullName }).ToListAsync(ct);
        // Current criterion evidence is independent of submission reviews. Do not infer an
        // approver/date from the assigned lecturer, UpdatedAt, or a nearby submission timestamp.
        var criteria = await db.MilestoneCriteria.AsNoTracking().Where(c => c.MilestoneId == id && !c.IsDeleted)
            .OrderBy(c => c.CreatedAt).ThenBy(c => c.Id).ToListAsync(ct);
        var ids = criteria.Select(c => c.Id).ToArray();
        var assessments = await db.MilestoneCriterionAssessments.AsNoTracking().Where(a => ids.Contains(a.CriterionId) &&
            (a.Source == "REVIEW" || a.Source == "AI" && a.Note == MilestoneAutoAssessment.EvidenceVersion)).ToListAsync(ct);
        var actorIds = assessments.Where(a => a.Source == "REVIEW").Select(a => a.ActorUserId).Distinct().ToArray();
        var actors = await db.Users.AsNoTracking().Where(u => actorIds.Contains(u.Id)).ToDictionaryAsync(u => u.Id, u => u.FullName, ct);
        var evidence = criteria.Select(c =>
        {
            var current = assessments.Where(a => a.CriterionId == c.Id && (!c.DefinitionChangedAt.HasValue || a.CreatedAt >= c.DefinitionChangedAt))
                .OrderByDescending(a => a.CreatedAt).ThenByDescending(a => a.Id).ToArray();
            var chosen = current.FirstOrDefault(a => a.Source == "REVIEW") ?? current.FirstOrDefault(a => a.Outcome == "full") ?? current.FirstOrDefault();
            return new { criterionId = c.Id, c.Title, outcome = MilestoneCriterionProgress.EffectiveOutcome(c, assessments),
                source = chosen?.Source, actorName = chosen?.Source == "REVIEW" ? actors.GetValueOrDefault(chosen.ActorUserId) : null,
                recordedAt = chosen?.CreatedAt, note = chosen?.Source == "REVIEW" ? chosen.Note : null };
        }).ToArray();
        return Results.Ok(new { Progress = progress, Submissions = submissions, Reviews = reviews, CriterionEvidence = evidence });
    }

    public sealed record SubmitInput(string? ResultSummary, string? DocumentReference, Guid? RequestId = null);
    public sealed record ReviewInput(bool IsApproved, string? Feedback, Guid? SubmissionId = null, Guid? RequestId = null);

    private static bool ValidResultLinks(string value)
    {
        if (!value.StartsWith("links:v1:", StringComparison.Ordinal)) return true; // Preserve legacy free-text references.
        try
        {
            using var json = JsonDocument.Parse(value[9..]);
            if (json.RootElement.ValueKind != JsonValueKind.Array || json.RootElement.GetArrayLength() is < 1 or > 5) return false;
            foreach (var row in json.RootElement.EnumerateArray())
            {
                if (row.ValueKind != JsonValueKind.Object || !row.TryGetProperty("label", out var label) || label.ValueKind != JsonValueKind.String ||
                    label.GetString()!.Length is < 1 or > 80 || !row.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String ||
                    !Uri.TryCreate(url.GetString(), UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") || !string.IsNullOrEmpty(uri.UserInfo)) return false;
            }
            return true;
        }
        catch (JsonException) { return false; }
    }

    private static async Task<IResult> Submit(Guid id, SubmitInput? req, ClaimsPrincipal principal,
        StudentProjectsDbContext db, CancellationToken ct)
    {
        var scope = await CriterionScope(id, db, ct);
        if (scope.Milestone is null || scope.Project is null) return Results.NotFound();
        if (!CanWrite(scope.Project, principal, "Student")) return Results.Forbid();
        if (req is null || req.RequestId == Guid.Empty || Text(req.ResultSummary).Length is < 1 or > 4000 || Text(req.DocumentReference).Length > 1000 || !ValidResultLinks(Text(req.DocumentReference)))
            return Invalid("Tóm tắt cần 1–4000 ký tự; tối đa 5 liên kết HTTP/HTTPS, tổng dữ liệu tài liệu tối đa 1000 ký tự.");
        await using var tx = db.Database.IsSqlServer() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (tx is not null && await LockCriterionMilestone(db, id, ct) is null) return Results.NotFound();
        var item = await db.Milestones.SingleAsync(m => m.Id == id, ct);
        var project = await db.Projects.SingleAsync(p => p.Id == item.ProjectId, ct);
        if (req.RequestId.HasValue)
        {
            var prior = await db.MilestoneSubmissions.AsNoTracking().SingleOrDefaultAsync(s => s.Id == req.RequestId, ct);
            if (prior is not null)
                return prior.MilestoneId == id && prior.SubmittedByStudentUserId == Actor(principal) &&
                    prior.ResultSummary == Text(req.ResultSummary) && prior.DocumentReference == Text(req.DocumentReference)
                    ? Results.Ok(new { item.Id, SubmissionId = prior.Id, Status = item.Status.ToString(), Replayed = true })
                    : Conflict("Mã bản nộp đã được sử dụng với nội dung khác. Hãy tải lại.");
        }
        if (!CanWrite(project, principal, "Student")) return Results.Forbid();
        if (item.ProposalStatus != "CONFIRMED" || !Active(project) || item.Status == MilestoneStatus.APPROVED)
            return Conflict("Milestone chưa được xác nhận kế hoạch, đã duyệt hoặc đồ án không còn hoạt động.");
        var submission = new MilestoneSubmission { Id = req.RequestId ?? Guid.NewGuid(), MilestoneId = id,
            SubmittedByStudentUserId = Actor(principal), ResultSummary = Text(req.ResultSummary),
            DocumentReference = Text(req.DocumentReference), SubmittedAt = DateTimeOffset.UtcNow };
        var isResubmission = item.Status == MilestoneStatus.SUBMITTED;
        db.MilestoneSubmissions.Add(submission);
        item.Status = MilestoneStatus.SUBMITTED; item.UpdatedAt = DateTimeOffset.UtcNow;
        if (project.Status is ProjectStatus.REGISTERED or ProjectStatus.DRAFT)
        { project.Status = ProjectStatus.IN_PROGRESS; project.UpdatedAt = DateTimeOffset.UtcNow; }
        Audit(db, Actor(principal), isResubmission ? "MILESTONE_RESUBMITTED" : "MILESTONE_SUBMITTED", "Milestone", id);
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Results.Ok(new { item.Id, SubmissionId = submission.Id, Status = item.Status.ToString() });
    }

    private static async Task<IResult> Review(Guid id, ReviewInput? req, ClaimsPrincipal principal,
        StudentProjectsDbContext db, CancellationToken ct)
    {
        var scope = await CriterionScope(id, db, ct);
        if (scope.Milestone is null || scope.Project is null) return Results.NotFound();
        if (!CanWrite(scope.Project, principal, "Lecturer")) return Results.Forbid();
        if (req is null || req.RequestId == Guid.Empty || req.SubmissionId == Guid.Empty || Text(req.Feedback).Length > 4000 || (!req.IsApproved && Text(req.Feedback).Length == 0))
            return Invalid("Yêu cầu chỉnh sửa phải có nhận xét. Nhận xét tối đa 4000 ký tự.");
        // Both submit and review acquire this same lock before reading the latest submission.
        // A newly uploaded version can never be approved through a stale UI selection.
        await using var tx = db.Database.IsSqlServer() ? await db.Database.BeginTransactionAsync(ct) : null;
        if (tx is not null && await LockCriterionMilestone(db, id, ct) is null) return Results.NotFound();
        var item = await db.Milestones.SingleAsync(m => m.Id == id, ct);
        var project = await db.Projects.SingleAsync(p => p.Id == item.ProjectId, ct);
        if (req.RequestId.HasValue)
        {
            var prior = await db.ProjectEvaluations.AsNoTracking().SingleOrDefaultAsync(r => r.Id == req.RequestId, ct);
            if (prior is not null)
                return prior.MilestoneId == id && prior.LecturerUserId == Actor(principal) && prior.IsApproved == req.IsApproved &&
                    prior.Feedback == Text(req.Feedback) && (!req.SubmissionId.HasValue || prior.SubmissionId == req.SubmissionId)
                    ? Results.Ok(new { item.Id, prior.SubmissionId, ReviewId = prior.Id, Status = item.Status.ToString(), Replayed = true })
                    : Conflict("Mã đánh giá đã được sử dụng với nội dung khác. Hãy tải lại.");
        }
        if (!CanWrite(project, principal, "Lecturer")) return Results.Forbid();
        if (!Active(project) || item.ProposalStatus != "CONFIRMED" || item.Status != MilestoneStatus.SUBMITTED)
            return Conflict("Chỉ được đánh giá Milestone đã xác nhận kế hoạch, đang chờ duyệt và thuộc đồ án đang hoạt động.");
        var latest = await db.MilestoneSubmissions.AsNoTracking().Where(s => s.MilestoneId == id)
            .OrderByDescending(s => s.SubmittedAt).ThenByDescending(s => s.Id).FirstOrDefaultAsync(ct);
        if (latest is null || req.SubmissionId.HasValue && req.SubmissionId != latest.Id)
            return Conflict("Bản nộp đã thay đổi. Hãy tải lại và xem bản mới nhất trước khi đánh giá.");
        if (req.IsApproved)
        {
            var criteria = await db.MilestoneCriteria.AsNoTracking().Where(c => c.MilestoneId == id && !c.IsDeleted).ToListAsync(ct);
            if (criteria.Count > 0)
            {
                var ids = criteria.Select(c => c.Id).ToArray();
                var assessments = await db.MilestoneCriterionAssessments.AsNoTracking().Where(a => ids.Contains(a.CriterionId) && a.Source == "REVIEW").ToListAsync(ct);
                if (MilestoneCriterionProgress.Calculate(criteria, assessments).Confirmed != 100)
                    return Conflict("Xác nhận đủ 100 điểm đầu việc trước khi duyệt Milestone.");
            }
        }
        var review = new ProjectEvaluation { Id = req.RequestId ?? Guid.NewGuid(), ProjectId = project.Id, MilestoneId = id,
            SubmissionId = latest.Id, LecturerUserId = Actor(principal), IsApproved = req.IsApproved, Feedback = Text(req.Feedback) };
        db.ProjectEvaluations.Add(review);
        item.Status = req.IsApproved ? MilestoneStatus.APPROVED : MilestoneStatus.REVISION_REQUIRED;
        if (req.IsApproved) item.PercentComplete = 100;
        item.UpdatedAt = DateTimeOffset.UtcNow;
        Audit(db, Actor(principal), req.IsApproved ? "MILESTONE_APPROVED" : "MILESTONE_REVISION_REQUIRED", "Milestone", id);
        var all = await db.Milestones.Where(m => m.ProjectId == project.Id).ToListAsync(ct);
        if (req.IsApproved && all.Count > 0 && all.All(m => m.Status == MilestoneStatus.APPROVED))
        { project.Status = ProjectStatus.COMPLETED; project.UpdatedAt = DateTimeOffset.UtcNow; }
        await db.SaveChangesAsync(ct);
        if (tx is not null) await tx.CommitAsync(ct);
        return Results.Ok(new { item.Id, review.SubmissionId, ReviewId = review.Id, Status = item.Status.ToString(), ProjectStatus = project.Status.ToString() });
    }
}
