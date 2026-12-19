using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Endpoints;
public static partial class TopicEndpoints
{
    public sealed record CalendarPeriodInput(string? Name, DateOnly StartsDate, DateOnly EndsDate, bool IsOpen);
    private static readonly TimeSpan CalendarOffset = TimeSpan.FromHours(7);
    private static string CalendarState(RegistrationPeriod p, DateTimeOffset now) =>
        !p.IsOpen ? "closed" : now >= p.EndsAt ? "expired" : now < p.StartsAt ? "upcoming" : "open";
    private static bool CalendarTimes(CalendarPeriodInput? input, out DateTimeOffset start, out DateTimeOffset end)
    {
        start=end=default;
        if(input is null || string.IsNullOrWhiteSpace(input.Name) || input.Name.Trim().Length>200 ||
            input.StartsDate.Year<1900 || input.EndsDate.Year>9998 || input.EndsDate<input.StartsDate) return false;
        start=new DateTimeOffset(input.StartsDate.ToDateTime(new TimeOnly(7,0)),CalendarOffset);
        // Include the entire final minute of the chosen Vietnam calendar day.
        end=new DateTimeOffset(input.EndsDate.AddDays(1).ToDateTime(TimeOnly.MinValue),CalendarOffset).AddTicks(-1);
        return true;
    }
    private static object CalendarItem(RegistrationPeriod p,DateTimeOffset now) => new {
        p.Id,p.Name,p.IsOpen,p.StartsAt,p.EndsAt,
        startsDate=DateOnly.FromDateTime(p.StartsAt.ToOffset(CalendarOffset).DateTime),
        // Existing periods keep their exact timestamp until an explicit edit.
        endsDate=DateOnly.FromDateTime(p.EndsAt.ToOffset(CalendarOffset).DateTime),
        displayEndsAt=p.EndsAt,
        state=CalendarState(p,now),p.UpdatedAt
    };
    private static async Task<IResult> ManagePeriods(StudentProjectsDbContext db,TimeProvider clock,HttpResponse response,CancellationToken ct)
    {
        response.Headers.CacheControl="no-store";var now=clock.GetUtcNow();
        var periods=await db.RegistrationPeriods.AsNoTracking().OrderByDescending(p=>p.StartsAt).ThenBy(p=>p.Id).ToListAsync(ct);
        var users=await db.Users.AsNoTracking().ToDictionaryAsync(u=>u.Id,u=>u.FullName,ct);
        var codes=await db.Students.AsNoTracking().ToDictionaryAsync(u=>u.UserId,u=>u.StudentCode,ct);
        var titles=await db.Topics.AsNoTracking().ToDictionaryAsync(t=>t.Id,t=>t.Title,ct);
        var old=await db.TopicRegistrations.AsNoTracking().Where(r=>r.Status!=RequestStatus.CANCELLED).ToListAsync(ct);
        var joint=await db.LecturerRequests.AsNoTracking().Where(r=>r.IsCombined&&r.Status!=RequestStatus.CANCELLED).ToListAsync(ct);
        var projects=await db.Projects.AsNoTracking().Where(p=>p.Status!=ProjectStatus.CANCELLED).ToListAsync(ct);
        var registrations=old.Select(r=>new {periodId=r.RegistrationPeriodId,studentId=r.StudentUserId,topicId=r.TopicId,topicTitle=titles.GetValueOrDefault(r.TopicId,"Chưa cập nhật"),status=r.Status.ToString()})
            .Concat(joint.Select(r=>new {periodId=r.RegistrationPeriodId,studentId=r.StudentUserId,topicId=r.TopicId,topicTitle=r.DraftTitle??titles.GetValueOrDefault(r.TopicId,"Chưa cập nhật"),status=r.Status.ToString()}))
            .Concat(projects.Select(p=>new {periodId=p.RegistrationPeriodId,studentId=p.StudentUserId,topicId=p.TopicId,topicTitle=titles.GetValueOrDefault(p.TopicId,"Chưa cập nhật"),status="ACCEPTED"}))
            .GroupBy(r=>new {r.periodId,r.studentId,r.topicId}).Select(g=>g.OrderByDescending(r=>r.status=="ACCEPTED").First())
            .Select(r=>new {r.periodId,r.studentId,studentName=users.GetValueOrDefault(r.studentId,"Chưa cập nhật"),studentCode=codes.GetValueOrDefault(r.studentId),r.topicId,r.topicTitle,r.status,
                projectId=projects.FirstOrDefault(p=>p.RegistrationPeriodId==r.periodId&&p.StudentUserId==r.studentId&&p.TopicId==r.topicId)?.Id}).ToArray();
        return Results.Ok(new {generatedAt=now,periods=periods.Select(p=>CalendarItem(p,now)),registrations,
            counts=periods.Select(p=>new {id=p.Id,registered=registrations.Where(r=>r.periodId==p.Id).Select(r=>r.studentId).Distinct().Count(),
                confirmed=projects.Where(x=>x.RegistrationPeriodId==p.Id).Select(x=>x.StudentUserId).Distinct().Count()})});
    }
    private static async Task<IResult> CreateCalendarPeriod(CalendarPeriodInput? input,ClaimsPrincipal actor,StudentProjectsDbContext db,TimeProvider clock,CancellationToken ct)
    {
        if(!CalendarTimes(input,out var start,out var end))return Invalid("Nhập tên đợt và ngày hợp lệ; ngày kết thúc không trước ngày bắt đầu.");
        if(await db.RegistrationPeriods.AnyAsync(p=>p.Name==input!.Name!.Trim(),ct))return Conflict("Tên đợt đã tồn tại. Vui lòng tải lại danh sách.");
        var period=new RegistrationPeriod{Name=input!.Name!.Trim(),StartsAt=start,EndsAt=end,IsOpen=input.IsOpen};db.RegistrationPeriods.Add(period);
        var preferences=await StudentProjects.Api.Configuration.SystemPreferencesStore.Runtime(db,ct);
        if(preferences.Available)db.SystemSettings.Add(new(){Key=StudentProjects.Api.Configuration.SystemPreferencesStore.ReminderKey(period.Id),Value=System.Text.Json.JsonSerializer.Serialize(new StudentProjects.Api.Configuration.RegistrationReminderRule(preferences.Values.RegistrationReminderDays,preferences.Values.RegistrationNotifications)),CreatedAt=clock.GetUtcNow(),UpdatedAt=clock.GetUtcNow()});
        db.AuditEntries.Add(new(){ActorUserId=Actor(actor),Action="REGISTRATION_PERIOD_CREATED",EntityName="RegistrationPeriod",EntityId=period.Id});await db.SaveChangesAsync(ct);
        return Results.Created($"/api/v1/registration-periods/{period.Id}",CalendarItem(period,clock.GetUtcNow()));
    }
    private static async Task<IResult> UpdateCalendarPeriod(Guid id,CalendarPeriodInput? input,ClaimsPrincipal actor,StudentProjectsDbContext db,TimeProvider clock,CancellationToken ct)
    {
        if(!CalendarTimes(input,out var start,out var end))return Invalid("Nhập tên đợt và ngày hợp lệ; ngày kết thúc không trước ngày bắt đầu.");
        var period=await db.RegistrationPeriods.FindAsync([id],ct);if(period is null)return Results.NotFound();
        if(await db.RegistrationPeriods.AnyAsync(p=>p.Id!=id&&p.Name==input!.Name!.Trim(),ct))return Conflict("Tên đợt đã tồn tại.");
        period.Name=input!.Name!.Trim();period.StartsAt=start;period.EndsAt=end;period.IsOpen=input.IsOpen;period.UpdatedAt=clock.GetUtcNow();
        db.AuditEntries.Add(new(){ActorUserId=Actor(actor),Action="REGISTRATION_PERIOD_UPDATED",EntityName="RegistrationPeriod",EntityId=id});await db.SaveChangesAsync(ct);
        return Results.Ok(CalendarItem(period,clock.GetUtcNow()));
    }
}
