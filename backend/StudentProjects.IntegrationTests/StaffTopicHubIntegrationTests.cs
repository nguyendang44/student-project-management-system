using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class StaffTopicHubIntegrationTests
{
    private sealed record Fixture(WeeklyReportsIntegrationTests.TestApp App, Guid Lecturer, Guid Accepted, Guid Pending, Guid Project, Guid Topic, Guid Period);
    private static async Task<Fixture> Seed()
    {
        var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var project=await db.Projects.SingleAsync();var other=await db.Users.SingleAsync(u=>u.Email=="other@weekly.test");
        var wrong=await db.Users.SingleAsync(u=>u.Email=="wrong@weekly.test");
        var first=new RegistrationPeriod{Name="Đợt 1",IsOpen=false};var second=new RegistrationPeriod{Name="Đợt 2",IsOpen=true};
        var topic=new Topic{Title="Đề tài của tôi",ProposedByUserId=project.LecturerUserId,Status=TopicStatus.APPROVED,Description="Bản gốc"};
        var legacyTopic=new Topic{Title="Đăng ký cũ",ProposedByUserId=project.LecturerUserId,Status=TopicStatus.APPROVED};
        var outside=new Topic{Title="PRIVATE-TOPIC",ProposedByUserId=wrong.Id,Status=TopicStatus.DRAFT};
        db.RegistrationPeriods.AddRange(first,second);db.Topics.AddRange(topic,legacyTopic,outside);
        var accepted=new LecturerRequest{TopicId=topic.Id,StudentUserId=project.StudentUserId,LecturerUserId=project.LecturerUserId,RegistrationPeriodId=first.Id,Status=RequestStatus.ACCEPTED,IsCombined=true,DraftTitle="Bản đề xuất đã nhận"};
        var pending=new LecturerRequest{TopicId=topic.Id,StudentUserId=other.Id,LecturerUserId=project.LecturerUserId,RegistrationPeriodId=second.Id,Status=RequestStatus.PENDING,IsCombined=true,DraftTitle="Bản riêng",DraftDescription="Không sửa đề tài gốc"};
        db.LecturerRequests.AddRange(accepted,pending,new LecturerRequest{TopicId=outside.Id,StudentUserId=other.Id,LecturerUserId=wrong.Id,RegistrationPeriodId=second.Id,Status=RequestStatus.PENDING});
        db.TopicRegistrations.AddRange(new TopicRegistration{TopicId=topic.Id,StudentUserId=project.StudentUserId,RegistrationPeriodId=first.Id,Status=RequestStatus.ACCEPTED},
            new TopicRegistration{TopicId=legacyTopic.Id,StudentUserId=other.Id,RegistrationPeriodId=second.Id,Status=RequestStatus.ACCEPTED},
            new TopicRegistration{TopicId=topic.Id,StudentUserId=other.Id,RegistrationPeriodId=second.Id,Status=RequestStatus.PENDING});
        db.Students.Add(new StudentProfile{UserId=project.StudentUserId,StudentCode="23021527"});
        project.TopicId=topic.Id;project.RegistrationPeriodId=first.Id;project.AcceptedLecturerRequestId=accepted.Id;
        await db.SaveChangesAsync();return new(app,project.LecturerUserId,accepted.Id,pending.Id,project.Id,topic.Id,second.Id);
    }
    private static async Task<JsonDocument> Overview(HttpClient client)=>(await client.GetFromJsonAsync<JsonDocument>("/api/v1/lecturer-requests/overview"))!;

    [Fact]
    public async Task Lecturer_sees_all_own_periods_without_duplicates_and_with_actual_profile_and_project()
    {
        var f=await Seed();await using var app=f.App;using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var response=await client.GetAsync("/api/v1/lecturer-requests/overview");Assert.Equal(HttpStatusCode.OK,response.StatusCode);Assert.True(response.Headers.CacheControl?.NoStore);
        using var json=(await response.Content.ReadFromJsonAsync<JsonDocument>())!;var rows=json.RootElement.EnumerateArray().ToArray();
        Assert.Equal(4,rows.Length);Assert.DoesNotContain("PRIVATE-TOPIC",json.RootElement.GetRawText());
        Assert.Contains(rows,r=>r.GetProperty("periodName").GetString()=="Đợt 1");Assert.Contains(rows,r=>r.GetProperty("periodName").GetString()=="Đợt 2");
        var accepted=Assert.Single(rows,r=>r.GetProperty("id").GetGuid()==f.Accepted);
        Assert.Equal("23021527",accepted.GetProperty("studentCode").GetString());Assert.Equal(f.Project,accepted.GetProperty("projectId").GetGuid());Assert.False(accepted.GetProperty("canReview").GetBoolean());
        var pending=Assert.Single(rows,r=>r.GetProperty("id").GetGuid()==f.Pending);
        Assert.Equal(JsonValueKind.Null,pending.GetProperty("studentCode").ValueKind);Assert.Equal(JsonValueKind.Null,pending.GetProperty("projectId").ValueKind);Assert.True(pending.GetProperty("canReview").GetBoolean());
        Assert.Equal("Bản gốc",pending.GetProperty("description").GetString());Assert.Equal("Không sửa đề tài gốc",pending.GetProperty("draftDescription").GetString());
        Assert.Equal(2,rows.Count(r=>r.GetProperty("source").GetString()=="registration"));
        Assert.DoesNotContain("password",json.RootElement.GetRawText(),StringComparison.OrdinalIgnoreCase);
    }
    [Fact]
    public async Task Project_link_never_guesses_a_project_from_another_request_or_period()
    {
        var f=await Seed();await using var app=f.App;Guid id;
        using(var scope=app.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var p=await db.Projects.SingleAsync();
            var missing=new LecturerRequest{LecturerUserId=f.Lecturer,StudentUserId=p.StudentUserId,TopicId=f.Topic,RegistrationPeriodId=f.Period,Status=RequestStatus.ACCEPTED};id=missing.Id;db.LecturerRequests.Add(missing);await db.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");using var json=await Overview(client);
        var row=Assert.Single(json.RootElement.EnumerateArray(),r=>r.GetProperty("id").GetGuid()==id);Assert.Equal(JsonValueKind.Null,row.GetProperty("projectId").ValueKind);
    }
    [Theory]
    [InlineData("owner",HttpStatusCode.Forbidden)]
    [InlineData("admin",HttpStatusCode.OK)]
    public async Task Staff_endpoint_checks_role_and_admin_has_no_lecturer_review_actions(string account,HttpStatusCode expected)
    {
        var f=await Seed();await using var app=f.App;using var client=await WeeklyReportsIntegrationTests.Login(app,account);
        using var result=await client.GetAsync("/api/v1/lecturer-requests/overview");Assert.Equal(expected,result.StatusCode);
        if(account=="admin"){using var json=(await result.Content.ReadFromJsonAsync<JsonDocument>())!;Assert.Contains("PRIVATE-TOPIC",json.RootElement.GetRawText());Assert.All(json.RootElement.EnumerateArray(),r=>Assert.False(r.GetProperty("canReview").GetBoolean()));}
        using var anonymous=app.CreateClient();Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync("/api/v1/lecturer-requests/overview")).StatusCode);
    }
    [Fact]
    public async Task Staff_topic_search_is_accent_insensitive_includes_author_and_pages_after_search()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();
        using(var scope=app.Services.CreateScope())
        {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var lecturer=await db.Users.SingleAsync(u=>u.Email=="lecturer@weekly.test");lecturer.FullName="Nguyễn Hải";
            var wrong=await db.Users.SingleAsync(u=>u.Email=="wrong@weekly.test");
            for(var i=0;i<13;i++)db.Topics.Add(new Topic{Title=$"Đề tài {i:D2}",Description="Nội dung",ProposedByUserId=lecturer.Id,Status=i<2?TopicStatus.APPROVED:TopicStatus.DRAFT});
            db.Topics.Add(new Topic{Title="PRIVATE-TOPIC",ProposedByUserId=wrong.Id,Status=TopicStatus.DRAFT});await db.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var first=(await client.GetFromJsonAsync<JsonDocument>("/api/v1/topics/staff?search=nguyen%20hai&page=1&pageSize=10"))!;
        Assert.Equal(13,first.RootElement.GetProperty("total").GetInt32());Assert.Equal(10,first.RootElement.GetProperty("items").GetArrayLength());Assert.DoesNotContain("PRIVATE-TOPIC",first.RootElement.GetRawText());
        using var second=(await client.GetFromJsonAsync<JsonDocument>("/api/v1/topics/staff?search=de%20tai&page=2&pageSize=10"))!;
        Assert.Equal(3,second.RootElement.GetProperty("items").GetArrayLength());
        using var approved=(await client.GetFromJsonAsync<JsonDocument>("/api/v1/topics/staff?search=nguyen&status=APPROVED"))!;Assert.Equal(2,approved.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/v1/topics/staff?status=999")).StatusCode);Assert.Equal(HttpStatusCode.BadRequest,(await client.GetAsync("/api/v1/topics/staff?page=0")).StatusCode);
        using var student=await WeeklyReportsIntegrationTests.Login(app,"owner");Assert.Equal(HttpStatusCode.Forbidden,(await student.GetAsync("/api/v1/topics/staff")).StatusCode);
    }
}
