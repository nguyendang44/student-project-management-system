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

public sealed class WordComparisonNoteTests
{
    private static async Task<(Guid Project, Guid Comparison, Guid Weekly)> Seed(WeeklyReportsIntegrationTests.TestApp app)
    {
        await app.Seed(); using var scope = app.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>(); var p = await db.Projects.SingleAsync();
        var repo = new RepositoryLink { ProjectId = p.Id, RepositoryUrl = "https://github.com/demo/office" };
        var run = new GitProgressRun { ProjectId = p.Id, RepositoryLinkId = repo.Id, Status = "COMPLETED" };
        db.Repositories.Add(repo); db.GitProgressRuns.Add(run); await db.SaveChangesAsync();
        var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
        var report = new WeeklyReport { ProjectId = p.Id, StudentUserId = p.StudentUserId, FileName = "Bao-cao.docx", FileContent = [1, 2, 3] };
        var row = new WordComparisonHistory { Id = Guid.NewGuid(), ProjectId = p.Id, WeeklyReportId = report.Id,
            GitProgressRunId = run.Id, FileName = report.FileName, Score = 50, Full = 3, Missing = 3,
            SelectionJson = "ORIGINAL_SELECTION", ResultJson = "ORIGINAL_RESULT", FileHash = "ORIGINAL_HASH", CompletedAt = DateTimeOffset.UtcNow };
        weekly.Reports.Add(report); weekly.Comparisons.Add(row); await weekly.SaveChangesAsync();
        return (p.Id, row.Id, report.Id);
    }
    [Fact]
    public async Task Assigned_lecturer_saves_note_student_reads_it_without_changing_saved_score_or_Word()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); var t = await Seed(app);
        using var teacher = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        var url = $"/api/v1/v11/word-comparisons/{t.Comparison}/note";
        var response = await teacher.PutAsJsonAsync(url, new { text = "  Bổ sung minh chứng.\nGiữ kết quả gốc.  ", expectedVersion = (Guid?)null, score = 100 });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var saved = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        var version = saved.RootElement.GetProperty("version").GetGuid();
        using var owner = await WeeklyReportsIntegrationTests.Login(app, "owner");
        using var read = (await owner.GetFromJsonAsync<JsonDocument>(url))!;
        Assert.False(read.RootElement.GetProperty("canWrite").GetBoolean());
        Assert.Equal("Bổ sung minh chứng.\nGiữ kết quả gốc.", read.RootElement.GetProperty("note").GetProperty("text").GetString());
        Assert.Equal("lecturer", read.RootElement.GetProperty("note").GetProperty("actorName").GetString());
        Assert.Equal(HttpStatusCode.Conflict, (await teacher.PutAsJsonAsync(url, new { text = "Không được ghi đè", expectedVersion = Guid.NewGuid() })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await teacher.PutAsJsonAsync(url, new { text = "Nhận xét mới", expectedVersion = version })).StatusCode);
        using var scope = app.Services.CreateScope(); var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
        var snapshot = await weekly.Comparisons.SingleAsync(); Assert.Equal(50m, snapshot.Score); Assert.Equal(3, snapshot.Full); Assert.Equal(3, snapshot.Missing);
        Assert.Equal("ORIGINAL_SELECTION", snapshot.SelectionJson); Assert.Equal("ORIGINAL_RESULT", snapshot.ResultJson); Assert.Equal("ORIGINAL_HASH", snapshot.FileHash);
        Assert.Equal(new byte[] { 1, 2, 3 }, (await weekly.Reports.SingleAsync()).FileContent);
        Assert.Equal("Nhận xét mới", (await weekly.Annotations.SingleAsync()).Text);
    }
    [Theory]
    [InlineData("owner", true)]
    [InlineData("admin", true)]
    [InlineData("other", false)]
    [InlineData("wrong", false)]
    public async Task Only_assigned_lecturer_can_write_notes_and_project_read_permissions_apply(string account, bool canRead)
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); var t = await Seed(app);
        using var client = await WeeklyReportsIntegrationTests.Login(app, account); var url = $"/api/v1/v11/word-comparisons/{t.Comparison}/note";
        Assert.Equal(canRead ? HttpStatusCode.OK : HttpStatusCode.Forbidden, (await client.GetAsync(url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync(url, new { text = "Không được ghi", expectedVersion = (Guid?)null })).StatusCode);
        Assert.Equal(canRead ? HttpStatusCode.OK : HttpStatusCode.Forbidden,
            (await client.GetAsync($"/api/v1/v11/projects/{t.Project}/word-comparison-annotations")).StatusCode);
    }
    [Fact]
    public async Task Note_validation_rejects_empty_and_overlong_text_and_prevents_a_stale_first_save()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); var t = await Seed(app);
        using var teacher = await WeeklyReportsIntegrationTests.Login(app, "lecturer"); var url = $"/api/v1/v11/word-comparisons/{t.Comparison}/note";
        foreach (var text in new string?[] { null, "", "   ", new('x', 4001), "Bad\u0000text" })
            Assert.Equal(HttpStatusCode.BadRequest, (await teacher.PutAsJsonAsync(url, new { text, expectedVersion = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await teacher.PutAsJsonAsync(url, new { text = new string('x', 4000), expectedVersion = (Guid?)null })).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict, (await teacher.PutAsJsonAsync(url, new { text = "Ghi đè từ cửa sổ cũ", expectedVersion = (Guid?)null })).StatusCode);
        using var anonymous = app.CreateClient(); Assert.Equal(HttpStatusCode.Unauthorized, (await anonymous.GetAsync(url)).StatusCode);
    }
    [Fact]
    public async Task Original_submitted_source_survives_file_detachment_and_annotation_is_deleted_with_its_snapshot()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); var t = await Seed(app);
        using var teacher = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        Assert.Equal(HttpStatusCode.NoContent, (await teacher.DeleteAsync($"/api/v1/v11/weekly-reports/{t.Weekly}")).StatusCode);
        using (var scope = app.Services.CreateScope())
        {
            var weekly = scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
            Assert.Null((await weekly.Comparisons.SingleAsync()).WeeklyReportId);
            Assert.Equal("submitted", (await weekly.Annotations.SingleAsync()).SourceKind);
        }
        using var annotations = (await teacher.GetFromJsonAsync<JsonDocument>($"/api/v1/v11/projects/{t.Project}/word-comparison-annotations"))!;
        Assert.Equal("submitted", annotations.RootElement.GetProperty("items")[0].GetProperty("sourceKind").GetString());
        Assert.Equal(HttpStatusCode.NoContent, (await teacher.DeleteAsync($"/api/v1/v11/word-comparisons/{t.Comparison}")).StatusCode);
        using var check = app.Services.CreateScope(); Assert.Empty(await check.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Annotations.ToListAsync());
    }
    [Fact]
    public async Task History_repository_metadata_is_scoped_to_the_accessible_project()
    {
        await using var app = new WeeklyReportsIntegrationTests.TestApp(); var t = await Seed(app);
        using var teacher = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        using var list = (await teacher.GetFromJsonAsync<JsonDocument>($"/api/v1/v11/projects/{t.Project}/word-comparisons"))!;
        var metadata = list.RootElement.GetProperty("repositories"); Assert.Equal(1, metadata.GetArrayLength());
        Assert.Equal("https://github.com/demo/office", metadata[0].GetProperty("repositoryUrl").GetString());
        Assert.DoesNotContain("ORIGINAL_SELECTION", list.RootElement.GetRawText()); Assert.DoesNotContain("ORIGINAL_RESULT", list.RootElement.GetRawText());
    }
}
