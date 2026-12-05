using System.Data.Common;
using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Services;

public static class WeeklyNotificationLinks
{
    public static async Task<Dictionary<string,string>> ResolveAsync(StudentProjectsDbContext db, WeeklyReportsDbContext weekly,
        ClaimsPrincipal user, Guid actor, IEnumerable<string> types, CancellationToken ct)
    {
        var keys = types.Distinct().Select(type => (Type:type, Parts:type.Split(':')))
            .Where(x => x.Parts.Length == 3 && x.Parts[0] == "V08" && x.Parts[1] == "WEEKLY" && Guid.TryParseExact(x.Parts[2], "N", out _)).ToArray();
        var result = new Dictionary<string,string>();
        if (keys.Length == 0) return result;
        var ids = keys.Select(x => Guid.ParseExact(x.Parts[2], "N")).ToArray();
        try
        {
            var reports = await weekly.Reports.AsNoTracking().Where(w => ids.Contains(w.Id)).Select(w => new {w.Id,w.ProjectId}).ToListAsync(ct);
            var projectIds = reports.Select(w => w.ProjectId).Distinct().ToArray();
            var accessible = await db.Projects.AsNoTracking().Where(p => projectIds.Contains(p.Id) &&
                (user.IsInRole("Admin") || p.LecturerUserId == actor && user.IsInRole("Lecturer") || p.StudentUserId == actor && user.IsInRole("Student")))
                .Select(p => p.Id).ToListAsync(ct);
            var allowed = accessible.ToHashSet();
            var byId = reports.Where(w => allowed.Contains(w.ProjectId)).ToDictionary(w => w.Id);
            foreach (var key in keys)
                if (byId.TryGetValue(Guid.ParseExact(key.Parts[2], "N"), out var report))
                    result[key.Type] = $"/ai-analysis?projectId={report.ProjectId:D}&tab=history&weeklyReportId={report.Id:D}";
        }
        catch (DbException) { /* Missing/deleted uploads do not prevent other notification links. */ }
        return result;
    }
}
