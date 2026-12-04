using System.Text.Json;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GitProgressVerificationTests
{
    private const string Backend = "backend/StudentProjects.Api/Endpoints/GitHubV10Endpoints.cs";
    private static ProgressFeatureCitation C(string line, string file = Backend) => new(file, line);
    private static ProgressAiFeature F(string name, string summary, params ProgressFeatureCitation[] citations) =>
        new(name, summary, [new("Bổ sung mã xử lý trong phạm vi chức năng được mô tả.", citations)], citations, [], [], "", "");

    [Fact]
    public void Repository_link_requires_both_add_and_persist_for_green()
    {
        var feature = F("Liên kết repository GitHub", "Bổ sung xử lý liên kết repository GitHub với đồ án.",
            C("+db.Repositories.Add(link);"), C("+await db.SaveChangesAsync(ct);"));
        Assert.Equal("green", GitProgressFeatureReport.VerifyFeature(feature).Level);
        var noSave = F(feature.Name, feature.Summary, C("+db.Repositories.Add(link);"));
        var assessment = GitProgressFeatureReport.VerifyFeature(noSave);
        Assert.Equal("yellow", assessment.Level);
        Assert.Contains(assessment.Missing, x => x.Contains("Lưu liên kết"));
    }

    [Fact]
    public void Route_only_is_yellow_and_never_proves_execution()
    {
        var assessment = GitProgressFeatureReport.VerifyFeature(F("Xem commit repository",
            "Khai báo tuyến xem danh sách commit của repository.", C("+api.MapGet(\"/repositories/{id}/commits\", Commits);")));
        Assert.Equal("yellow", assessment.Level);
        Assert.Contains("Cần mã xử lý", string.Join(" ", assessment.Missing));
    }

    [Fact]
    public void Tests_alone_are_yellow_without_execution_evidence()
    {
        var feature = F("Kiểm thử liên kết repository", "Bổ sung ca kiểm thử cho thao tác liên kết repository.",
            C("+Assert.Equal(repository.Id, response.RepositoryId);", "backend/StudentProjects.IntegrationTests/GitHubTests.cs"));
        Assert.Equal("yellow", GitProgressFeatureReport.VerifyFeature(feature).Level);
    }

    [Fact]
    public void Repository_evidence_does_not_prove_login_or_project_management()
    {
        var line = C("+db.Repositories.Add(link);");
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(F("Đăng nhập tài khoản",
            "Bổ sung chức năng đăng nhập cho người dùng hệ thống.", line)).Level);
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(F("Tạo và quản lý dự án",
            "Bổ sung thao tác tạo và quản lý dự án của sinh viên.", line)).Level);
    }

    [Fact]
    public void A_topic_highlight_flag_does_not_prove_project_management()
    {
        var feature = F("Tạo và quản lý dự án", "Bổ sung thao tác tạo và quản lý dự án của sinh viên.",
            C("+const selfCreated = t.proposedByUserId === auth.currentUser?.userId && t.status === 'APPROVED'", "frontend/src/views/TopicsManagementView.vue"));
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(feature).Level);
    }

    [Fact]
    public void Unknown_or_untrusted_citations_are_red()
    {
        var feature = F("Liên kết repository", "Bổ sung xử lý liên kết repository với đồ án.", C("+db.Repositories.Add(link);"));
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(feature, []).Level);
        var result = GitProgressFeatureReport.Screen([new(feature.Name, feature.Summary,
            [new("Bổ sung mã lưu liên kết repository vào cơ sở dữ liệu.", ["UNKNOWN"])])], [], 1);
        Assert.Empty(result.Items);
        var review = Assert.Single(result.NeedsReview);
        Assert.Equal("red", review.Verification?.Level);
        Assert.Empty(review.Citations);
    }

    [Fact]
    public void Dropped_steps_cannot_become_green_after_merge()
    {
        var feature = F("Liên kết repository", "Bổ sung xử lý liên kết repository với đồ án.",
            C("+db.Repositories.Add(link);"), C("+await db.SaveChangesAsync(ct);"))
            with { UnverifiedSteps = ["Chưa có bằng chứng cho biểu mẫu nhập URL."] };
        var merged = Assert.Single(GitProgressFeatureReport.Merge([feature, feature]));
        Assert.Equal("yellow", merged.Verification?.Level);
        Assert.Single(merged.UnverifiedSteps);
    }

    [Fact]
    public void A_backend_only_operation_can_be_green_without_frontend()
    {
        var assessment = GitProgressFeatureReport.VerifyFeature(F("Backend xem commit repository",
            "Backend lấy danh sách commit của repository được chọn.",
            C("+var commits = await github.GetCommitsAsync(owner, repo, ct);"), C("+return Results.Ok(commits);")));
        Assert.Equal("green", assessment.Level);
        Assert.Contains("chưa có kết quả chạy test", assessment.Reason);
    }

    [Fact]
    public void Valid_citations_do_not_make_unrecognized_scope_green()
    {
        var assessment = GitProgressFeatureReport.VerifyFeature(F("Cải thiện cấu trúc dự án",
            "Bổ sung cấu trúc ứng dụng theo kiến trúc đã chọn.", C("+return Results.Ok(rows);")));
        Assert.Equal("yellow", assessment.Level);
    }

    [Fact]
    public void Repository_listing_does_not_require_creating_a_new_link()
    {
        var feature = F("Xem danh sách repository đã liên kết", "Backend xem danh sách repository đã liên kết với đồ án.",
            C("+var rows = await db.Repositories.AsNoTracking().Where(r => r.ProjectId == projectId).ToListAsync(ct);"));
        Assert.Equal("green", GitProgressFeatureReport.VerifyFeature(feature).Level);
    }

    [Fact]
    public void Verification_metadata_is_camel_case_in_stored_report()
    {
        var feature = F("Xem commit repository", "Bổ sung mã lấy commit repository từ GitHub.",
            C("+var commits = await github.GetCommitsAsync(owner, repo, ct);"));
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(GitProgressFeatureReport.BuildAi([feature])));
        var metadata = json.RootElement[0].GetProperty("verification");
        Assert.Equal("green", metadata.GetProperty("level").GetString());
        Assert.Equal("evidence-levels-v1", metadata.GetProperty("version").GetString());
    }

    [Fact]
    public void Red_groups_are_not_word_or_milestone_evidence()
    {
        var citation = new { file = Backend, evidence = "+db.Repositories.Add(link);" };
        var rows = JsonSerializer.Serialize(new object[] {
            new { title = "Nhận xét sai", description = "Chưa chứng minh", citations = new[] { citation }, source = "verification-review" },
            new { title = "Nhận xét sai khác", description = "Chưa chứng minh", citations = new[] { citation }, source = "ai-feature-report", verification = new { level = "red" } },
            new { title = "Liên kết repository", description = "Có mã thêm liên kết", citations = new[] { citation }, source = "ai-feature-report", verification = new { level = "green" } },
            new { title = "Báo cáo cũ", description = "Đọc được dữ liệu cũ", citations = new[] { citation }, source = "feature-rule" }
        });
        foreach (var complete in new[] { false, true })
        {
            var evidence = GitProgressWordComparison.ReadEvidence(rows, complete);
            Assert.DoesNotContain(evidence, row => row.Title.StartsWith("Nhận xét sai"));
            Assert.Contains(evidence, row => row.Title == "Liên kết repository");
            Assert.Contains(evidence, row => row.Title == "Báo cáo cũ");
        }
    }
}
