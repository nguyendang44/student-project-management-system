using System.Text.Json;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Configuration;

public sealed record SystemPreferences(string SystemName="StudentProjects",string SystemDescription="Quản lý đồ án sinh viên",int RegistrationReminderDays=1,bool RegistrationNotifications=true,int WeeklyReportMaxMb=10,bool WeeklyUploadNotifications=true)
{
 public static readonly SystemPreferences Defaults=new();
 public bool Valid()=>!string.IsNullOrWhiteSpace(SystemName)&&SystemName.Trim().Length<=40&&!SystemName.Any(char.IsControl)&&
  SystemDescription is not null&&SystemDescription.Trim().Length<=120&&!SystemDescription.Any(char.IsControl)&&
  RegistrationReminderDays is 1 or 3 or 7&&WeeklyReportMaxMb is >=1 and <=10;
 public SystemPreferences Clean()=>this with{SystemName=SystemName.Trim(),SystemDescription=SystemDescription.Trim()};
}
public sealed record SavedPreferences(Guid Version,SystemPreferences Values,DateTimeOffset UpdatedAt,Guid? ActorId,string ActorName);
public sealed record RegistrationReminderRule(int Days,bool Enabled);
public sealed class SettingsChange
{
 public Guid Id{get;set;}=Guid.NewGuid(); public Guid Version{get;set;} public string Section{get;set;}="";
 public string BeforeJson{get;set;}="";public string AfterJson{get;set;}="";public Guid ActorId{get;set;}
 public string ActorName{get;set;}="";public DateTimeOffset CreatedAt{get;set;}
}
public sealed class SettingsDbContext(DbContextOptions<SettingsDbContext> options):DbContext(options)
{
 public DbSet<SystemSetting> Settings=>Set<SystemSetting>();public DbSet<SettingsChange> History=>Set<SettingsChange>();public DbSet<AuditEntry> Audits=>Set<AuditEntry>();
 protected override void OnModelCreating(ModelBuilder b){
  b.Entity<SystemSetting>(e=>{e.ToTable("SystemSettings");e.Property(x=>x.Key).HasMaxLength(200);e.Property(x=>x.Value).HasMaxLength(4000).IsConcurrencyToken();e.HasIndex(x=>x.Key).IsUnique();});
  b.Entity<SettingsChange>(e=>{e.ToTable("AdminSettingsHistory");e.Property(x=>x.Section).HasMaxLength(100);e.Property(x=>x.ActorName).HasMaxLength(200);e.Property(x=>x.BeforeJson).HasMaxLength(4000);e.Property(x=>x.AfterJson).HasMaxLength(4000);e.HasIndex(x=>x.CreatedAt);});
  b.Entity<AuditEntry>(e=>{e.ToTable("AuditEntries");e.Property(x=>x.Action).HasMaxLength(200);e.Property(x=>x.EntityName).HasMaxLength(200);});
 }
}
public static class SystemPreferencesStore
{
 public const string Key="admin.preferences.v1",ReminderPrefix="registration.reminder.";
 public static string ReminderKey(Guid id)=>ReminderPrefix+id.ToString("N");
 public static SavedPreferences? Parse(string? json){try{var row=JsonSerializer.Deserialize<SavedPreferences>(json??"");return row is not null&&row.Values is not null&&row.Values.Valid()&&row.Version!=Guid.Empty?row:null;}catch(JsonException){return null;}}
 public static async Task<(SystemPreferences Values,bool Available)> Runtime(StudentProjectsDbContext db,CancellationToken ct){
  try{var json=await db.SystemSettings.AsNoTracking().Where(s=>s.Key==Key).Select(s=>s.Value).SingleOrDefaultAsync(ct);return(Parse(json)?.Values??SystemPreferences.Defaults,true);}
  catch(SqlException ex)when(ex.Number==208){return(SystemPreferences.Defaults,false);}
 }
 public static async Task<bool> Ready(SettingsDbContext db,CancellationToken ct){
  if(!db.Database.IsSqlServer())return true;
  var conn=db.Database.GetDbConnection();await conn.OpenAsync(ct);try{await using var cmd=conn.CreateCommand();cmd.CommandText="SELECT CASE WHEN OBJECT_ID('dbo.SystemSettings','U') IS NOT NULL AND OBJECT_ID('dbo.AdminSettingsHistory','U') IS NOT NULL THEN 1 ELSE 0 END";return Convert.ToInt32(await cmd.ExecuteScalarAsync(ct))==1;}finally{await conn.CloseAsync();}
 }
 public static IResult Unavailable()=>Results.Json(new{code="SETTINGS_SCHEMA_REQUIRED",message="Cấu trúc database cấu hình chưa đầy đủ. Liên hệ quản trị viên kiểm tra database của ứng dụng."},statusCode:503);
 public static object Public(SystemPreferences p)=>new{p.SystemName,p.SystemDescription,p.WeeklyReportMaxMb,timeZone="Asia/Ho_Chi_Minh",registrationStartsAt="07:00",registrationEndsAt="23:59"};
 public static string Sections(SystemPreferences a,SystemPreferences b)=>string.Join(", ",new[]{a.SystemName!=b.SystemName||a.SystemDescription!=b.SystemDescription?"Chung":null,a.RegistrationReminderDays!=b.RegistrationReminderDays||a.RegistrationNotifications!=b.RegistrationNotifications?"Đăng ký đề tài":null,a.WeeklyReportMaxMb!=b.WeeklyReportMaxMb?"Báo cáo":null,a.WeeklyUploadNotifications!=b.WeeklyUploadNotifications?"Thông báo":null}.Where(x=>x!=null));
}
