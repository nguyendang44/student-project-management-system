using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class LecturerDashboardIntegrationTests
{
    [Fact]
    public async Task Lecturer_overview_counts_only_active_assigned_work_and_pending_uploaded_reports()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        Guid assigned, secondId, outsideId;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
            var lecturer = await db.Users.SingleAsync(u => u.Email == "lecturer@weekly.test");
            var otherLecturer = await db.Users.SingleAsync(u => u.Email == "wrong@weekly.test");
            var project = await db.Projects.SingleAsync(); assigned = project.Id;
            var now = DateTimeOffset.UtcNow;
            project.StartAt = now.AddDays(-20); project.DeadlineAt = now.AddDays(2);
            var second = new Project { LecturerUserId = lecturer.Id, StudentUserId = project.StudentUserId, Status = ProjectStatus.IN_PROGRESS };
            var closed = new Project { LecturerUserId = lecturer.Id, StudentUserId = project.StudentUserId, Status = ProjectStatus.COMPLETED };
            var cancelled = new Project { LecturerUserId = lecturer.Id, StudentUserId = project.StudentUserId, Status = ProjectStatus.CANCELLED };
            var outside = new Project { LecturerUserId = otherLecturer.Id, StudentUserId = project.StudentUserId, Status = ProjectStatus.IN_PROGRESS };
            db.Projects.AddRange(second, closed, cancelled, outside); secondId = second.Id; outsideId = outside.Id;
            db.LecturerCapacities.AddRange(new LecturerCapacity { LecturerUserId = lecturer.Id, RegistrationPeriodId = Guid.NewGuid(), MaxStudents = 8 },
                new LecturerCapacity { LecturerUserId = lecturer.Id, RegistrationPeriodId = Guid.NewGuid(), MaxStudents = 10 });
            db.Milestones.AddRange(new Milestone { ProjectId = assigned, Title = "Kết quả cần đánh giá", DeadlineAt = now.AddDays(2), Status = MilestoneStatus.SUBMITTED },
                new Milestone { ProjectId = assigned, Title = "Kế hoạch cần duyệt", DeadlineAt = now.AddDays(2), ProposalStatus = "PENDING_REVIEW" },
                new Milestone { ProjectId = assigned, Title = "Mốc đã duyệt", DeadlineAt = now.AddDays(2), Status = MilestoneStatus.APPROVED },
                new Milestone { ProjectId = closed.Id, Title = "Mốc đồ án đóng", Status = MilestoneStatus.SUBMITTED },
                new Milestone { ProjectId = outside.Id, Title = "Không được lộ", Status = MilestoneStatus.SUBMITTED });
            db.GuidanceSessions.AddRange(new GuidanceSession { ProjectId = assigned, MeetingAt = now, Summary = "Chờ GV" },
                new GuidanceSession { ProjectId = assigned, MeetingAt = now, LecturerConfirmedAt = now },
                new GuidanceSession { ProjectId = closed.Id, MeetingAt = now });
            var saved = new WeeklyReport { ProjectId = assigned, StudentUserId = project.StudentUserId, Title = "Đã đối chiếu", FileName = "saved.docx" };
            weekly.Reports.AddRange(saved,
                new WeeklyReport { ProjectId = assigned, StudentUserId = project.StudentUserId, Title = "Chưa đối chiếu", FileName = "new.docx" },
                new WeeklyReport { ProjectId = second.Id, StudentUserId = project.StudentUserId, Title = "Chỉ có lượt độc lập", FileName = "standalone.docx" },
                new WeeklyReport { ProjectId = closed.Id, StudentUserId = project.StudentUserId, Title = "Đồ án đóng" },
                new WeeklyReport { ProjectId = outside.Id, StudentUserId = project.StudentUserId, Title = "Không được lộ" });
            weekly.Comparisons.AddRange(new WordComparisonHistory { ProjectId = assigned, WeeklyReportId = saved.Id, Score = 100 },
                new WordComparisonHistory { ProjectId = assigned, WeeklyReportId = saved.Id, Score = 50 },
                new WordComparisonHistory { ProjectId = second.Id, WeeklyReportId = null, Score = 100 });
            await db.SaveChangesAsync(); await weekly.SaveChangesAsync();
        }
        using var client = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        using var result = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        var root = result.RootElement; var summary = root.GetProperty("lecturerOverview");
        Assert.Equal(2, summary.GetProperty("activeProjectCount").GetInt32());
        Assert.Equal(1, summary.GetProperty("pendingReviews").GetInt32());
        Assert.Equal(1, summary.GetProperty("pendingPlans").GetInt32());
        Assert.Equal(1, summary.GetProperty("pendingGuidance").GetInt32());
        Assert.Equal(2, summary.GetProperty("weeklyPending").GetInt32());
        Assert.Equal(2, summary.GetProperty("weeklyItems").GetArrayLength());
        Assert.Equal(10, summary.GetProperty("capacity").GetProperty("maxStudents").GetInt32());
        Assert.Equal(2, summary.GetProperty("capacity").GetProperty("currentStudents").GetInt32());
        Assert.Single(summary.GetProperty("upcomingMilestones").EnumerateArray());
        Assert.Equal("Kết quả cần đánh giá", summary.GetProperty("upcomingMilestones")[0].GetProperty("title").GetString());
        var schedules = root.GetProperty("schedules").EnumerateArray().ToArray();
        Assert.Equal(2, schedules.Length); Assert.Contains(schedules, x => x.GetProperty("projectId").GetGuid() == secondId);
        Assert.DoesNotContain(schedules, x => x.GetProperty("projectId").GetGuid() == outsideId);
        Assert.All(schedules, x => Assert.Equal("owner", x.GetProperty("studentName").GetString()));
        Assert.DoesNotContain("Không được lộ", result.RootElement.GetRawText());
        Assert.DoesNotContain("fileContent", result.RootElement.GetRawText());
    }

    [Theory]
    [InlineData("owner")]
    [InlineData("admin")]
    public async Task Existing_roles_do_not_receive_lecturer_specific_work_lists(string account)
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using var client = await WeeklyReportsIntegrationTests.Login(app, account);
        using var result = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("lecturerOverview").ValueKind);
        Assert.Equal(1, result.RootElement.GetProperty("projectCount").GetInt32());
    }

    [Fact]
    public async Task Unconfigured_capacity_is_unknown_and_no_pending_weekly_reports_is_zero()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using var client = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        using var result = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        var summary = result.RootElement.GetProperty("lecturerOverview");
        Assert.Equal(0, summary.GetProperty("weeklyPending").GetInt32());
        Assert.Equal(JsonValueKind.Null, summary.GetProperty("capacity").GetProperty("maxStudents").ValueKind);
        Assert.Equal(JsonValueKind.Null, result.RootElement.GetProperty("schedules")[0].GetProperty("percent").ValueKind);
    }
}
