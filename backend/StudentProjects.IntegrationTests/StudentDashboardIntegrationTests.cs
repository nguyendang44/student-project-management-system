using System.Net;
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

public sealed class StudentDashboardIntegrationTests
{
    [Fact]
    public async Task Student_overview_uses_saved_evidence_and_never_leaks_another_students_project()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        Guid ownId, openId; int auditCount;
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
            var own = await db.Projects.SingleAsync(); ownId = own.Id;
            var outsider = await db.Users.SingleAsync(u => u.Email == "other@weekly.test");
            var topic = new Topic { Title = "Đồ án của tôi", Status = TopicStatus.APPROVED };
            db.Topics.Add(topic); own.TopicId = topic.Id; own.StartAt = DateTimeOffset.UtcNow.AddDays(-10); own.DeadlineAt = DateTimeOffset.UtcNow.AddDays(2);
            var outside = new Project { StudentUserId = outsider.Id, LecturerUserId = own.LecturerUserId, Description = "KHONG_DUOC_LO", Status = ProjectStatus.IN_PROGRESS };
            db.Projects.Add(outside);
            var open = new Milestone { ProjectId = own.Id, Title = "Chức năng cần làm", PercentComplete = 99, DeadlineAt = DateTimeOffset.UtcNow.AddDays(1) }; openId = open.Id;
            var approved = new Milestone { ProjectId = own.Id, Title = "Đã duyệt", Status = MilestoneStatus.APPROVED };
            var proposal = new Milestone { ProjectId = own.Id, Title = "Đề xuất chưa duyệt", ProposalStatus = "PENDING_REVIEW" };
            db.Milestones.AddRange(open, approved, proposal, new Milestone { ProjectId = outside.Id, Title = "KHONG_DUOC_LO", Status = MilestoneStatus.REVISION_REQUIRED });
            var first = new MilestoneCriterion { MilestoneId = open.Id, Title = "Có bằng chứng", Points = 10 };
            var second = new MilestoneCriterion { MilestoneId = open.Id, Title = "Chưa có bằng chứng", Points = 10 };
            db.MilestoneCriteria.AddRange(first, second);
            db.MilestoneCriterionAssessments.AddRange(new MilestoneCriterionAssessment { CriterionId = first.Id, Source = "AI", Outcome = "full", Note = MilestoneAutoAssessment.EvidenceVersion },
                new MilestoneCriterionAssessment { CriterionId = second.Id, Source = "AI", Outcome = "full", Note = "old-version" });
            db.ProjectEvaluations.Add(new ProjectEvaluation { ProjectId = outside.Id, LecturerUserId = own.LecturerUserId, Feedback = "KHONG_DUOC_LO" });
            db.GuidanceSessions.Add(new GuidanceSession { ProjectId = outside.Id, Summary = "KHONG_DUOC_LO", Feedback = "KHONG_DUOC_LO", ReviewStatus = "CHANGES_REQUESTED" });
            var today = DateOnly.FromDateTime(DateTimeOffset.UtcNow.ToOffset(TimeSpan.FromHours(7)).Date);
            weekly.Reports.AddRange(new WeeklyReport { ProjectId = own.Id, StudentUserId = own.StudentUserId, WeekStart = today, WeekEnd = today, FileContent = [1, 2, 3] },
                new WeeklyReport { ProjectId = outside.Id, StudentUserId = outsider.Id, WeekStart = today, WeekEnd = today, Title = "KHONG_DUOC_LO" });
            await db.SaveChangesAsync(); await weekly.SaveChangesAsync(); auditCount = await db.AuditEntries.CountAsync();
        }
        using var owner = await WeeklyReportsIntegrationTests.Login(app, "owner");
        using var doc = (await owner.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        var projects = doc.RootElement.GetProperty("studentOverview").GetProperty("projects");
        Assert.Equal(1, projects.GetArrayLength()); var row = projects[0];
        Assert.Equal(ownId, row.GetProperty("projectId").GetGuid()); Assert.Equal("lecturer", row.GetProperty("lecturerName").GetString());
        Assert.Equal(75m, row.GetProperty("percent").GetDecimal()); Assert.Equal(1, row.GetProperty("openMilestones").GetInt32());
        Assert.Equal(1, row.GetProperty("weeklyReportCount").GetInt32()); Assert.Equal(openId, row.GetProperty("nextMilestoneId").GetGuid());
        Assert.DoesNotContain("KHONG_DUOC_LO", doc.RootElement.GetRawText()); Assert.DoesNotContain("fileContent", doc.RootElement.GetRawText());
        Assert.DoesNotContain(row.GetProperty("actions").EnumerateArray(), x => x.GetProperty("kind").GetString() == "weekly");
        using var verification = app.Services.CreateScope();
        var dbCheck = verification.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        Assert.Equal(auditCount, await dbCheck.AuditEntries.CountAsync());
        Assert.Equal(99, (await dbCheck.Milestones.SingleAsync(m => m.Id == openId)).PercentComplete);
    }

    [Fact]
    public async Task Latest_feedback_links_to_its_source_and_student_resubmission_is_not_a_new_lecturer_comment()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        Guid journalId, reviewId, milestoneId; var responseAt = DateTimeOffset.UtcNow.AddDays(-3);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>(); var project = await db.Projects.SingleAsync();
            var milestone = new Milestone { ProjectId = project.Id, Title = "Milestone thật" }; milestoneId = milestone.Id; db.Milestones.Add(milestone);
            var journal = new GuidanceSession { ProjectId = project.Id, CreatedByUserId = project.StudentUserId, MeetingAt = responseAt,
                Feedback = "Góp ý nhật ký trước đó", ReviewStatus = "PENDING", UpdatedAt = DateTimeOffset.UtcNow }; journalId = journal.Id;
            db.GuidanceSessions.AddRange(journal, new GuidanceSession { ProjectId = project.Id, CreatedByUserId = project.StudentUserId, Feedback = "KHONG_PHAI_GOP_Y_GV", ReviewStatus = "PENDING" });
            db.AuditEntries.Add(new AuditEntry { EntityName = "GuidanceSession", EntityId = journal.Id, ActorUserId = project.LecturerUserId,
                Action = "GUIDANCE_LOG_CHANGES_REQUESTED", CreatedAt = responseAt });
            var review = new ProjectEvaluation { ProjectId = project.Id, MilestoneId = milestone.Id, LecturerUserId = project.LecturerUserId, Feedback = "Góp ý Milestone mới hơn", CreatedAt = responseAt.AddDays(1) }; reviewId = review.Id; db.ProjectEvaluations.Add(review);
            db.ProjectEvaluations.Add(new ProjectEvaluation { ProjectId = project.Id, LecturerUserId = project.LecturerUserId, Feedback = "KHONG_CO_MOC_DE_MO", CreatedAt = DateTimeOffset.UtcNow });
            await db.SaveChangesAsync();
        }
        using var owner = await WeeklyReportsIntegrationTests.Login(app, "owner");
        using var first = (await owner.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        var feedback = first.RootElement.GetProperty("studentOverview").GetProperty("projects")[0].GetProperty("latestFeedback");
        Assert.Equal("milestone", feedback.GetProperty("kind").GetString()); Assert.Equal(reviewId, feedback.GetProperty("id").GetGuid());
        Assert.Equal(milestoneId, feedback.GetProperty("milestoneId").GetGuid());
        using (var scope = app.Services.CreateScope())
        { var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>(); db.ProjectEvaluations.Remove(await db.ProjectEvaluations.SingleAsync(r => r.Id == reviewId)); await db.SaveChangesAsync(); }
        using var second = (await owner.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        feedback = second.RootElement.GetProperty("studentOverview").GetProperty("projects")[0].GetProperty("latestFeedback");
        Assert.Equal("guidance", feedback.GetProperty("kind").GetString()); Assert.Equal(journalId, feedback.GetProperty("entryId").GetGuid());
        Assert.Equal(responseAt, feedback.GetProperty("at").GetDateTimeOffset()); Assert.Equal("Góp ý nhật ký trước đó", feedback.GetProperty("text").GetString());
        Assert.DoesNotContain("KHONG_PHAI_GOP_Y_GV", second.RootElement.GetRawText());
        Assert.DoesNotContain("KHONG_CO_MOC_DE_MO", second.RootElement.GetRawText());
    }

    [Fact]
    public async Task Calendar_and_actions_include_actual_open_work_and_do_not_include_completed_linked_tasks()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>(); var project = await db.Projects.SingleAsync(); project.DeadlineAt = DateTimeOffset.UtcNow.AddDays(2);
            var m = new Milestone { ProjectId = project.Id, Title = "Cần sửa kết quả", Status = MilestoneStatus.REVISION_REQUIRED, DeadlineAt = DateTimeOffset.UtcNow.AddDays(1) };
            var proposal = new Milestone { ProjectId = project.Id, Title = "Sửa kế hoạch", ProposalStatus = "CHANGES_REQUESTED" };
            db.Milestones.AddRange(m, proposal);
            var criterion = new MilestoneCriterion { MilestoneId = m.Id, Title = "Đã xong", Points = 10 }; db.MilestoneCriteria.Add(criterion);
            // Keep this milestone incomplete with another criterion.
            db.MilestoneCriteria.Add(new MilestoneCriterion { MilestoneId = m.Id, Title = "Chưa xong", Points = 10 });
            db.MilestoneCriterionAssessments.Add(new MilestoneCriterionAssessment { CriterionId = criterion.Id, Source = "REVIEW", Outcome = "full" });
            db.GuidanceSessions.AddRange(new GuidanceSession { ProjectId = project.Id, CreatedByUserId = project.StudentUserId, Feedback = "Bổ sung nhật ký", ReviewStatus = "CHANGES_REQUESTED" },
                new GuidanceSession { ProjectId = project.Id, NextActions = "Công việc chưa liên kết", NextActionDeadlineAt = DateTimeOffset.UtcNow.AddDays(3) },
                new GuidanceSession { ProjectId = project.Id, NextActions = "DA_XONG_KHONG_LAP", NextActionDeadlineAt = DateTimeOffset.UtcNow.AddDays(3), NextCriterionId = criterion.Id },
                new GuidanceSession { ProjectId = project.Id, NextActions = "NGOAI_7_NGAY", NextActionDeadlineAt = DateTimeOffset.UtcNow.AddDays(10) });
            await db.SaveChangesAsync();
        }
        using var owner = await WeeklyReportsIntegrationTests.Login(app, "owner");
        using var doc = (await owner.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        var row = doc.RootElement.GetProperty("studentOverview").GetProperty("projects")[0];
        Assert.Equal(3, row.GetProperty("revisionCount").GetInt32());
        var kinds = row.GetProperty("actions").EnumerateArray().Select(x => x.GetProperty("kind").GetString()).ToArray();
        Assert.Contains("revision", kinds); Assert.Contains("plan-revision", kinds); Assert.Contains("guidance-revision", kinds); Assert.Contains("weekly", kinds);
        Assert.Equal(3, row.GetProperty("upcoming").GetArrayLength());
        Assert.DoesNotContain("DA_XONG_KHONG_LAP", row.GetProperty("upcoming").GetRawText()); Assert.DoesNotContain("NGOAI_7_NGAY", row.GetProperty("upcoming").GetRawText());
    }

    [Fact]
    public async Task Reporting_week_uses_Vietnam_Monday_boundary_and_does_not_invent_a_submission_deadline()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using var scope = app.Services.CreateScope(); var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>(); var project = await db.Projects.SingleAsync();
        weekly.Reports.AddRange(new WeeklyReport { ProjectId = project.Id, StudentUserId = project.StudentUserId, WeekStart = new(2026, 12, 1), WeekEnd = new(2026, 12, 6) },
            new WeeklyReport { ProjectId = project.Id, StudentUserId = project.StudentUserId, WeekStart = new(2026, 12, 7), WeekEnd = new(2026, 12, 13) },
            new WeeklyReport { ProjectId = project.Id, StudentUserId = Guid.NewGuid(), WeekStart = new(2026, 12, 7), WeekEnd = new(2026, 12, 13) });
        await weekly.SaveChangesAsync();
        var result = await StudentDashboardData.BuildAsync(db, weekly, project.StudentUserId, [project], [], [], [], new(2026, 12, 6, 18, 30, 0, TimeSpan.Zero), default);
        Assert.Equal(new DateOnly(2026, 12, 7), result.WeekStart); Assert.Equal(new DateOnly(2026, 12, 13), result.WeekEnd);
        Assert.Equal(1, result.Projects[0].WeeklyReportCount); Assert.Empty(result.Projects[0].Upcoming);
    }

    [Fact]
    public async Task Closed_projects_have_no_reminders_and_empty_progress_remains_unknown()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>(); var p = await db.Projects.SingleAsync(); p.Status = ProjectStatus.COMPLETED;
            db.Milestones.Add(new Milestone { ProjectId = p.Id, ProposalStatus = "CHANGES_REQUESTED", Title = "Không nhắc đồ án đã đóng" }); await db.SaveChangesAsync();
        }
        using var owner = await WeeklyReportsIntegrationTests.Login(app, "owner");
        using var doc = (await owner.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        var row = doc.RootElement.GetProperty("studentOverview").GetProperty("projects")[0];
        Assert.False(row.GetProperty("isActive").GetBoolean()); Assert.Empty(row.GetProperty("actions").EnumerateArray());
        Assert.Equal(0, row.GetProperty("revisionCount").GetInt32()); Assert.Equal(JsonValueKind.Null, row.GetProperty("percent").ValueKind);
    }

    [Theory]
    [InlineData("admin")]
    [InlineData("lecturer")]
    public async Task Other_roles_do_not_receive_student_specific_lists(string account)
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        using var client = await WeeklyReportsIntegrationTests.Login(app, account);
        using var doc = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/v08/dashboard"))!;
        Assert.Equal(JsonValueKind.Null, doc.RootElement.GetProperty("studentOverview").ValueKind);
    }

    [Fact]
    public async Task Anonymous_dashboard_remains_protected()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp();
        using var client = app.CreateClient(); Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/v08/dashboard")).StatusCode);
    }
}
