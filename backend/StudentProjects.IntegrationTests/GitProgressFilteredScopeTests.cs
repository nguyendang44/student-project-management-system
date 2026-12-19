using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GitProgressFilteredScopeTests
{
    private static ProgressReportDiagnostics Complete() => new(13, 0, 0, 0, 0,
        new(0, 0, 0, 0, 0, 0, 0), 6, 0, 0, 0, "accepted",
        AnalysisStatus: "available", EligibleFiles: 13, FullyAnalyzedFiles: 13,
        PlannedBatches: 26, CompletedBatches: 26, SkippedLines: 6,
        CoverageStatus: "complete", FeatureReportStatus: "accepted", GitSourcePartialCoverage: false);

    private static GitProgressRun Legacy(ProgressReportDiagnostics? diagnostics = null, bool sourcePartial = false)
    {
        var d = diagnostics ?? Complete() with { CoverageStatus = "partial", GitSourcePartialCoverage = null };
        var summary = GitProgressEvidencePolicy.ComposeSummary(new(new('a', 40), new('b', 40), 1,
            [new("backend/Services/Test.cs", "modified", 1, 0, "+await db.SaveChangesAsync();")], sourcePartial), 13, 6);
        summary += " Phạm vi AI: 13/13 file văn bản đủ điều kiện đã phân tích hết phần patch an toàn, 26/26 lượt Ollama hoàn thành." +
            " Chưa đầy đủ: 0 file thiếu patch, 6 dòng bị ẩn do an toàn/độ dài, 0 đoạn vượt giới hạn, 0 lượt chưa hoàn tất." +
            " PHÂN TÍCH CHƯA ĐẦY ĐỦ: chưa dùng báo cáo này để tính tỷ lệ Word. Các phần đã đọc được giữ lại.";
        return new() { Status = "COMPLETED", ModelName = "qwen2.5-coder:7b|gp-web-v5.5|run:test",
            PartialCoverage = true, EvidenceJson = GitProgressDiagnostics.Write([], d), Summary = summary };
    }

    [Fact]
    public void Policy_exclusions_do_not_mean_unprocessed_AI_work()
    {
        Assert.False(GitProgressCoverage.IsIncomplete(Complete()));
        Assert.False(GitProgressCoverage.IsIncomplete(Legacy()));
        Assert.Equal("complete", GitProgressCoverage.DiagnosticsFor(Legacy())!.CoverageStatus);
        Assert.Equal(6, GitProgressCoverage.DiagnosticsFor(Legacy())!.SkippedLines);
        var original = Legacy(); var stored = original.EvidenceJson; var summary = original.Summary;
        var displayed = GitProgressCoverage.SummaryFor(original);
        Assert.DoesNotContain("CHƯA ĐẦY ĐỦ", displayed);
        Assert.DoesNotContain("Chưa đầy đủ:", displayed);
        Assert.Contains("Đã lọc 6 dòng", displayed);
        Assert.Equal(stored, original.EvidenceJson); Assert.Equal(summary, original.Summary);
        Assert.Null(GitProgressCoverage.AnnotateWord(new(100, 1, 0, 0, []), original).GitCoverageWarning);
    }

    [Theory]
    [InlineData("missing-patch")]
    [InlineData("unfinished-file")]
    [InlineData("unfinished-batch")]
    [InlineData("failed-batch")]
    [InlineData("truncated-batch")]
    [InlineData("timeout")]
    [InlineData("grouping-incomplete")]
    [InlineData("grouping-error")]
    [InlineData("omitted-evidence")]
    [InlineData("no-readable-patch")]
    public void Real_gaps_stay_incomplete_even_if_safety_lines_were_filtered(string problem)
    {
        var d = Complete() with { GitSourcePartialCoverage = null, CoverageStatus = "partial" };
        d = problem switch {
            "missing-patch" => d with { MissingPatchFiles = 1 },
            "unfinished-file" => d with { FullyAnalyzedFiles = 12 },
            "unfinished-batch" => d with { CompletedBatches = 25 },
            "failed-batch" => d with { FailedBatches = 1 },
            "truncated-batch" => d with { TruncatedBatches = 1 },
            "timeout" => d with { AnalysisStatus = "timeout" },
            "grouping-incomplete" => d with { FeatureReportStatus = "grouping-incomplete" },
            "grouping-error" => d with { FeatureReportStatus = "error" },
            "omitted-evidence" => d with { FeatureEvidenceOmitted = 1 },
            _ => d with { CoverageStatus = "no-readable-patch" }
        };
        var run = Legacy(d);
        Assert.True(GitProgressCoverage.IsIncomplete(run));
        Assert.Contains("CHƯA ĐẦY ĐỦ", GitProgressCoverage.SummaryFor(run));
        Assert.NotNull(GitProgressCoverage.AnnotateWord(new(100, 1, 0, 0, []), run).GitCoverageWarning);
    }

    [Fact]
    public void Source_API_truncation_and_unknown_old_reports_are_never_reclassified_complete()
    {
        Assert.True(GitProgressCoverage.IsIncomplete(Legacy(sourcePartial: true)));
        Assert.True(GitProgressCoverage.IsIncomplete(Complete() with { GitSourcePartialCoverage = true }));
        var run = Legacy(); run.Summary = "Unknown old report";
        Assert.True(GitProgressCoverage.IsIncomplete(run));
        run = Legacy(); run.ModelName = "old-model";
        Assert.True(GitProgressCoverage.IsIncomplete(run));
        Assert.True(GitProgressCoverage.IsIncomplete(new GitProgressRun { PartialCoverage = true }));
    }

    [Fact]
    public async Task All_safe_lines_are_read_while_secrets_and_long_lines_remain_excluded()
    {
        var handler = new Reply();
        var client = new AiGitProgressClient(new HttpClient(handler) { BaseAddress = new Uri("http://localhost:11434/") },
            new ConfigurationBuilder().Build());
        var patch = "+await service.SaveAsync(input);\n+api_key = abcdefghijklmnop\n+" + new string('x', 1700);
        var result = await client.AnalyzeAsync(new(new('a', 40), new('b', 40), 1,
            [new("backend/Services/Test.cs", "modified", 3, 0, patch)], false), default);
        Assert.Equal("complete", result.CoverageStatus); Assert.Equal(2, result.SkippedLines);
        Assert.Equal(1, result.FullyAnalyzedFiles); Assert.Equal(result.PlannedBatches, result.CompletedBatches);
        Assert.DoesNotContain("abcdefghijklmnop", handler.Request);
        Assert.DoesNotContain(new string('x', 1700), handler.Request);
        Assert.Contains("SaveAsync", handler.Request);
    }

    [Fact]
    public async Task Detail_and_history_reclassify_legacy_filtered_scope_without_modifying_saved_report()
    {
        using var app = new WeeklyReportsIntegrationTests.TestApp(); await app.Seed();
        Guid id, repoId; string originalJson, originalSummary;
        using (var scope = app.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var project = await db.Projects.SingleAsync();
            var repo = new RepositoryLink { ProjectId = project.Id, RepositoryUrl = "https://github.com/example/repo" };
            db.Repositories.Add(repo); var run = Legacy(); run.ProjectId = project.Id; run.RepositoryLinkId = repo.Id;
            db.GitProgressRuns.Add(run); await db.SaveChangesAsync();
            id = run.Id; repoId = repo.Id; originalJson = run.EvidenceJson; originalSummary = run.Summary;
        }
        using var http = await WeeklyReportsIntegrationTests.Login(app, "lecturer");
        using var detail = JsonDocument.Parse(await http.GetStringAsync($"/api/v1/v11/progress/{id}"));
        Assert.False(detail.RootElement.GetProperty("partialCoverage").GetBoolean());
        Assert.Equal("complete", detail.RootElement.GetProperty("aiDiagnostics").GetProperty("coverageStatus").GetString());
        Assert.Contains("Đã lọc 6 dòng", detail.RootElement.GetProperty("summary").GetString());
        Assert.DoesNotContain("CHƯA ĐẦY ĐỦ", detail.RootElement.GetProperty("summary").GetString());
        using var history = JsonDocument.Parse(await http.GetStringAsync($"/api/v1/v11/repositories/{repoId}/progress"));
        Assert.False(history.RootElement[0].GetProperty("partialCoverage").GetBoolean());
        Assert.Equal(6, history.RootElement[0].GetProperty("filteredLines").GetInt32());
        using var verify = app.Services.CreateScope();
        var saved = await verify.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().GitProgressRuns.SingleAsync();
        Assert.Equal(originalJson, saved.EvidenceJson); Assert.Equal(originalSummary, saved.Summary);
        Assert.True(saved.PartialCoverage);
    }

    private sealed class Reply : HttpMessageHandler
    {
        public string Request { get; private set; } = "";
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage message, CancellationToken ct)
        {
            Request = await message.Content!.ReadAsStringAsync(ct);
            return new(HttpStatusCode.OK) { Content = new StringContent(
                JsonSerializer.Serialize(new { response = "{\"items\":[]}", done_reason = "stop" }), Encoding.UTF8, "application/json") };
        }
    }
}
