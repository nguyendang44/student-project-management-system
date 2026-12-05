using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;

public sealed class NotificationCenterIntegrationTests
{
    private static async Task<(Guid Own, Guid Foreign)> SeedNotifications(WeeklyReportsIntegrationTests.TestApp app, int count = 3)
    {
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var actor = (await db.Users.SingleAsync(u => u.Email == "owner@weekly.test")).Id;
        var other = (await db.Users.SingleAsync(u => u.Email == "other@weekly.test")).Id;
        var now = DateTimeOffset.UtcNow;
        var own = new Notification { RecipientUserId = actor, Type = "V08:TEST:"+Guid.NewGuid().ToString("N"), Message = "Thông báo của tôi", CreatedAt = now };
        var foreign = new Notification { RecipientUserId = other, Type = "V08:TEST:"+Guid.NewGuid().ToString("N"), Message = "Không được lộ", CreatedAt = now };
        db.Notifications.AddRange(own, foreign);
        for (var i=1;i<count;i++) db.Notifications.Add(new Notification { RecipientUserId = actor, Type = "V08:TEST:"+Guid.NewGuid().ToString("N"), Message = "Thông báo "+i, CreatedAt = now });
        db.Notifications.Add(new Notification { RecipientUserId = actor, Type = "OTHER", Message = "Thông báo module khác", CreatedAt = now });
        await db.SaveChangesAsync(); return (own.Id, foreign.Id);
    }
    [Fact]
    public async Task Pagination_has_stable_unique_rows_and_global_unread_count()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed(); await SeedNotifications(app);
        using var client = await WeeklyReportsIntegrationTests.Login(app,"owner");
        using var a = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/notifications?page=1&pageSize=2"))!;
        using var b = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/notifications?page=2&pageSize=2"))!;
        Assert.Equal(3,a.RootElement.GetProperty("unreadCount").GetInt32());
        Assert.Equal(3,a.RootElement.GetProperty("total").GetInt32());
        Assert.True(a.RootElement.GetProperty("hasMore").GetBoolean()); Assert.False(b.RootElement.GetProperty("hasMore").GetBoolean());
        var ids = a.RootElement.GetProperty("items").EnumerateArray().Concat(b.RootElement.GetProperty("items").EnumerateArray()).Select(x=>x.GetProperty("id").GetGuid()).ToArray();
        Assert.Equal(3,ids.Length); Assert.Equal(3,ids.Distinct().Count());
        Assert.DoesNotContain("Không được lộ",a.RootElement.GetRawText()+b.RootElement.GetRawText());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/v1/v08/notifications?page=0")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/v1/v08/notifications?pageSize=101")).StatusCode);
    }
    [Fact]
    public async Task Mark_group_is_owned_atomic_and_idempotent()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed(); var ids = await SeedNotifications(app);
        using var client = await WeeklyReportsIntegrationTests.Login(app,"owner");
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync("/api/v1/v08/notifications/read",new { ids = new[]{ids.Own,ids.Foreign} })).StatusCode);
        using (var scope = app.Services.CreateScope()) Assert.False((await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().Notifications.SingleAsync(n=>n.Id==ids.Own)).IsRead);
        for(var i=0;i<2;i++)
        {
            var response = await client.PostAsJsonAsync("/api/v1/v08/notifications/read",new { ids = new[]{ids.Own,ids.Own} });
            Assert.Equal(HttpStatusCode.OK,response.StatusCode);
            using var json = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
            Assert.Equal(2,json.RootElement.GetProperty("unreadCount").GetInt32());
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/v08/notifications/read",new { ids=Array.Empty<Guid>() })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync("/api/v1/v08/notifications/read",new { ids=new[]{Guid.Empty} })).StatusCode);
    }
    [Fact]
    public async Task Mark_all_applies_beyond_loaded_page_without_changing_other_recipients_or_modules()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed(); var ids=await SeedNotifications(app,55);
        using var client = await WeeklyReportsIntegrationTests.Login(app,"owner");
        var response=await client.PostAsync("/api/v1/v08/notifications/read-all",null); Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var result=(await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        Assert.Equal(0,result.RootElement.GetProperty("unreadCount").GetInt32());
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        Assert.False((await db.Notifications.SingleAsync(n=>n.Id==ids.Foreign)).IsRead);
        Assert.False((await db.Notifications.SingleAsync(n=>n.Type=="OTHER")).IsRead);
        Assert.Equal(55,await db.Notifications.CountAsync(n=>n.IsRead));
    }
    [Fact]
    public async Task Admin_still_cannot_mark_a_different_recipients_notification()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();var ids=await SeedNotifications(app);
        using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");
        Assert.Equal(HttpStatusCode.NotFound,(await admin.PostAsJsonAsync("/api/v1/v08/notifications/read",new{ ids=new[]{ids.Own} })).StatusCode);
        using var anonymous=app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.PostAsJsonAsync("/api/v1/v08/notifications/read",new{ ids=new[]{ids.Own} })).StatusCode);
    }
    [Fact]
    public async Task Weekly_upload_notifies_once_and_link_is_revoked_when_project_access_changes()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();Guid reportId,projectId,lecturerId;
        using(var scope=app.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
            var project=await db.Projects.SingleAsync();projectId=project.Id;lecturerId=project.LecturerUserId;
            var report=new WeeklyReport{ProjectId=projectId,StudentUserId=project.StudentUserId,Title="Tuần 3",FileContent=[1,2,3]};reportId=report.Id;
            weekly.Reports.Add(report);await weekly.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        for(var i=0;i<2;i++)
        {
            using var json=(await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/notifications"))!;
            var row=Assert.Single(json.RootElement.GetProperty("items").EnumerateArray().Where(n=>n.GetProperty("type").GetString()==$"V08:WEEKLY:{reportId:N}"));
            Assert.Contains($"projectId={projectId:D}",row.GetProperty("targetUrl").GetString());
            Assert.Contains($"weeklyReportId={reportId:D}",row.GetProperty("targetUrl").GetString());
            Assert.DoesNotContain("fileContent",row.GetRawText());
        }
        using(var scope=app.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            Assert.Equal(1,await db.Notifications.CountAsync(n=>n.RecipientUserId==lecturerId&&n.Type==$"V08:WEEKLY:{reportId:N}"));
            var project=await db.Projects.SingleAsync();project.LecturerUserId=(await db.Users.SingleAsync(u=>u.Email=="wrong@weekly.test")).Id;await db.SaveChangesAsync();
        }
        using var revoked=(await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/notifications"))!;
        var previous=Assert.Single(revoked.RootElement.GetProperty("items").EnumerateArray().Where(n=>n.GetProperty("type").GetString()==$"V08:WEEKLY:{reportId:N}"));
        Assert.Equal(JsonValueKind.Null,previous.GetProperty("targetUrl").ValueKind);
    }
}
