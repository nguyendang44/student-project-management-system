using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Endpoints;
public static partial class ProjectProgressV07Endpoints
{
    public sealed record CriterionCommentInput(Guid RequestId, string? Text);
    private static IResult CommentsUnavailable() => Results.Json(new { message = "Chưa bật nhận xét đầu việc. Chạy scripts/upgrade-milestone-criterion-comments.sql trong database ứng dụng rồi thử lại." }, statusCode:503);
    private static object CommentOutput(MilestoneCriterionComment c) => new { c.Id, c.CriterionId, c.ActorName, c.Text, c.CreatedAt };
    private static async Task<IResult> ReadCriterionComments(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var (milestone,project) = await CriterionScope(id,db,ct);
        if (milestone is null || project is null) return Results.NotFound();
        if (!CanRead(project,user)) return Results.Forbid();
        try {
            var ids = await db.MilestoneCriteria.Where(c=>c.MilestoneId==id && !c.IsDeleted).Select(c=>c.Id).ToArrayAsync(ct);
            // Bound each criterion independently, so an active task cannot hide other tasks' comments.
            var rows = new List<object>();
            foreach (var criterionId in ids) {
                var notes = await db.MilestoneCriterionComments.AsNoTracking().Where(c=>c.CriterionId==criterionId)
                    .OrderByDescending(c=>c.CreatedAt).ThenByDescending(c=>c.Id).Take(20).ToListAsync(ct);
                rows.AddRange(notes.Select(CommentOutput));
            }
            return Results.Ok(new { items=rows, limitPerCriterion=20 });
        } catch (DbException) { return CommentsUnavailable(); }
    }
    private static async Task<IResult> AddCriterionComment(Guid id, Guid criterionId, CriterionCommentInput? input,
        ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var (milestone,project) = await CriterionScope(id,db,ct);
        if (milestone is null || project is null) return Results.NotFound();
        if (!CanWrite(project,user,"Lecturer")) return Results.Forbid();
        if (!Active(project)) return Conflict("Đồ án đã hoàn thành hoặc hủy; không thể thêm nhận xét mới.");
        if (!await db.MilestoneCriteria.AnyAsync(c=>c.Id==criterionId && c.MilestoneId==id && !c.IsDeleted,ct)) return Results.NotFound();
        var text = Text(input?.Text);
        if (input is null || input.RequestId==Guid.Empty || text.Length is < 1 or > 1000 || text.Any(c=>char.IsControl(c) && c is not ('\r' or '\n' or '\t')))
            return Invalid("Nhận xét cần từ 1 đến 1000 ký tự và mã yêu cầu hợp lệ.");
        try {
            var previous = await db.MilestoneCriterionComments.AsNoTracking().SingleOrDefaultAsync(c=>c.Id==input.RequestId,ct);
            IResult Existing(MilestoneCriterionComment row) => row.CriterionId==criterionId && row.ActorUserId==Actor(user) && row.Text==text
                ? Results.Ok(CommentOutput(row)) : Conflict("Mã yêu cầu đã được dùng. Vui lòng gửi nhận xét bằng mã mới.");
            if (previous is not null) return Existing(previous);
            var comment = new MilestoneCriterionComment { Id=input.RequestId, CriterionId=criterionId, ActorUserId=Actor(user),
                ActorName=await db.Users.Where(u=>u.Id==Actor(user)).Select(u=>u.FullName).SingleAsync(ct), Text=text };
            db.MilestoneCriterionComments.Add(comment);
            try { await db.SaveChangesAsync(ct); }
            catch (DbUpdateException) {
                db.Entry(comment).State=EntityState.Detached;
                var saved=await db.MilestoneCriterionComments.AsNoTracking().SingleOrDefaultAsync(c=>c.Id==input.RequestId,ct);
                if (saved is not null) return Existing(saved);
                throw;
            }
            return Results.Ok(CommentOutput(comment));
        } catch (DbException) { return CommentsUnavailable(); }
    }
}
