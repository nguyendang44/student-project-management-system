using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Xml.Linq;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class ManagementWorkspaceTests
{
    private sealed class Clock:TimeProvider{public DateTimeOffset Now=DateTimeOffset.Parse("2026-12-08T16:59:45Z");public override DateTimeOffset GetUtcNow()=>Now;}
    [Theory][InlineData("owner")][InlineData("lecturer")]
    public async Task Non_admin_cannot_manage_periods_accounts_import_or_reports(string name)
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();using var user=await WeeklyReportsIntegrationTests.Login(app,name);
        foreach(var path in new[]{"users/summary","users/import-template","registration-periods/manage","reports"})Assert.Equal(HttpStatusCode.Forbidden,(await user.GetAsync("/api/v1/"+path)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await user.PostAsJsonAsync("/api/v1/users/"+Guid.NewGuid()+"/password",new{password="New-Password-1234"})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await user.PostAsJsonAsync("/api/v1/registration-periods/manage",new{name="A",startsDate="2026-12-08",endsDate="2026-12-08",isOpen=true})).StatusCode);
        using var form=Upload(Book(new[]{"Example","a@new.test","0001","IT"}));Assert.Equal(HttpStatusCode.Forbidden,(await user.PostAsync("/api/v1/users/import",form)).StatusCode);
    }
    [Fact]
    public async Task Calendar_dates_apply_0700_and_include_final_2359_minute_then_expire()
    {
        var clock=new Clock();await using var app=new WeeklyReportsIntegrationTests.TestApp(s=>s.AddSingleton<TimeProvider>(clock));await app.Seed();using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");
        var response=await admin.PostAsJsonAsync("/api/v1/registration-periods/manage",new{name="1",startsDate="2026-12-08",endsDate="2026-12-08",isOpen=true});Assert.Equal(HttpStatusCode.Created,response.StatusCode);
        var item=await response.Content.ReadFromJsonAsync<JsonElement>();var id=item.GetProperty("id").GetGuid();var start=item.GetProperty("startsAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(7));var end=item.GetProperty("endsAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(7));
        Assert.Equal(new TimeSpan(7,0,0),start.TimeOfDay);Assert.Equal(23,end.Hour);Assert.Equal(59,end.Minute);Assert.Equal(8,end.Day);Assert.True(end>clock.Now);Assert.Equal("open",item.GetProperty("state").GetString());
        clock.Now=DateTimeOffset.Parse("2026-12-08T17:00:00Z");var data=await admin.GetFromJsonAsync<JsonElement>("/api/v1/registration-periods/manage");Assert.Equal("expired",data.GetProperty("periods")[0].GetProperty("state").GetString());Assert.True(data.GetProperty("periods")[0].GetProperty("isOpen").GetBoolean());
        var edited=await admin.PutAsJsonAsync($"/api/v1/registration-periods/manage/{id}",new{name="1",startsDate="2026-12-09",endsDate="2026-12-10",isOpen=true});edited.EnsureSuccessStatusCode();Assert.Equal("upcoming",(await edited.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("state").GetString());
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PutAsJsonAsync($"/api/v1/registration-periods/manage/{id}",new{name="1",startsDate="2026-12-11",endsDate="2026-12-10",isOpen=true})).StatusCode);
        using var scope=app.Services.CreateScope();Assert.Equal(2,await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().AuditEntries.CountAsync());
    }
    [Fact]
    public async Task Reading_old_period_keeps_its_original_midnight_timestamp()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();var end=DateTimeOffset.Parse("2027-01-10T00:00:00+07:00");Guid id;
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var p=new RegistrationPeriod{Name="Cũ",StartsAt=end.AddDays(-30),EndsAt=end,IsOpen=true};id=p.Id;db.RegistrationPeriods.Add(p);await db.SaveChangesAsync();}
        using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");var data=await admin.GetFromJsonAsync<JsonElement>("/api/v1/registration-periods/manage");var row=data.GetProperty("periods")[0];Assert.Equal(end,row.GetProperty("endsAt").GetDateTimeOffset());Assert.Equal(end,row.GetProperty("displayEndsAt").GetDateTimeOffset());Assert.Equal("2027-01-10",row.GetProperty("endsDate").GetString());
        using var check=app.Services.CreateScope();var verify=check.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Equal(end,(await verify.RegistrationPeriods.SingleAsync(p=>p.Id==id)).EndsAt);Assert.Empty(await verify.AuditEntries.ToListAsync());
    }
    [Fact]
    public async Task Period_counts_deduplicate_students_and_do_not_treat_lecturer_acceptance_as_confirmation()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid periodId;
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();var p=new RegistrationPeriod{Name="Đợt",StartsAt=DateTimeOffset.UtcNow.AddDays(-1),EndsAt=DateTimeOffset.UtcNow.AddDays(1),IsOpen=true};periodId=p.Id;db.RegistrationPeriods.Add(p);project.RegistrationPeriodId=p.Id;
            db.LecturerRequests.Add(new(){StudentUserId=project.StudentUserId,TopicId=project.TopicId,RegistrationPeriodId=p.Id,IsCombined=true,Status=RequestStatus.ACCEPTED});db.TopicRegistrations.Add(new(){StudentUserId=project.StudentUserId,TopicId=project.TopicId,RegistrationPeriodId=p.Id,Status=RequestStatus.ACCEPTED});
            var other=await db.Users.SingleAsync(u=>u.Email=="other@weekly.test");db.LecturerRequests.Add(new(){StudentUserId=other.Id,TopicId=Guid.NewGuid(),RegistrationPeriodId=p.Id,IsCombined=true,Status=RequestStatus.ACCEPTED});await db.SaveChangesAsync();}
        using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");var result=await admin.GetFromJsonAsync<JsonElement>("/api/v1/registration-periods/manage");var counts=result.GetProperty("counts")[0];Assert.Equal(2,counts.GetProperty("registered").GetInt32());Assert.Equal(1,counts.GetProperty("confirmed").GetInt32());Assert.Equal(2,result.GetProperty("registrations").GetArrayLength());
    }
    [Fact]
    public async Task Password_reset_revokes_existing_tokens_and_never_returns_password()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");
        Guid id;using(var scope=app.Services.CreateScope())id=await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().Users.Where(u=>u.Email=="owner@weekly.test").Select(u=>u.Id).SingleAsync();
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsJsonAsync($"/api/v1/users/{id}/password",new{password="short"})).StatusCode);Assert.Equal(HttpStatusCode.OK,(await owner.GetAsync("/api/v1/auth/me")).StatusCode);
        var result=await admin.PostAsJsonAsync($"/api/v1/users/{id}/password",new{password="New-Password-1234"});result.EnsureSuccessStatusCode();Assert.DoesNotContain("New-Password",await result.Content.ReadAsStringAsync());Assert.Equal(HttpStatusCode.Unauthorized,(await owner.GetAsync("/api/v1/auth/me")).StatusCode);
        using var login=app.CreateClient();Assert.Equal(HttpStatusCode.OK,(await login.PostAsJsonAsync("/api/v1/auth/login",new{email="owner@weekly.test",password="New-Password-1234"})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PostAsJsonAsync($"/api/v1/users/{Guid.NewGuid()}/password",new{password="New-Password-1234"})).StatusCode);
    }
    private static byte[] Book(params string[][] rows)
    {
        using var memory=new MemoryStream();memory.Write(StudentWorkbook.Template());using(var zip=new ZipArchive(memory,ZipArchiveMode.Update,true)){var entry=zip.GetEntry("xl/worksheets/sheet1.xml")!;XDocument doc;using(var input=entry.Open())doc=XDocument.Load(input);XNamespace n="http://schemas.openxmlformats.org/spreadsheetml/2006/main";var sheet=doc.Descendants(n+"sheetData").Single();
            foreach(var row in rows){var index=sheet.Elements(n+"row").Count()+1;sheet.Add(new XElement(n+"row",new XAttribute("r",index),row.Select((v,i)=>new XElement(n+"c",new XAttribute("r",$"{(char)('A'+i)}{index}"),new XAttribute("t","inlineStr"),new XElement(n+"is",new XElement(n+"t",v))))));}
            entry.Delete();using var output=zip.CreateEntry("xl/worksheets/sheet1.xml").Open();doc.Save(output);
        }return memory.ToArray();
    }
    private static MultipartFormDataContent Upload(byte[] bytes)=>new(){{new ByteArrayContent(bytes),"file","sinh-vien.xlsx"},{new StringContent("Import-Password-1234"),"password"}};
    [Fact]
    public async Task Excel_import_validates_entire_batch_then_creates_students_and_preserves_leading_zero()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");
        using var bad=Upload(Book(new[]{"Sinh viên","sv@new.test","0001","IT"},new[]{"Trùng","owner@weekly.test","0002","IT"}));var invalid=await admin.PostAsync("/api/v1/users/import",bad);Assert.Equal(HttpStatusCode.BadRequest,invalid.StatusCode);Assert.Contains("errors",await invalid.Content.ReadAsStringAsync());
        using(var scope=app.Services.CreateScope())Assert.False(await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().Users.AnyAsync(u=>u.Email=="sv@new.test"));
        using var good=Upload(Book(new[]{"Sinh viên","sv@new.test","0001","IT"}));var result=await admin.PostAsync("/api/v1/users/import",good);result.EnsureSuccessStatusCode();Assert.Equal(1,(await result.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("created").GetInt32());
        var listing=await admin.GetFromJsonAsync<JsonElement>("/api/v1/users?search=0001&isActive=true");Assert.Equal(1,listing.GetProperty("total").GetInt32());Assert.Equal("0001",listing.GetProperty("items")[0].GetProperty("studentCode").GetString());Assert.DoesNotContain("password",listing.GetRawText(),StringComparison.OrdinalIgnoreCase);
        using var duplicate=Upload(Book(new[]{"Sinh viên","sv@new.test","0001","IT"}));Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsync("/api/v1/users/import",duplicate)).StatusCode);
        using var empty=Upload(StudentWorkbook.Template());Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsync("/api/v1/users/import",empty)).StatusCode);
        using var fake=Upload(Encoding.UTF8.GetBytes("invalid xlsx"));Assert.Equal(HttpStatusCode.BadRequest,(await admin.PostAsync("/api/v1/users/import",fake)).StatusCode);
        var template=await admin.GetAsync("/api/v1/users/import-template");Assert.Equal(StudentWorkbook.Mime,template.Content.Headers.ContentType!.MediaType);
    }
    [Fact]
    public async Task User_status_filter_and_report_endpoint_are_real_readonly_data()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");
        Guid id;using(var scope=app.Services.CreateScope())id=await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().Users.Where(u=>u.Email=="other@weekly.test").Select(u=>u.Id).SingleAsync();
        (await admin.PatchAsJsonAsync($"/api/v1/users/{id}/status",new{isActive=false})).EnsureSuccessStatusCode();var rows=await admin.GetFromJsonAsync<JsonElement>("/api/v1/users?isActive=false");Assert.Equal(1,rows.GetProperty("total").GetInt32());
        var summary=await admin.GetFromJsonAsync<JsonElement>("/api/v1/users/summary");Assert.Equal(4,summary.GetProperty("total").GetInt32());Assert.Equal(1,summary.GetProperty("inactive").GetInt32());
        var reports=await admin.GetFromJsonAsync<JsonElement>("/api/v1/reports");Assert.Equal(1,reports.GetProperty("summary").GetProperty("total").GetInt32());Assert.Equal(1,reports.GetProperty("projects").GetArrayLength());
        using var check=app.Services.CreateScope();Assert.Equal(1,await check.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().AuditEntries.CountAsync());
    }
}
