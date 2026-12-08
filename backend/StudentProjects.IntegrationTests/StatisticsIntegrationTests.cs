using System.Net;
using System.Data.Common;
using System.Linq.Expressions;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class StatisticsIntegrationTests
{
    private static readonly DateTimeOffset Now = DateTimeOffset.Parse("2026-12-07T02:00:00Z");
    private sealed class FixedClock : TimeProvider { public override DateTimeOffset GetUtcNow() => Now; }
    private sealed class UnavailableReports : DbException { }
    private sealed class FailReportsQuery : IQueryExpressionInterceptor
    {
        public bool Enabled { get; set; }
        public Expression QueryCompilationStarting(Expression expression, QueryExpressionEventData eventData) =>
            Enabled ? throw new UnavailableReports() : expression;
    }
    private sealed record Fixture(WeeklyReportsIntegrationTests.TestApp App, Guid Lecturer, Guid OtherLecturer,
        Guid Period, Guid SecondPeriod, Guid OutsidePeriod, Guid Project, Guid UnknownProject);
    private static async Task<Fixture> Seed()
    {
        var app = new WeeklyReportsIntegrationTests.TestApp(services => services.AddSingleton<TimeProvider>(new FixedClock()));
        await app.Seed();
        using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
        var first = await db.Projects.SingleAsync();
        var otherLecturer = await db.Users.SingleAsync(u => u.Email == "wrong@weekly.test");
        var other = await db.Users.SingleAsync(u => u.Email == "other@weekly.test");
        var period = new RegistrationPeriod { Name = "Đợt một", StartsAt = Now.AddMonths(-1) };
        var secondPeriod = new RegistrationPeriod { Name = "Đợt hai", StartsAt = Now };
        var outsidePeriod = new RegistrationPeriod { Name = "ĐỢT RIÊNG TƯ", StartsAt = Now.AddMonths(1) };
        var ownTopic = new Topic { Title = "Đồ án của tôi" };
        var outsideTopic = new Topic { Title = "ĐỒ ÁN RIÊNG TƯ" };
        db.RegistrationPeriods.AddRange(period, secondPeriod, outsidePeriod); db.Topics.AddRange(ownTopic, outsideTopic);
        first.TopicId = ownTopic.Id; first.RegistrationPeriodId = period.Id;
        first.StartAt = Now.AddDays(-10); first.DeadlineAt = Now.AddDays(10);
        var unknown = new Project { LecturerUserId = first.LecturerUserId, StudentUserId = first.StudentUserId,
            TopicId = ownTopic.Id, RegistrationPeriodId = secondPeriod.Id, Status = ProjectStatus.REGISTERED, DeadlineAt = Now.AddDays(-1) };
        var completed = new Project { LecturerUserId = first.LecturerUserId, StudentUserId = first.StudentUserId,
            TopicId = ownTopic.Id, RegistrationPeriodId = secondPeriod.Id, Status = ProjectStatus.COMPLETED, DeadlineAt = Now.AddDays(-1) };
        var cancelled = new Project { LecturerUserId = first.LecturerUserId, StudentUserId = first.StudentUserId,
            TopicId = ownTopic.Id, RegistrationPeriodId = secondPeriod.Id, Status = ProjectStatus.CANCELLED, DeadlineAt = Now.AddDays(-1) };
        var outside = new Project { LecturerUserId = otherLecturer.Id, StudentUserId = other.Id,
            TopicId = outsideTopic.Id, RegistrationPeriodId = outsidePeriod.Id, Status = ProjectStatus.IN_PROGRESS };
        db.Projects.AddRange(unknown, completed, cancelled, outside);
        db.Students.Add(new StudentProfile { UserId = first.StudentUserId, StudentCode = "23021527" });
        db.LecturerCapacities.AddRange(new LecturerCapacity { LecturerUserId = first.LecturerUserId, RegistrationPeriodId = period.Id, MaxStudents = 8 },
            new LecturerCapacity { LecturerUserId = first.LecturerUserId, RegistrationPeriodId = secondPeriod.Id, MaxStudents = 10 });
        db.Milestones.AddRange(new Milestone { ProjectId = first.Id, Title = "Đã duyệt", Status = MilestoneStatus.APPROVED },
            new Milestone { ProjectId = first.Id, Title = "Chờ đánh giá", Status = MilestoneStatus.SUBMITTED, PercentComplete = 100 },
            new Milestone { ProjectId = first.Id, Title = "Chờ duyệt kế hoạch", ProposalStatus = "PENDING_REVIEW", PercentComplete = 100 },
            new Milestone { ProjectId = completed.Id, Title = "Đã đóng", Status = MilestoneStatus.SUBMITTED },
            new Milestone { ProjectId = outside.Id, Title = "RIÊNG TƯ", Status = MilestoneStatus.SUBMITTED });
        db.GuidanceSessions.AddRange(new GuidanceSession { ProjectId = first.Id }, new GuidanceSession { ProjectId = completed.Id },
            new GuidanceSession { ProjectId = outside.Id });
        var saved = new WeeklyReport { ProjectId = first.Id, StudentUserId = first.StudentUserId, FileContent = [42,43,44] };
        var pending = new WeeklyReport { ProjectId = first.Id, StudentUserId = first.StudentUserId };
        weekly.Reports.AddRange(saved, pending,
            new WeeklyReport { ProjectId = completed.Id, StudentUserId = first.StudentUserId },
            new WeeklyReport { ProjectId = outside.Id, StudentUserId = other.Id });
        weekly.Comparisons.AddRange(new WordComparisonHistory { Id = Guid.NewGuid(), ProjectId = first.Id, WeeklyReportId = saved.Id, Score = 100 },
            new WordComparisonHistory { Id = Guid.NewGuid(), ProjectId = first.Id, WeeklyReportId = saved.Id, Score = 100 },
            new WordComparisonHistory { Id = Guid.NewGuid(), ProjectId = first.Id, WeeklyReportId = null, Score = 100 },
            // An inconsistent cross-project history must not count as a comparison for pending.
            new WordComparisonHistory { Id = Guid.NewGuid(), ProjectId = outside.Id, WeeklyReportId = pending.Id, Score = 100 });
        await db.SaveChangesAsync(); await weekly.SaveChangesAsync();
        return new(app, first.LecturerUserId, otherLecturer.Id, period.Id, secondPeriod.Id, outsidePeriod.Id, first.Id, unknown.Id);
    }
    private static async Task<JsonDocument> Get(HttpClient client, string query = "") =>
        (await client.GetFromJsonAsync<JsonDocument>("/api/v1/statistics" + query))!;

    [Fact]
    public async Task Lecturer_totals_are_scoped_and_reports_count_submissions_not_comparison_runs()
    {
        var f = await Seed(); await using var app = f.App;
        using var client = await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var response = await client.GetAsync("/api/v1/statistics");
        Assert.Equal(HttpStatusCode.OK,response.StatusCode); Assert.True(response.Headers.CacheControl?.NoStore);
        using var result = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        var root = result.RootElement; var s = root.GetProperty("summary");
        Assert.Equal(4,s.GetProperty("total").GetInt32()); Assert.Equal(2,s.GetProperty("active").GetInt32());
        Assert.Equal(1,s.GetProperty("completed").GetInt32()); Assert.Equal(1,s.GetProperty("overdue").GetInt32());
        Assert.Equal(50m,s.GetProperty("averageProgress").GetDecimal()); Assert.Equal(1,s.GetProperty("unknownProgress").GetInt32());
        Assert.Equal(3,s.GetProperty("reports").GetInt32()); Assert.Equal(1,s.GetProperty("comparedReports").GetInt32());
        Assert.Equal(2,s.GetProperty("pendingReports").GetInt32());
        Assert.Equal(1,s.GetProperty("pendingPlans").GetInt32()); Assert.Equal(1,s.GetProperty("pendingReviews").GetInt32());
        Assert.Equal(1,s.GetProperty("pendingGuidance").GetInt32());
        Assert.Equal(4,root.GetProperty("statuses").EnumerateArray().Sum(x => x.GetProperty("value").GetInt32()));
        Assert.Equal(2,root.GetProperty("progress").EnumerateArray().Sum(x => x.GetProperty("value").GetInt32()));
        Assert.Single(root.GetProperty("lecturers").EnumerateArray());
        Assert.Equal(2,root.GetProperty("periods").GetArrayLength());
        Assert.Equal(10,root.GetProperty("capacities")[0].GetProperty("maxStudents").GetInt32());
        Assert.DoesNotContain("RIÊNG TƯ",root.GetRawText()); Assert.DoesNotContain("fileContent",root.GetRawText());
        Assert.DoesNotContain("password",root.GetRawText(),StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Period_filter_changes_counts_but_not_global_capacity()
    {
        var f = await Seed(); await using var app = f.App;
        using var client = await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var result = await Get(client,$"?periodId={f.Period}");
        var root = result.RootElement;
        Assert.Single(root.GetProperty("projects").EnumerateArray());
        Assert.Equal(2,root.GetProperty("summary").GetProperty("reports").GetInt32());
        Assert.Equal(1,root.GetProperty("summary").GetProperty("pendingReports").GetInt32());
        Assert.Equal(2,root.GetProperty("capacities")[0].GetProperty("currentStudents").GetInt32());
        Assert.Equal(8,root.GetProperty("capacities")[0].GetProperty("remaining").GetInt32());
    }

    [Fact]
    public async Task Admin_can_filter_lecturer_and_period_together_and_empty_scope_is_zero()
    {
        var f = await Seed(); await using var app = f.App;
        using var client = await WeeklyReportsIntegrationTests.Login(app,"admin");
        using var all = await Get(client); Assert.Equal(5,all.RootElement.GetProperty("summary").GetProperty("total").GetInt32());
        using var selected = await Get(client,$"?lecturerId={f.Lecturer}&periodId={f.SecondPeriod}");
        Assert.Equal(3,selected.RootElement.GetProperty("projects").GetArrayLength());
        using var empty = await Get(client,$"?lecturerId={f.OtherLecturer}&periodId={f.Period}");
        var root = empty.RootElement;
        Assert.Empty(root.GetProperty("projects").EnumerateArray());
        Assert.Equal(0,root.GetProperty("summary").GetProperty("reports").GetInt32());
        Assert.Equal(JsonValueKind.Null,root.GetProperty("summary").GetProperty("averageProgress").ValueKind);
        Assert.Equal(JsonValueKind.Null,root.GetProperty("capacities")[0].GetProperty("maxStudents").ValueKind);
        Assert.Equal(1,root.GetProperty("capacities")[0].GetProperty("currentStudents").GetInt32());
    }

    [Fact]
    public async Task Unknown_progress_is_not_zero_and_unconfirmed_percent_is_not_used()
    {
        var f = await Seed(); await using var app = f.App;
        using var client = await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var result = await Get(client,$"?periodId={f.SecondPeriod}");
        var root = result.RootElement;
        Assert.Equal(JsonValueKind.Null,root.GetProperty("summary").GetProperty("averageProgress").ValueKind);
        var row = Assert.Single(root.GetProperty("projects").EnumerateArray(),p => p.GetProperty("id").GetGuid() == f.UnknownProject);
        Assert.Equal(JsonValueKind.Null,row.GetProperty("percent").ValueKind);
        Assert.Equal("overdue",row.GetProperty("health").GetString());
    }

    [Fact]
    public async Task Authorization_and_filter_validation_cannot_expand_lecturer_scope()
    {
        var f = await Seed(); await using var app = f.App;
        using var anonymous = app.CreateClient(); Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync("/api/v1/statistics")).StatusCode);
        using var student = await WeeklyReportsIntegrationTests.Login(app,"owner"); Assert.Equal(HttpStatusCode.Forbidden,(await student.GetAsync("/api/v1/statistics")).StatusCode);
        using var lecturer = await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        Assert.Equal(HttpStatusCode.Forbidden,(await lecturer.GetAsync($"/api/v1/statistics?lecturerId={f.OtherLecturer}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await lecturer.GetAsync($"/api/v1/statistics?periodId={f.OutsidePeriod}")).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await lecturer.GetAsync("/api/v1/statistics?periodId=invalid")).StatusCode);
        using var admin = await WeeklyReportsIntegrationTests.Login(app,"admin");
        Assert.Equal(HttpStatusCode.BadRequest,(await admin.GetAsync($"/api/v1/statistics?lecturerId={Guid.NewGuid()}")).StatusCode);
    }

    [Fact]
    public async Task Unavailable_weekly_store_is_unknown_not_zero_and_core_data_remains_visible()
    {
        var failure = new FailReportsQuery();
        await using var app = new WeeklyReportsIntegrationTests.TestApp(services =>
            services.ConfigureDbContext<WeeklyReportsDbContext>(options => options.AddInterceptors(failure)));
        await app.Seed(); failure.Enabled = true;
        using var client = await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var result = await Get(client);
        var root = result.RootElement;
        Assert.False(root.GetProperty("reportsAvailable").GetBoolean());
        Assert.Equal(1,root.GetProperty("summary").GetProperty("total").GetInt32());
        Assert.Equal(JsonValueKind.Null,root.GetProperty("summary").GetProperty("reports").ValueKind);
        Assert.Equal(JsonValueKind.Null,root.GetProperty("summary").GetProperty("pendingReports").ValueKind);
        Assert.Equal(JsonValueKind.Null,root.GetProperty("projects")[0].GetProperty("reports").ValueKind);
    }
}
