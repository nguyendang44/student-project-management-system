using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class LecturerConfirmationPresentationTests
{
    [Theory]
    [InlineData(true)] [InlineData(false)]
    public async Task Projection_preserves_scope_and_exposes_real_lecturer_metadata_and_confirmation_link(bool hasProfile)
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();
        Guid ownRequest,ownProject,teacher;var changedAt=new DateTimeOffset(2026,12,7,18,30,0,TimeSpan.Zero);
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var p=await db.Projects.SingleAsync();ownProject=p.Id;teacher=p.LecturerUserId;
            var topic=new Topic{Title="Đề tài của tôi",ProposedByUserId=teacher,Status=TopicStatus.APPROVED};
            var period=new RegistrationPeriod{Name="Đợt 1",StartsAt=DateTimeOffset.UtcNow.AddDays(-3),EndsAt=DateTimeOffset.UtcNow.AddDays(3)};
            db.Topics.Add(topic);db.RegistrationPeriods.Add(period);p.TopicId=topic.Id;p.RegistrationPeriodId=period.Id;
            var request=new LecturerRequest{TopicId=topic.Id,RegistrationPeriodId=period.Id,StudentUserId=p.StudentUserId,LecturerUserId=teacher,Status=RequestStatus.ACCEPTED,CreatedAt=changedAt.AddDays(-2),UpdatedAt=changedAt};ownRequest=request.Id;p.AcceptedLecturerRequestId=request.Id;db.LecturerRequests.Add(request);
            var other=await db.Users.SingleAsync(u=>u.Email=="other@weekly.test");var wrong=await db.Users.SingleAsync(u=>u.Email=="wrong@weekly.test");
            db.LecturerRequests.Add(new(){TopicId=topic.Id,RegistrationPeriodId=period.Id,StudentUserId=other.Id,LecturerUserId=wrong.Id,Status=RequestStatus.OFFERED});
            db.Projects.Add(new(){TopicId=topic.Id,RegistrationPeriodId=period.Id,StudentUserId=other.Id,LecturerUserId=wrong.Id,Status=ProjectStatus.REGISTERED});
            if(hasProfile)db.Lecturers.Add(new(){UserId=teacher,Specialty="Công nghệ phần mềm"});
            await db.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"owner");
        var requests=(await client.GetFromJsonAsync<JsonElement[]>("/api/v1/lecturer-requests"))!;Assert.Single(requests);
        Assert.Equal(ownRequest,requests[0].GetProperty("id").GetGuid());Assert.Equal(changedAt,requests[0].GetProperty("updatedAt").GetDateTimeOffset());
        Assert.Equal("lecturer@weekly.test",requests[0].GetProperty("lecturerEmail").GetString());
        Assert.Equal(hasProfile?"Công nghệ phần mềm":null,requests[0].GetProperty("lecturerSpecialty").GetString());
        var projects=(await client.GetFromJsonAsync<JsonElement[]>("/api/v1/projects"))!;Assert.Single(projects);Assert.Equal(ownProject,projects[0].GetProperty("id").GetGuid());Assert.Equal(ownRequest,projects[0].GetProperty("acceptedLecturerRequestId").GetGuid());
        Assert.Equal("lecturer@weekly.test",projects[0].GetProperty("lecturerEmail").GetString());Assert.Equal(hasProfile?"Công nghệ phần mềm":null,projects[0].GetProperty("lecturerSpecialty").GetString());
        using var stranger=await WeeklyReportsIntegrationTests.Login(app,"wrong");var otherRequests=(await stranger.GetFromJsonAsync<JsonElement[]>("/api/v1/lecturer-requests"))!;Assert.Single(otherRequests);Assert.DoesNotContain(otherRequests,row=>row.GetProperty("id").GetGuid()==ownRequest);
        using var verify=app.Services.CreateScope();var stored=verify.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Equal(2,await stored.Projects.CountAsync());Assert.Equal(RequestStatus.ACCEPTED,(await stored.LecturerRequests.SingleAsync(r=>r.Id==ownRequest)).Status);
    }
}
