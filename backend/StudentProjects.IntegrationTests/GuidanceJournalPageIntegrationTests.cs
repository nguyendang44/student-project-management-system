using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Endpoints;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GuidanceJournalPageIntegrationTests
{
    private static async Task<JsonElement> Json(HttpResponseMessage response)
    { response.EnsureSuccessStatusCode(); return (await response.Content.ReadFromJsonAsync<JsonElement>()).Clone(); }
    private static V08Endpoints.GuidanceInput Input(Guid? word = null) => new(DateTimeOffset.UtcNow.AddHours(-1),
        "Hoàn thiện liên kết repository", null, null, Questions: "Cần góp ý kiểm thử", Title: "Trao đổi kết quả GitHub", WeeklyReportId: word);
    private static async Task<(Guid Project, Guid Word)> Seed(WeeklyReportsIntegrationTests.TestApp app)
    {
        await app.Seed(); using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
        var p = await db.Projects.SingleAsync();
        var word = new WeeklyReport { ProjectId = p.Id, StudentUserId = p.StudentUserId, Title = "Tuần 3", FileName = "tuan-3.docx", FileContent = [1,2,3] };
        weekly.Reports.Add(word); await weekly.SaveChangesAsync(); return (p.Id, word.Id);
    }
    [Fact]
    public async Task Roundtrip_review_resubmit_deadline_and_confirmation_preserve_feedback_without_awarding_points()
    {
        using var app = new WeeklyReportsIntegrationTests.TestApp(); var ids = await Seed(app);
        using var student = await WeeklyReportsIntegrationTests.Login(app,"owner");
        using var lecturer = await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var created = await Json(await student.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance", Input(ids.Word)));
        var id = created.GetProperty("id").GetGuid();
        var row = (await Json(await lecturer.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        Assert.Equal("Trao đổi kết quả GitHub", row.GetProperty("title").GetString());
        Assert.Equal("tuan-3.docx", row.GetProperty("weeklyReport").GetProperty("fileName").GetString());
        Assert.False(row.GetProperty("weeklyReport").TryGetProperty("fileContent",out _));
        var deadline = DateTimeOffset.UtcNow.AddDays(4).ToOffset(TimeSpan.FromHours(7));
        var initial = row.GetProperty("updatedAt").GetDateTimeOffset();
        Assert.Equal(HttpStatusCode.BadRequest,(await lecturer.PostAsJsonAsync($"/api/v1/v08/guidance/{id}/review",
            new V08Endpoints.GuidanceReviewInput(false,"", "",initial))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await lecturer.PostAsJsonAsync($"/api/v1/v08/guidance/{id}/review",
            new V08Endpoints.GuidanceReviewInput(true,"","",initial,deadline))).StatusCode);
        await Json(await lecturer.PostAsJsonAsync($"/api/v1/v08/guidance/{id}/review",
            new V08Endpoints.GuidanceReviewInput(false,"Bổ sung kiểm thử","Hoàn thiện tài liệu",initial,deadline)));
        row=(await Json(await student.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        Assert.Equal("CHANGES_REQUESTED",row.GetProperty("status").GetString());
        Assert.Equal(TimeSpan.FromDays(1)-TimeSpan.FromTicks(1),row.GetProperty("nextActionDeadlineAt").GetDateTimeOffset().ToOffset(TimeSpan.FromHours(7)).TimeOfDay);
        Assert.Equal(HttpStatusCode.Conflict,(await student.PutAsJsonAsync($"/api/v1/v08/guidance/{id}",Input(ids.Word) with {ExpectedUpdatedAt=initial})).StatusCode);
        await Json(await student.PutAsJsonAsync($"/api/v1/v08/guidance/{id}",Input(ids.Word) with {ExpectedUpdatedAt=row.GetProperty("updatedAt").GetDateTimeOffset(),Summary="Đã bổ sung ca kiểm thử"}));
        row=(await Json(await lecturer.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        Assert.Equal("PENDING",row.GetProperty("status").GetString());
        Assert.Equal("Bổ sung kiểm thử",row.GetProperty("feedback").GetString());
        await Json(await lecturer.PostAsJsonAsync($"/api/v1/v08/guidance/{id}/review",new V08Endpoints.GuidanceReviewInput(true,"Đã xem","Hoàn thiện tài liệu",row.GetProperty("updatedAt").GetDateTimeOffset(),deadline)));
        row=(await Json(await student.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        Assert.Equal("CONFIRMED",row.GetProperty("status").GetString());
        Assert.Equal(HttpStatusCode.Conflict,(await student.PutAsJsonAsync($"/api/v1/v08/guidance/{id}",Input(ids.Word) with {ExpectedUpdatedAt=row.GetProperty("updatedAt").GetDateTimeOffset()})).StatusCode);
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        Assert.Empty(await db.MilestoneCriterionAssessments.ToListAsync());Assert.Empty(await db.MilestoneCriteria.ToListAsync());
        Assert.All(await db.Milestones.ToListAsync(),m=>Assert.Equal(0,m.PercentComplete));
    }
    [Fact]
    public async Task Word_references_and_writes_are_project_scoped_deleted_files_do_not_break_historic_journals()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);
        using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");using var other=await WeeklyReportsIntegrationTests.Login(app,"other");using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");
        Guid foreignId;
        using(var scope=app.Services.CreateScope()){var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();var foreign=new WeeklyReport{ProjectId=Guid.NewGuid(),Title="PRIVATE WORD",FileName="private.docx"};weekly.Reports.Add(foreign);await weekly.SaveChangesAsync();foreignId=foreign.Id;}
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance",Input(foreignId))).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance",Input(ids.Word) with {Feedback="Tự nhận xét"})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await owner.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance",Input() with {Title=new string('x',201)})).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await other.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance-context")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await admin.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance",Input())).StatusCode);
        await Json(await owner.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance",Input(ids.Word)));
        var ctx=await Json(await owner.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance-context"));
        Assert.Single(ctx.GetProperty("weeklyReports").EnumerateArray());
        Assert.DoesNotContain("PRIVATE WORD",ctx.GetRawText());
        using(var scope=app.Services.CreateScope()){var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();weekly.Reports.Remove((await weekly.Reports.FindAsync(ids.Word))!);await weekly.SaveChangesAsync();}
        var row=(await Json(await owner.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        Assert.Equal(JsonValueKind.Null,row.GetProperty("weeklyReport").ValueKind);
        Assert.Equal(ids.Word,row.GetProperty("weeklyReportId").GetGuid());
        Assert.Equal("Hoàn thiện liên kết repository",row.GetProperty("summary").GetString());
    }
    [Fact]
    public async Task Supplement_and_resubmission_notify_the_correct_recipient_once_and_link_the_original_journal()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);
        using var student=await WeeklyReportsIntegrationTests.Login(app,"owner");using var lecturer=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var created=await Json(await student.PostAsJsonAsync($"/api/v1/v08/projects/{ids.Project}/guidance",Input()));var id=created.GetProperty("id").GetGuid();
        var row=(await Json(await lecturer.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        await Json(await lecturer.PostAsJsonAsync($"/api/v1/v08/guidance/{id}/review",new V08Endpoints.GuidanceReviewInput(false,"Cần bổ sung bằng chứng","",row.GetProperty("updatedAt").GetDateTimeOffset())));
        var notifications=await Json(await student.GetAsync("/api/v1/v08/notifications"));
        var change=Assert.Single(notifications.GetProperty("items").EnumerateArray(),n=>n.GetProperty("message").GetString()!.Contains("yêu cầu bổ sung nhật ký"));
        Assert.Contains($"entryId={id:D}",change.GetProperty("targetUrl").GetString());
        row=(await Json(await student.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance")))[0];
        await Json(await student.PutAsJsonAsync($"/api/v1/v08/guidance/{id}",Input() with {ExpectedUpdatedAt=row.GetProperty("updatedAt").GetDateTimeOffset()}));
        var first=await Json(await lecturer.GetAsync("/api/v1/v08/notifications"));
        var repeat=await Json(await lecturer.GetAsync("/api/v1/v08/notifications"));
        Assert.Single(first.GetProperty("items").EnumerateArray(),n=>n.GetProperty("message").GetString()!.Contains("bổ sung và gửi lại nhật ký"));
        Assert.Equal(first.GetProperty("total").GetInt32(),repeat.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Stats_count_all_journals_exclude_future_from_last_meeting_and_old_deeplinks_remain_accessible()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);Guid oldest;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var rows=Enumerable.Range(0,205).Select(i=>new GuidanceSession{ProjectId=ids.Project,CreatedByUserId=project.StudentUserId,MeetingAt=DateTimeOffset.UtcNow.AddDays(-i-1),Summary="Buổi "+i,ReviewStatus=i%2==0?"CHANGES_REQUESTED":"PENDING"}).ToArray();
            oldest=rows[^1].Id;db.GuidanceSessions.AddRange(rows);
            db.GuidanceSessions.Add(new GuidanceSession{ProjectId=ids.Project,CreatedByUserId=project.StudentUserId,MeetingAt=DateTimeOffset.UtcNow.AddHours(6),Summary="Buổi sắp tới"});await db.SaveChangesAsync();
        }
        using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");
        var ctx=await Json(await owner.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance-context"));
        Assert.Equal(206,ctx.GetProperty("stats").GetProperty("total").GetInt32());
        Assert.Equal(103,ctx.GetProperty("stats").GetProperty("pending").GetInt32());
        Assert.True(ctx.GetProperty("stats").GetProperty("lastMeetingAt").GetDateTimeOffset()<DateTimeOffset.UtcNow);
        var list=await Json(await owner.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance?entryId={oldest}"));
        Assert.Equal(201,list.GetArrayLength());Assert.Contains(list.EnumerateArray(),j=>j.GetProperty("id").GetGuid()==oldest);
        var foreign=await Json(await owner.GetAsync($"/api/v1/v08/projects/{ids.Project}/guidance?entryId={Guid.NewGuid()}"));Assert.Equal(200,foreign.GetArrayLength());
    }
}
