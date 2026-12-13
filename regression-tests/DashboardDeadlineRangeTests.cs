using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class DashboardDeadlineRangeTests
{
    [Theory]
    [InlineData("lecturer", "/api/v1/v08/dashboard")]
    [InlineData("owner", "/api/v1/v08/dashboard")]
    [InlineData("admin", "/api/v1/v08/dashboard")]
    public async Task Unset_deadlines_do_not_overflow_and_upcoming_uses_Vietnam_calendar_days(string account, string route)
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp();
        await app.Seed();
        var offset = TimeSpan.FromHours(7);
        var start = new DateTimeOffset(DateTimeOffset.UtcNow.ToOffset(offset).Date, offset);
        var end = start.AddDays(8);
        using (var scope = app.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var project = await db.Projects.SingleAsync();
            db.Milestones.AddRange(
                new Milestone { ProjectId = project.Id, Title = "Unset maximum", DeadlineAt = DateTimeOffset.MaxValue },
                new Milestone { ProjectId = project.Id, Title = "Unset minimum", DeadlineAt = DateTimeOffset.MinValue },
                new Milestone { ProjectId = project.Id, Title = "Before today", DeadlineAt = start.AddTicks(-1).ToUniversalTime() },
                new Milestone { ProjectId = project.Id, Title = "Today begins", DeadlineAt = start.ToUniversalTime() },
                new Milestone { ProjectId = project.Id, Title = "Last included tick", DeadlineAt = end.AddTicks(-1).ToUniversalTime() },
                new Milestone { ProjectId = project.Id, Title = "After window", DeadlineAt = end.ToUniversalTime() });
            await db.SaveChangesAsync();
        }
        using var client = await WeeklyReportsIntegrationTests.Login(app, account);
        using var response = await client.GetAsync(route);
        response.EnsureSuccessStatusCode();
        using var doc = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        if (account == "admin") return;
        var items = account == "lecturer"
            ? doc.RootElement.GetProperty("lecturerOverview").GetProperty("upcomingMilestones")
            : doc.RootElement.GetProperty("studentOverview").GetProperty("projects")[0].GetProperty("upcoming");
        var titles = items.EnumerateArray().Select(item => item.GetProperty("title").GetString()).ToArray();
        Assert.Equal(2, titles.Length);
        Assert.Contains("Today begins", titles);
        Assert.Contains("Last included tick", titles);
    }
}
