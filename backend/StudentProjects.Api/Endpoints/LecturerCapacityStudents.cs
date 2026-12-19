using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;

public static partial class GlobalLecturerCapacityEndpoints
{
    private static async Task<IResult> Students(Guid lecturerId, ClaimsPrincipal principal,
        StudentProjectsDbContext db, HttpResponse response, CancellationToken ct)
    {
        if (!principal.IsInRole("Admin") &&
            (!Guid.TryParse(principal.FindFirstValue(ClaimTypes.NameIdentifier), out var actor) || actor != lecturerId))
            return Results.Forbid();

        response.Headers.CacheControl = "no-store";
        var exists = await (from u in db.Users.AsNoTracking()
                            join r in db.Roles.AsNoTracking() on u.RoleId equals r.Id
                            where u.Id == lecturerId && r.Name == "Lecturer"
                            select u.Id).AnyAsync(ct);
        if (!exists) return Results.NotFound();

        // Match the global capacity counter: one row per active project, across all periods.
        // Left joins keep a counted project visible even if its optional profile is missing.
        var rows = await (from p in db.Projects.AsNoTracking()
                          where p.LecturerUserId == lecturerId &&
                              p.Status != ProjectStatus.COMPLETED && p.Status != ProjectStatus.CANCELLED
                          join u in db.Users.AsNoTracking() on p.StudentUserId equals u.Id into users
                          from u in users.DefaultIfEmpty()
                          join s in db.Students.AsNoTracking() on p.StudentUserId equals s.UserId into profiles
                          from s in profiles.DefaultIfEmpty()
                          join t in db.Topics.AsNoTracking() on p.TopicId equals t.Id into topics
                          from t in topics.DefaultIfEmpty()
                          join r in db.RegistrationPeriods.AsNoTracking() on p.RegistrationPeriodId equals r.Id into periods
                          from r in periods.DefaultIfEmpty()
                          orderby u.FullName, p.Id
                          select new
                          {
                              ProjectId = p.Id, p.StudentUserId,
                              StudentName = u == null ? null : u.FullName,
                              StudentCode = s == null ? null : s.StudentCode,
                              TopicTitle = t == null ? null : t.Title,
                              PeriodName = r == null ? null : r.Name,
                              Status = p.Status.ToString()
                          }).ToListAsync(ct);
        return Results.Ok(rows);
    }
}
