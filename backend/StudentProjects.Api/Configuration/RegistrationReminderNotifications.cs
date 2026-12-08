using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Configuration;
public static class RegistrationReminderNotifications
{
 public static async Task Refresh(StudentProjectsDbContext db,DateTimeOffset now,CancellationToken ct){
  // Only new periods have a saved reminder rule; no backfill or global broadcast to old periods.
  var rules=await db.SystemSettings.AsNoTracking().Where(s=>s.Key.StartsWith(SystemPreferencesStore.ReminderPrefix)).Select(s=>new{s.Key,s.Value}).ToListAsync(ct);
  var periods=await db.RegistrationPeriods.AsNoTracking().Where(p=>p.IsOpen&&p.StartsAt<=now&&p.EndsAt>now).ToListAsync(ct);
  foreach(var period in periods){var json=rules.FirstOrDefault(r=>r.Key==SystemPreferencesStore.ReminderKey(period.Id))?.Value;if(json is null)continue;
   RegistrationReminderRule? rule;try{rule=JsonSerializer.Deserialize<RegistrationReminderRule>(json);}catch(JsonException){continue;}
   if(rule is null||!rule.Enabled||rule.Days is not (1 or 3 or 7)||now<period.EndsAt.AddDays(-rule.Days))continue;
   var recipients=await db.LecturerRequests.AsNoTracking().Where(r=>r.RegistrationPeriodId==period.Id&&(r.Status==RequestStatus.PENDING||r.Status==RequestStatus.ACCEPTED)).Select(r=>r.StudentUserId)
    .Union(db.TopicRegistrations.AsNoTracking().Where(r=>r.RegistrationPeriodId==period.Id&&(r.Status==RequestStatus.PENDING||r.Status==RequestStatus.ACCEPTED)).Select(r=>r.StudentUserId))
    .Where(id=>db.Users.Any(u=>u.Id==id&&u.IsActive&&u.RoleId==RoleIds.Student)&&!db.Projects.Any(p=>p.RegistrationPeriodId==period.Id&&p.StudentUserId==id&&p.Status!=ProjectStatus.CANCELLED)).Distinct().ToListAsync(ct);
   var type=$"V08:REGDUE:{period.Id:N}:{period.EndsAt.ToOffset(TimeSpan.FromHours(7)):yyyyMMdd}:{rule.Days}";
   var seen=await db.Notifications.AsNoTracking().Where(n=>n.Type==type).Select(n=>n.RecipientUserId).ToListAsync(ct);
   foreach(var recipient in recipients.Where(id=>!seen.Contains(id)))db.Notifications.Add(new(){RecipientUserId=recipient,Type=type,Message=$"Đợt đăng ký '{period.Name}' kết thúc lúc {period.EndsAt.ToOffset(TimeSpan.FromHours(7)):HH:mm dd/MM/yyyy}. Hãy kiểm tra yêu cầu và xác nhận giảng viên nếu đã được đồng ý.",CreatedAt=now,UpdatedAt=now});
  }
  if(db.ChangeTracker.HasChanges())await db.SaveChangesAsync(ct);
 }
}
