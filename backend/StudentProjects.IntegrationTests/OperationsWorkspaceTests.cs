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
namespace StudentProjects.IntegrationTests;
public sealed class OperationsWorkspaceTests
{
 private const string Password="Operations-tests-password-123";
 private sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.Parse("2026-12-08T15:00:00Z");public override DateTimeOffset GetUtcNow()=>Now;}
 private sealed class App:WebApplicationFactory<Program>{private readonly string name="ops-"+Guid.NewGuid();private readonly InMemoryDatabaseRoot root=new();public Clock Clock{get;}=new();
  protected override void ConfigureWebHost(IWebHostBuilder b){b.UseEnvironment("Testing");b.ConfigureAppConfiguration((_,c)=>c.AddInMemoryCollection(new Dictionary<string,string?>{{"ConnectionStrings:Default","Not-used"},{"Jwt:Key","OPERATIONS-TESTS-JWT-KEY-AT-LEAST-32-CHARACTERS"},{"Jwt:Issuer","ops-test"},{"Jwt:Audience","ops-test"}}));b.ConfigureTestServices(s=>{
   s.RemoveAll<IDbContextOptionsConfiguration<StudentProjectsDbContext>>();s.RemoveAll<DbContextOptions<StudentProjectsDbContext>>();s.AddDbContext<StudentProjectsDbContext>((p,o)=>o.UseInMemoryDatabase(name,root).AddInterceptors(p.GetRequiredService<AuditSnapshotInterceptor>()));
   s.RemoveAll<IDbContextOptionsConfiguration<OperationsDbContext>>();s.RemoveAll<DbContextOptions<OperationsDbContext>>();s.AddDbContext<OperationsDbContext>(o=>o.UseInMemoryDatabase(name,root));
   s.RemoveAll<IDbContextOptionsConfiguration<WeeklyReportsDbContext>>();s.RemoveAll<DbContextOptions<WeeklyReportsDbContext>>();s.AddDbContext<WeeklyReportsDbContext>(o=>o.UseInMemoryDatabase(name+"-files"));
   foreach(var service in s.Where(d=>d.ServiceType==typeof(IHostedService)&&d.ImplementationType?.Namespace=="StudentProjects.Api.Services").ToArray())s.Remove(service);s.AddSingleton<TimeProvider>(Clock);
  });}
  public async Task Seed(){using var scope=Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();await db.Database.EnsureCreatedAsync();await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Database.EnsureCreatedAsync();var ops=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();
   foreach(var(role,email)in new[]{(RoleIds.Admin,"admin"),(RoleIds.Student,"student"),(RoleIds.Lecturer,"lecturer")}){var u=new User{FullName=email,Email=email+"@ops.test",RoleId=role,IsActive=true,CreatedAt=Clock.Now,UpdatedAt=Clock.Now};u.PasswordHash=new PasswordHasher<User>().HashPassword(u,Password);db.Users.Add(u);if(role==RoleIds.Student)db.Students.Add(new(){UserId=u.Id,StudentCode="0001",Faculty="Old faculty"});if(role==RoleIds.Lecturer)db.Lecturers.Add(new(){UserId=u.Id});}
   await db.SaveChangesAsync();foreach(var job in JobCatalog.All)ops.Jobs.Add(new(){Id=job.Id,NextCheckAt=Clock.Now,Version=Guid.NewGuid()});await ops.SaveChangesAsync();}
  public async Task<HttpClient> Login(string user="admin"){var c=CreateClient();var result=await c.PostAsJsonAsync("/api/v1/auth/login",new{email=user+"@ops.test",password=Password});result.EnsureSuccessStatusCode();var j=await result.Content.ReadFromJsonAsync<JsonElement>();c.DefaultRequestHeaders.Authorization=new AuthenticationHeaderValue("Bearer",j.GetProperty("accessToken").GetString());return c;}
 }
 [Fact]
 public void Sql_server_model_orders_extension_rows_after_their_existing_parents(){
  using var db=new OperationsDbContext(new DbContextOptionsBuilder<OperationsDbContext>().UseSqlServer("Server=unused;Database=unused;Integrated Security=true;TrustServerCertificate=true").Options);
  // Generating SQL needs no server. Both constraints must match the additive upgrade,
  // so EF orders the two parent/child inserts rather than relying on table names.
  var sql=db.Database.GenerateCreateScript();
  Assert.Contains("REFERENCES [AutomationRuns] ([Id])",sql);
  Assert.Contains("REFERENCES [AuditEntries] ([Id])",sql);
  Assert.DoesNotContain("ON DELETE CASCADE",sql);
 }
 [Theory][InlineData("student")][InlineData("lecturer")]
 public async Task Operations_are_admin_only_for_read_and_write(string role){await using var app=new App();await app.Seed();using var c=await app.Login(role);foreach(var path in new[]{"automation/jobs","automation/runs","audit-log","system-errors"})Assert.Equal(HttpStatusCode.Forbidden,(await c.GetAsync("/api/v1/"+path)).StatusCode);Assert.Equal(HttpStatusCode.Forbidden,(await c.PatchAsJsonAsync("/api/v1/automation/jobs/notifications",new{enabled=false,version=Guid.Empty})).StatusCode);Assert.Equal(HttpStatusCode.Forbidden,(await c.PatchAsJsonAsync("/api/v1/system-errors/"+new string('a',64),new{})).StatusCode);}
 [Fact]
 public async Task Pause_is_persisted_concurrent_updates_conflict_and_reading_never_creates_audit(){await using var app=new App();await app.Seed();using var c=await app.Login();var jobs=await c.GetFromJsonAsync<JsonElement>("/api/v1/automation/jobs");Assert.Equal(3,jobs.GetProperty("summary").GetProperty("enabled").GetInt32());var version=jobs.GetProperty("items")[0].GetProperty("version").GetGuid();var result=await c.PatchAsJsonAsync("/api/v1/automation/jobs/notifications",new{enabled=false,version});result.EnsureSuccessStatusCode();Assert.Equal(HttpStatusCode.Conflict,(await c.PatchAsJsonAsync("/api/v1/automation/jobs/notifications",new{enabled=true,version})).StatusCode);
  using var scope=app.Services.CreateScope();var ops=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();Assert.False((await ops.Jobs.SingleAsync(j=>j.Id=="notifications")).Enabled);Assert.Equal(1,await ops.Audits.CountAsync());var snapshot=await ops.AuditDetails.SingleAsync();Assert.Contains("true",snapshot.BeforeJson);Assert.Contains("false",snapshot.AfterJson);
  (await c.GetAsync("/api/v1/automation/jobs")).EnsureSuccessStatusCode();(await c.GetAsync("/api/v1/audit-log")).EnsureSuccessStatusCode();Assert.Equal(1,await ops.Audits.CountAsync());}
 [Fact]
 public async Task Coordinator_keeps_pause_during_run_and_records_failure_without_secrets(){await using var app=new App();await app.Seed();var service=app.Services.GetRequiredService<AutomationCoordinator>();var started=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var finish=new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);var calls=0;
  var task=service.Run("notifications",async ct=>{calls++;started.SetResult();await finish.Task.WaitAsync(ct);},CancellationToken.None);await started.Task.WaitAsync(TimeSpan.FromSeconds(10));using var c=await app.Login();var j=await c.GetFromJsonAsync<JsonElement>("/api/v1/automation/jobs");var version=j.GetProperty("items")[0].GetProperty("version").GetGuid();(await c.PatchAsJsonAsync("/api/v1/automation/jobs/notifications",new{enabled=false,version})).EnsureSuccessStatusCode();
  await service.Run("notifications",_=>{calls++;return Task.CompletedTask;},CancellationToken.None);finish.SetResult();await task;await service.Run("notifications",_=>{calls++;return Task.CompletedTask;},CancellationToken.None);Assert.Equal(1,calls);
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();var row=await db.Jobs.SingleAsync(r=>r.Id=="notifications");Assert.False(row.Enabled);Assert.Null(row.LeaseOwner);row.Enabled=true;row.NextCheckAt=app.Clock.Now;row.Version=Guid.NewGuid();await db.SaveChangesAsync();}
  await service.Run("notifications",_=>throw new Exception("timeout password=very-private-token"),CancellationToken.None);
  var logs=await c.GetFromJsonAsync<JsonElement>("/api/v1/automation/runs");Assert.Equal(2,logs.GetProperty("total").GetInt32());Assert.DoesNotContain("very-private-token",logs.GetRawText());var errors=await c.GetFromJsonAsync<JsonElement>("/api/v1/system-errors");Assert.Contains("TIMEOUT",errors.GetRawText());Assert.DoesNotContain("very-private-token",errors.GetRawText());}
 [Fact]
 public async Task Background_heartbeats_do_not_invalidate_admin_control_version(){await using var app=new App();await app.Seed();Guid version;using(var scope=app.Services.CreateScope())version=(await scope.ServiceProvider.GetRequiredService<OperationsDbContext>().Jobs.SingleAsync(j=>j.Id=="notifications")).Version;await app.Services.GetRequiredService<AutomationCoordinator>().Run("notifications",_=>Task.CompletedTask,CancellationToken.None);using var verify=app.Services.CreateScope();Assert.Equal(version,(await verify.ServiceProvider.GetRequiredService<OperationsDbContext>().Jobs.SingleAsync(j=>j.Id=="notifications")).Version);}
 [Fact]
 public async Task Idle_poll_does_not_create_runs_and_live_lease_prevents_another_coordinator(){await using var app=new App();await app.Seed();var service=app.Services.GetRequiredService<AutomationCoordinator>();var calls=0;await service.Run("git-schedules",_=>{calls++;return Task.CompletedTask;},CancellationToken.None);Assert.Equal(0,calls);
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();Assert.Empty(await db.Runs.ToListAsync());var job=await db.Jobs.SingleAsync(j=>j.Id=="notifications");job.LeaseOwner=Guid.NewGuid();job.LeaseUntil=app.Clock.Now.AddMinutes(1);await db.SaveChangesAsync();}
  await service.Run("notifications",_=>{calls++;return Task.CompletedTask;},CancellationToken.None);Assert.Equal(0,calls);}
 [Fact]
 public async Task Snapshot_records_only_allowed_changes_and_legacy_detail_is_not_invented(){await using var app=new App();await app.Seed();using var c=await app.Login();Guid student;
  using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();student=await db.Users.Where(u=>u.Email=="student@ops.test").Select(u=>u.Id).SingleAsync();}
  (await c.PutAsJsonAsync("/api/v1/users/"+student,new{fullName="Student renamed",email="student@ops.test",studentCode="0001",faculty="New faculty"})).EnsureSuccessStatusCode();
  var events=await c.GetFromJsonAsync<JsonElement>("/api/v1/audit-log?action=USER_UPDATED");Assert.Equal(1,events.GetProperty("total").GetInt32());var id=events.GetProperty("items")[0].GetProperty("id").GetGuid();var detail=await c.GetFromJsonAsync<JsonElement>("/api/v1/audit-log/"+id);Assert.True(detail.GetProperty("hasDetails").GetBoolean());Assert.Equal("Old faculty",detail.GetProperty("before").GetProperty("Faculty").GetString());Assert.Equal("New faculty",detail.GetProperty("after").GetProperty("Faculty").GetString());Assert.DoesNotContain("PasswordHash",detail.GetRawText());Assert.DoesNotContain("TokenVersion",detail.GetRawText());
  Guid old;using(var scope=app.Services.CreateScope()){var ops=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();var row=new AuditEntry{Action="OLD_ACTION",EntityName="User",EntityId=student};old=row.Id;ops.Audits.Add(row);await ops.SaveChangesAsync();}
  detail=await c.GetFromJsonAsync<JsonElement>("/api/v1/audit-log/"+old);Assert.False(detail.GetProperty("hasDetails").GetBoolean());Assert.Empty(detail.GetProperty("before").EnumerateObject());}
 [Fact]
 public async Task Audit_filters_export_and_Vietnam_midnight_use_original_events(){await using var app=new App();await app.Seed();using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();for(var i=0;i<12;i++)db.Audits.Add(new(){Action="EVENT_EXPORT",EntityName="Topic",CreatedAt=DateTimeOffset.Parse("2026-12-07T17:00:00Z").AddMinutes(i)});db.Audits.Add(new(){Action="EVENT_EXPORT",EntityName="Topic",CreatedAt=DateTimeOffset.Parse("2026-12-08T17:00:00Z")});await db.SaveChangesAsync();}
  using var c=await app.Login();var first=await c.GetFromJsonAsync<JsonElement>("/api/v1/audit-log?from=2026-12-08&to=2026-12-08&pageSize=10");Assert.Equal(12,first.GetProperty("total").GetInt32());Assert.Equal(10,first.GetProperty("items").GetArrayLength());var all=await c.GetFromJsonAsync<JsonElement>("/api/v1/audit-log?from=2026-12-08&to=2026-12-08&export=true");Assert.Equal(12,all.GetProperty("items").GetArrayLength());
  foreach(var query in new[]{"page=0","pageSize=101","from=2026-12-09&to=2026-12-08"})Assert.Equal(HttpStatusCode.BadRequest,(await c.GetAsync("/api/v1/audit-log?"+query)).StatusCode);}
 [Fact]
 public async Task Errors_group_redact_resolve_with_version_and_reopen_on_new_occurrence(){await using var app=new App();await app.Seed();using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();db.Errors.AddRange(new(){Origin="http",Severity="error",Message="timeout password=secret1",CreatedAt=app.Clock.Now.AddMinutes(-2)},new(){Origin="http",Severity="error",Message="timeout bearer secret2",CreatedAt=app.Clock.Now.AddMinutes(-1)});await db.SaveChangesAsync();}
  using var c=await app.Login();var list=await c.GetFromJsonAsync<JsonElement>("/api/v1/system-errors?days=7");var row=list.GetProperty("items")[0];var id=row.GetProperty("id").GetString();Assert.Equal(1,list.GetProperty("summary").GetProperty("total").GetInt32());Assert.Equal(2,row.GetProperty("count").GetInt32());Assert.DoesNotContain("secret",list.GetRawText());
  var update=new{status="resolved",note="Restarted affected service and verified connection",version=row.GetProperty("version").GetGuid(),lastSeenAt=row.GetProperty("lastSeenAt").GetDateTimeOffset(),count=row.GetProperty("count").GetInt32(),days=7};(await c.PatchAsJsonAsync("/api/v1/system-errors/"+id,update)).EnsureSuccessStatusCode();Assert.Equal(HttpStatusCode.Conflict,(await c.PatchAsJsonAsync("/api/v1/system-errors/"+id,update)).StatusCode);
  app.Clock.Now=app.Clock.Now.AddMinutes(2);using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<OperationsDbContext>();db.Errors.Add(new(){Origin="http",Severity="error",Message="timeout",CreatedAt=app.Clock.Now});await db.SaveChangesAsync();}
  list=await c.GetFromJsonAsync<JsonElement>("/api/v1/system-errors?days=7");row=list.GetProperty("items")[0];Assert.Equal("open",row.GetProperty("status").GetString());Assert.True(row.GetProperty("reopened").GetBoolean());Assert.Equal(3,row.GetProperty("count").GetInt32());Assert.Equal(HttpStatusCode.BadRequest,(await c.GetAsync("/api/v1/system-errors?days=31")).StatusCode);}
 [Fact]
 public async Task Equal_timestamp_new_occurrence_still_invalidates_resolution(){await using var app=new App();await app.Seed();var store=app.Services.GetRequiredService<OperationsStore>();await store.Fault("http",new Exception("timeout"),CancellationToken.None);using var c=await app.Login();var data=await c.GetFromJsonAsync<JsonElement>("/api/v1/system-errors");var row=data.GetProperty("items")[0];await store.Fault("http",new Exception("timeout"),CancellationToken.None);Assert.Equal(HttpStatusCode.Conflict,(await c.PatchAsJsonAsync("/api/v1/system-errors/"+row.GetProperty("id").GetString(),new{status="resolved",note="Checked",version=Guid.Empty,lastSeenAt=row.GetProperty("lastSeenAt").GetDateTimeOffset(),count=1,days=1})).StatusCode);}
 [Fact]
 public async Task Scheduler_still_retires_legacy_future_recurring_requests(){await using var app=new App();await app.Seed();using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();db.GitProgressSchedules.Add(new(){Mode="RECURRING",Status="PENDING",ScheduledAt=app.Clock.Now.AddDays(10)});await db.SaveChangesAsync();}var count=0;await app.Services.GetRequiredService<AutomationCoordinator>().Run("git-schedules",_=>{count++;return Task.CompletedTask;},CancellationToken.None);Assert.Equal(1,count);}
 [Fact]
 public async Task Error_status_rejects_stale_occurrence_even_if_case_version_has_not_changed(){await using var app=new App();await app.Seed();var store=app.Services.GetRequiredService<OperationsStore>();await store.Fault("http",new Exception("timeout"),CancellationToken.None);using var c=await app.Login();var data=await c.GetFromJsonAsync<JsonElement>("/api/v1/system-errors");var row=data.GetProperty("items")[0];app.Clock.Now=app.Clock.Now.AddSeconds(1);await store.Fault("http",new Exception("timeout"),CancellationToken.None);
  Assert.Equal(HttpStatusCode.Conflict,(await c.PatchAsJsonAsync("/api/v1/system-errors/"+row.GetProperty("id").GetString(),new{status="resolved",note="Checked",version=Guid.Empty,lastSeenAt=row.GetProperty("lastSeenAt").GetDateTimeOffset(),count=row.GetProperty("count").GetInt32(),days=1})).StatusCode);}
}
