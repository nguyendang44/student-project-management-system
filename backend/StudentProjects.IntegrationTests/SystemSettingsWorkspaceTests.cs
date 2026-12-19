using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Storage;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using StudentProjects.Api.Operations;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
using StudentProjects.Api.Configuration;
using System.IO.Compression;
using System.Text;
namespace StudentProjects.IntegrationTests;
public sealed class SystemSettingsWorkspaceTests
{
 private const string Password="Operations-tests-password-123";
 private sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.Parse("2026-12-08T15:00:00Z");public override DateTimeOffset GetUtcNow()=>Now;}
 private sealed class App:WebApplicationFactory<Program>{private readonly string name="ops-"+Guid.NewGuid();private readonly InMemoryDatabaseRoot root=new();public Clock Clock{get;}=new();
  protected override void ConfigureWebHost(IWebHostBuilder b){b.UseEnvironment("Testing");b.ConfigureAppConfiguration((_,c)=>c.AddInMemoryCollection(new Dictionary<string,string?>{{"ConnectionStrings:Default","Not-used"},{"Jwt:Key","OPERATIONS-TESTS-JWT-KEY-AT-LEAST-32-CHARACTERS"},{"Jwt:Issuer","ops-test"},{"Jwt:Audience","ops-test"}}));b.ConfigureTestServices(s=>{
   s.RemoveAll<IDbContextOptionsConfiguration<StudentProjectsDbContext>>();s.RemoveAll<DbContextOptions<StudentProjectsDbContext>>();s.AddDbContext<StudentProjectsDbContext>((p,o)=>o.UseInMemoryDatabase(name,root).AddInterceptors(p.GetRequiredService<AuditSnapshotInterceptor>()));
   s.RemoveAll<IDbContextOptionsConfiguration<OperationsDbContext>>();s.RemoveAll<DbContextOptions<OperationsDbContext>>();s.AddDbContext<OperationsDbContext>(o=>o.UseInMemoryDatabase(name,root));
   s.RemoveAll<IDbContextOptionsConfiguration<SettingsDbContext>>();s.RemoveAll<DbContextOptions<SettingsDbContext>>();s.AddDbContext<SettingsDbContext>(o=>o.UseInMemoryDatabase(name,root));
   s.RemoveAll<IDbContextOptionsConfiguration<WeeklyReportsDbContext>>();s.RemoveAll<DbContextOptions<WeeklyReportsDbContext>>();s.AddDbContext<WeeklyReportsDbContext>(o=>o.UseInMemoryDatabase(name+"-files"));
   foreach(var service in s.Where(d=>d.ServiceType==typeof(IHostedService)&&d.ImplementationType?.Namespace=="StudentProjects.Api.Services").ToArray())s.Remove(service);s.AddSingleton<TimeProvider>(Clock);
  });}
  public async Task Seed(){using var scope=Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();await db.Database.EnsureCreatedAsync();await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Database.EnsureCreatedAsync();var ops=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
   foreach(var(role,email)in new[]{(RoleIds.Admin,"admin"),(RoleIds.Student,"student"),(RoleIds.Lecturer,"lecturer")}){var u=new User{FullName=email,Email=email+"@ops.test",RoleId=role,IsActive=true,CreatedAt=Clock.Now,UpdatedAt=Clock.Now};u.PasswordHash=new PasswordHasher<User>().HashPassword(u,Password);db.Users.Add(u);if(role==RoleIds.Student)db.Students.Add(new(){UserId=u.Id,StudentCode="0001",Faculty="Old faculty"});if(role==RoleIds.Lecturer)db.Lecturers.Add(new(){UserId=u.Id});}
   await db.SaveChangesAsync();foreach(var job in JobCatalog.All)ops.Jobs.Add(new(){Id=job.Id,NextCheckAt=Clock.Now,Version=Guid.NewGuid()});await ops.SaveChangesAsync();}
  public async Task<HttpClient> Login(string user="admin"){var c=CreateClient();var result=await c.PostAsJsonAsync("/api/v1/auth/login",new{email=user+"@ops.test",password=Password});result.EnsureSuccessStatusCode();var j=await result.Content.ReadFromJsonAsync<JsonElement>();c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",j.GetProperty("accessToken").GetString());return c;}
 }
 private static Task<HttpResponseMessage> Save(HttpClient c,Guid version,SystemPreferences p)=>c.PutAsJsonAsync("/api/v1/settings",new{version,values=p});
 private static async Task<Guid> Version(HttpClient c){var doc=await c.GetFromJsonAsync<JsonElement>("/api/v1/settings");return doc.GetProperty("version").GetGuid();}
 [Theory][InlineData("student")][InlineData("lecturer")]
 public async Task Nonadmins_cannot_read_or_change_private_settings_but_can_read_safe_preferences(string role){await using var app=new App();await app.Seed();using var c=await app.Login(role);
  foreach(var url in new[]{"settings","settings/history"})Assert.Equal(HttpStatusCode.Forbidden,(await c.GetAsync("/api/v1/"+url)).StatusCode);
  Assert.Equal(HttpStatusCode.Forbidden,(await Save(c,Guid.Empty,SystemPreferences.Defaults)).StatusCode);var p=await c.GetStringAsync("/api/v1/system-preferences");Assert.Contains("weeklyReportMaxMb",p);Assert.DoesNotContain("registrationNotifications",p);Assert.DoesNotContain("Actor",p);}
 [Fact]
 public async Task Anonymous_cannot_read_preferences(){await using var app=new App();await app.Seed();using var c=app.CreateClient();Assert.Equal(HttpStatusCode.Unauthorized,(await c.GetAsync("/api/v1/system-preferences")).StatusCode);}
 [Fact]
 public async Task Defaults_are_not_fake_edits_and_saving_is_versioned_atomic_and_audited(){await using var app=new App();await app.Seed();using var c=await app.Login();var original=await c.GetFromJsonAsync<JsonElement>("/api/v1/settings");Assert.Equal(JsonValueKind.Null,original.GetProperty("updatedAt").ValueKind);Assert.Equal(Guid.Empty,await Version(c));
  Assert.Equal(HttpStatusCode.OK,(await Save(c,Guid.Empty,SystemPreferences.Defaults)).StatusCode);
  var changed=SystemPreferences.Defaults with{SystemName="  Lab Projects  ",WeeklyReportMaxMb=5};Assert.Equal(HttpStatusCode.OK,(await Save(c,Guid.Empty,changed)).StatusCode);var version=await Version(c);Assert.NotEqual(Guid.Empty,version);
  Assert.Equal(HttpStatusCode.Conflict,(await Save(c,Guid.Empty,changed with{WeeklyReportMaxMb=6})).StatusCode);
  Assert.Equal(HttpStatusCode.OK,(await Save(c,version,changed.Clean())).StatusCode);
  var h=await c.GetFromJsonAsync<JsonElement>("/api/v1/settings/history");Assert.Equal(1,h.GetProperty("total").GetInt32());var row=h.GetProperty("items")[0];Assert.Equal("StudentProjects",row.GetProperty("before").GetProperty("systemName").GetString());Assert.Equal("Lab Projects",row.GetProperty("after").GetProperty("systemName").GetString());Assert.Equal("Chung, Báo cáo",row.GetProperty("section").GetString());
  using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Single(await db.AuditEntries.Where(a=>a.Action=="SYSTEM_SETTINGS_UPDATED").ToListAsync());Assert.Single(await db.SystemSettings.Where(s=>s.Key==SystemPreferencesStore.Key).ToListAsync());
 }
 [Theory][InlineData(0,1,"Good")][InlineData(11,1,"Good")][InlineData(5,2,"Good")][InlineData(5,1,"")][InlineData(5,1," ")][InlineData(5,1,"Bad\nName")]
 public async Task Invalid_configuration_is_rejected_without_writing_history(int mb,int days,string name){await using var app=new App();await app.Seed();using var c=await app.Login();Assert.Equal(HttpStatusCode.BadRequest,(await Save(c,Guid.Empty,SystemPreferences.Defaults with{SystemName=name,WeeklyReportMaxMb=mb,RegistrationReminderDays=days})).StatusCode);var h=await c.GetFromJsonAsync<JsonElement>("/api/v1/settings/history");Assert.Equal(0,h.GetProperty("total").GetInt32());}
 [Fact]
 public async Task History_paginates_without_inventing_changes_and_rejects_bad_pages(){await using var app=new App();await app.Seed();using var c=await app.Login();for(var i=0;i<12;i++){Assert.Equal(HttpStatusCode.OK,(await Save(c,await Version(c),SystemPreferences.Defaults with{SystemName="Lab "+i})).StatusCode);app.Clock.Now=app.Clock.Now.AddMinutes(1);}var a=await c.GetFromJsonAsync<JsonElement>("/api/v1/settings/history");var b=await c.GetFromJsonAsync<JsonElement>("/api/v1/settings/history?page=2");Assert.Equal(12,a.GetProperty("total").GetInt32());Assert.Equal(10,a.GetProperty("items").GetArrayLength());Assert.Equal(2,b.GetProperty("items").GetArrayLength());Assert.Equal(HttpStatusCode.BadRequest,(await c.GetAsync("/api/v1/settings/history?page=0")).StatusCode);}
 [Fact]
 public async Task Corrupt_configuration_blocks_admin_overwrite_but_runtime_retains_safe_defaults(){await using var app=new App();await app.Seed();using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();db.SystemSettings.Add(new(){Key=SystemPreferencesStore.Key,Value="broken json"});await db.SaveChangesAsync();}using var c=await app.Login();Assert.Equal(HttpStatusCode.ServiceUnavailable,(await c.GetAsync("/api/v1/settings")).StatusCode);Assert.Equal(HttpStatusCode.Conflict,(await Save(c,Guid.Empty,SystemPreferences.Defaults)).StatusCode);var safe=await c.GetFromJsonAsync<JsonElement>("/api/v1/system-preferences");Assert.Equal(10,safe.GetProperty("weeklyReportMaxMb").GetInt32());}
 [Fact]
 public async Task Calendar_snapshot_is_immutable_when_global_defaults_change_and_hours_stay_fixed(){await using var app=new App();await app.Seed();using var c=await app.Login();Assert.Equal(HttpStatusCode.OK,(await Save(c,Guid.Empty,SystemPreferences.Defaults with{RegistrationReminderDays=3})).StatusCode);
  var result=await c.PostAsJsonAsync("/api/v1/registration-periods/manage",new{name="Đợt mới",startsDate="2026-12-08",endsDate="2026-12-10",isOpen=true});Assert.Equal(HttpStatusCode.Created,result.StatusCode);var item=await result.Content.ReadFromJsonAsync<JsonElement>();var id=item.GetProperty("id").GetGuid();Assert.Equal(7,item.GetProperty("startsAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(7)).Hour);Assert.Equal(23,item.GetProperty("endsAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(7)).Hour);Assert.Equal(59,item.GetProperty("endsAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(7)).Minute);
  Assert.Equal(HttpStatusCode.OK,(await Save(c,await Version(c),SystemPreferences.Defaults with{RegistrationNotifications=false})).StatusCode);using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var rule=JsonSerializer.Deserialize<RegistrationReminderRule>((await db.SystemSettings.SingleAsync(s=>s.Key==SystemPreferencesStore.ReminderKey(id))).Value)!;Assert.True(rule.Enabled);Assert.Equal(3,rule.Days);
 }
 [Fact]
 public async Task Reminders_notify_only_active_unconfirmed_participants_once_and_link_without_project(){await using var app=new App();await app.Seed();Guid period,student,teacher;
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();student=(await db.Users.SingleAsync(u=>u.Email=="student@ops.test")).Id;teacher=(await db.Users.SingleAsync(u=>u.Email=="lecturer@ops.test")).Id;var p=new RegistrationPeriod{Name="Đợt",StartsAt=app.Clock.Now.AddDays(-7),EndsAt=app.Clock.Now.AddHours(12),IsOpen=true};period=p.Id;db.RegistrationPeriods.Add(p);db.SystemSettings.Add(new(){Key=SystemPreferencesStore.ReminderKey(p.Id),Value=JsonSerializer.Serialize(new RegistrationReminderRule(1,true))});db.LecturerRequests.Add(new(){StudentUserId=student,LecturerUserId=teacher,RegistrationPeriodId=period,Status=RequestStatus.ACCEPTED});await db.SaveChangesAsync();}
  for(var i=0;i<2;i++)await app.Services.GetRequiredService<V08NotificationEngine>().RefreshAsync(CancellationToken.None);
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var notice=Assert.Single(await db.Notifications.Where(n=>n.Type.StartsWith("V08:REGDUE")).ToListAsync());Assert.Equal(student,notice.RecipientUserId);Assert.Contains(app.Clock.Now.AddHours(12).ToOffset(TimeSpan.FromHours(7)).ToString("HH:mm dd/MM/yyyy"),notice.Message);db.Projects.Add(new(){StudentUserId=student,LecturerUserId=teacher,RegistrationPeriodId=period});await db.SaveChangesAsync();}
  using var c=await app.Login("student");var list=await c.GetFromJsonAsync<JsonElement>("/api/v1/v08/notifications");var rows=list.GetProperty("items").EnumerateArray().Where(x=>x.GetProperty("type").GetString()!.StartsWith("V08:REGDUE"));Assert.Equal("/topic-registrations",Assert.Single(rows).GetProperty("targetUrl").GetString());
 }
 [Theory][InlineData("disabled")][InlineData("legacy")][InlineData("closed")][InlineData("expired")][InlineData("future")][InlineData("confirmed")][InlineData("inactive")][InlineData("far")]
 public async Task Registration_reminder_respects_eligibility(string condition){await using var app=new App();await app.Seed();using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var student=await db.Users.SingleAsync(u=>u.Email=="student@ops.test");var teacher=await db.Users.SingleAsync(u=>u.Email=="lecturer@ops.test");var p=new RegistrationPeriod{Name="Đợt",StartsAt=condition=="future"?app.Clock.Now.AddHours(1):app.Clock.Now.AddDays(-2),EndsAt=condition=="expired"?app.Clock.Now.AddSeconds(-1):condition=="far"?app.Clock.Now.AddDays(8):app.Clock.Now.AddHours(12),IsOpen=condition!="closed"};db.RegistrationPeriods.Add(p);if(condition!="legacy")db.SystemSettings.Add(new(){Key=SystemPreferencesStore.ReminderKey(p.Id),Value=JsonSerializer.Serialize(new RegistrationReminderRule(1,condition!="disabled"))});db.LecturerRequests.Add(new(){StudentUserId=student.Id,LecturerUserId=teacher.Id,RegistrationPeriodId=p.Id,Status=RequestStatus.PENDING});if(condition=="inactive")student.IsActive=false;if(condition=="confirmed")db.Projects.Add(new(){StudentUserId=student.Id,LecturerUserId=teacher.Id,RegistrationPeriodId=p.Id});await db.SaveChangesAsync();await RegistrationReminderNotifications.Refresh(db,app.Clock.Now,CancellationToken.None);Assert.Empty(await db.Notifications.Where(n=>n.Type.StartsWith("V08:REGDUE")).ToListAsync());}
 [Fact]
 public async Task Weekly_upload_uses_configured_limit_and_does_not_change_direct_comparison_ceiling(){await using var app=new App();await app.Seed();using var admin=await app.Login();Assert.Equal(HttpStatusCode.OK,(await Save(admin,Guid.Empty,SystemPreferences.Defaults with{WeeklyReportMaxMb=1})).StatusCode);Guid project;
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var p=new Project{StudentUserId=(await db.Users.SingleAsync(u=>u.Email=="student@ops.test")).Id,LecturerUserId=(await db.Users.SingleAsync(u=>u.Email=="lecturer@ops.test")).Id,Status=ProjectStatus.IN_PROGRESS};project=p.Id;db.Projects.Add(p);await db.SaveChangesAsync();}
  using var c=await app.Login("student");using var form=new MultipartFormDataContent();form.Add(new StringContent("Tuần"),"title");form.Add(new StringContent("2026-12-01"),"weekStart");form.Add(new StringContent("2026-12-07"),"weekEnd");form.Add(new ByteArrayContent(new byte[1024*1024+1]),"file","week.docx");var response=await c.PostAsync($"/api/v1/v11/projects/{project}/weekly-reports",form);Assert.Equal(HttpStatusCode.BadRequest,response.StatusCode);Assert.Contains("1 MB",await response.Content.ReadAsStringAsync());Assert.Equal(10*1024*1024,WeeklyReportRules.MaxFileBytes);
  using var memory=new MemoryStream();using(var zip=new ZipArchive(memory,ZipArchiveMode.Create,true))using(var writer=new StreamWriter(zip.CreateEntry("word/document.xml").Open(),Encoding.UTF8))writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>Đã thực hiện chức năng</w:t></w:r></w:p></w:body></w:document>");
  using var valid=new MultipartFormDataContent{{new StringContent("Tuần hợp lệ"),"title"},{new StringContent("2026-12-01"),"weekStart"},{new StringContent("2026-12-07"),"weekEnd"},{new ByteArrayContent(memory.ToArray()),"file","week.docx"}};Assert.Equal(HttpStatusCode.Created,(await c.PostAsync($"/api/v1/v11/projects/{project}/weekly-reports",valid)).StatusCode);

 }
 [Fact]
 public async Task Weekly_notification_toggle_preserves_old_notifications_and_can_resume_recent_uploads(){await using var app=new App();await app.Seed();using var admin=await app.Login();Assert.Equal(HttpStatusCode.OK,(await Save(admin,Guid.Empty,SystemPreferences.Defaults with{WeeklyUploadNotifications=false})).StatusCode);Guid lecturer;
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();var student=await db.Users.SingleAsync(u=>u.Email=="student@ops.test");lecturer=(await db.Users.SingleAsync(u=>u.Email=="lecturer@ops.test")).Id;var p=new Project{StudentUserId=student.Id,LecturerUserId=lecturer,Status=ProjectStatus.IN_PROGRESS};db.Projects.Add(p);db.Notifications.Add(new(){RecipientUserId=lecturer,Type="V08:KEEP:"+Guid.NewGuid().ToString("N"),Message="Giữ nguyên"});weekly.Reports.Add(new(){ProjectId=p.Id,StudentUserId=student.Id,Title="Tuần",CreatedAt=app.Clock.Now});await db.SaveChangesAsync();await weekly.SaveChangesAsync();}
  await app.Services.GetRequiredService<V08NotificationEngine>().RefreshAsync(CancellationToken.None);using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Empty(await db.Notifications.Where(n=>n.Type.StartsWith("V08:WEEKLY")).ToListAsync());Assert.True(await db.Notifications.AnyAsync(n=>n.Message=="Giữ nguyên"));}
  Assert.Equal(HttpStatusCode.OK,(await Save(admin,await Version(admin),SystemPreferences.Defaults)).StatusCode);for(var i=0;i<2;i++)await app.Services.GetRequiredService<V08NotificationEngine>().RefreshAsync(CancellationToken.None);using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var row=Assert.Single(await db.Notifications.Where(n=>n.Type.StartsWith("V08:WEEKLY")).ToListAsync());Assert.Equal(lecturer,row.RecipientUserId);}
 }
 [Fact]
 public void Sql_model_keeps_existing_setting_schema_and_concurrency_protection(){using var db=new SettingsDbContext(new DbContextOptionsBuilder<SettingsDbContext>().UseSqlServer("Server=unused;Database=unused;Integrated Security=true;TrustServerCertificate=true").Options);var sql=db.Database.GenerateCreateScript();Assert.Contains("[Value] nvarchar(4000)",sql);Assert.Contains("[AdminSettingsHistory]",sql);Assert.True(db.Model.FindEntityType(typeof(SystemSetting))!.FindProperty("Value")!.IsConcurrencyToken);}
}
