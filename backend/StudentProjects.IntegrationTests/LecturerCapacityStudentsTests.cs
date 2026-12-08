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

public sealed class LecturerCapacityStudentsTests
{
    [Fact]
    public async Task Roster_matches_active_capacity_across_periods_and_keeps_missing_profiles()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        Guid lecturerId, projectId, secondId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var project = await db.Projects.SingleAsync();
            lecturerId = project.LecturerUserId; projectId = project.Id;
            var period = new RegistrationPeriod { Name = "Đợt 1" };
            var topic = new Topic { Title = "Hệ thống quản lý sinh viên" };
            db.RegistrationPeriods.Add(period); db.Topics.Add(topic);
            project.TopicId = topic.Id; project.RegistrationPeriodId = period.Id;
            db.Students.Add(new StudentProfile { UserId = project.StudentUserId, StudentCode = "23021527" });
            var other = await db.Users.SingleAsync(u => u.Email == "other@weekly.test");
            var wrong = await db.Users.SingleAsync(u => u.Email == "wrong@weekly.test");
            var second = new Project { LecturerUserId = lecturerId, StudentUserId = other.Id, Status = ProjectStatus.REGISTERED };
            secondId = second.Id;
            db.Projects.AddRange(second,
                new Project { LecturerUserId = lecturerId, StudentUserId = project.StudentUserId, Status = ProjectStatus.COMPLETED },
                new Project { LecturerUserId = lecturerId, StudentUserId = project.StudentUserId, Status = ProjectStatus.CANCELLED },
                new Project { LecturerUserId = wrong.Id, StudentUserId = other.Id, Status = ProjectStatus.IN_PROGRESS });
            db.Lecturers.Add(new LecturerProfile { UserId = lecturerId });
            db.LecturerCapacities.Add(new LecturerCapacity { LecturerUserId = lecturerId, RegistrationPeriodId = period.Id, MaxStudents = 10 });
            await db.SaveChangesAsync();
        }
        using var client = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        using var response = await client.GetAsync($"/api/v1/lecturer-capacities/global/{lecturerId}/students");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.True(response.Headers.CacheControl?.NoStore);
        using var json = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        var rows = json.RootElement.EnumerateArray().ToArray();
        Assert.Equal(2, rows.Length);
        var first = Assert.Single(rows, x => x.GetProperty("projectId").GetGuid() == projectId);
        Assert.Equal("23021527", first.GetProperty("studentCode").GetString());
        Assert.Equal("owner", first.GetProperty("studentName").GetString());
        Assert.Equal("Hệ thống quản lý sinh viên", first.GetProperty("topicTitle").GetString());
        Assert.Equal("Đợt 1", first.GetProperty("periodName").GetString());
        var secondRow = Assert.Single(rows, x => x.GetProperty("projectId").GetGuid() == secondId);
        Assert.Equal(JsonValueKind.Null, secondRow.GetProperty("studentCode").ValueKind);
        Assert.Equal(JsonValueKind.Null, secondRow.GetProperty("periodName").ValueKind);
        using var capacities = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/lecturer-capacities/global"))!;
        var capacity = Assert.Single(capacities.RootElement.EnumerateArray(), x => x.GetProperty("lecturerUserId").GetGuid() == lecturerId);
        Assert.Equal(rows.Length, capacity.GetProperty("currentStudents").GetInt32());
        Assert.DoesNotContain("password", json.RootElement.GetRawText(), StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("wrong")]
    public async Task Students_and_other_lecturers_cannot_read_roster(string account)
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var lecturerId = (await db.Projects.SingleAsync()).LecturerUserId;
        using var client = await WeeklyReportsIntegrationTests.Login(app, account);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.GetAsync($"/api/v1/lecturer-capacities/global/{lecturerId}/students")).StatusCode);
    }

    [Fact]
    public async Task Admin_can_read_roster_anonymous_is_rejected_and_empty_roster_is_valid()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var wrong = await db.Users.SingleAsync(u => u.Email == "wrong@weekly.test");
        var url = $"/api/v1/lecturer-capacities/global/{wrong.Id}/students";
        using var anonymous = app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
        using var admin = await WeeklyReportsIntegrationTests.Login(app, "admin");
        using var json = (await admin.GetFromJsonAsync<JsonDocument>(url))!;
        Assert.Empty(json.RootElement.EnumerateArray());
        using var lecturer = await WeeklyReportsIntegrationTests.Login(app, "wrong");
        Assert.Equal(HttpStatusCode.OK, (await lecturer.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await admin.GetAsync($"/api/v1/lecturer-capacities/global/{Guid.NewGuid()}/students")).StatusCode);
    }
}
