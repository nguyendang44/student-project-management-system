using System.Text.Json;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed partial class GitProgressGitHubVerificationRegressionTests
{
    private const string Backend = "backend/StudentProjects.Api/Endpoints/GitHubV10Endpoints.cs";
    private static ProgressFile[] Files() => JsonSerializer.Deserialize<ProgressFile[]>(GitHubPatch)!;
    private static IReadOnlyList<ProgressAiFeature> Groups(IReadOnlyList<ProgressFile> files) =>
        GitProgressFeatureReport.GroupGitHubWork(GitProgressFeatureReport.BuildGitHubRouteReport(files), files);

    [Fact]
    public void Actual_commit_pair_has_four_green_code_groups_with_exact_patch_citations()
    {
        var files = Files();
        var groups = Groups(files);
        Assert.Equal(4, groups.Count);
        Assert.Equal(new[] { 21, 8, 7, 9 }, groups.Select(g => g.Steps.Count).ToArray());
        var trusted = files.SelectMany(f => GitProgressEvidencePolicy.AllEvidenceLines(f)
            .Select(line => new ProgressEvidenceReference("", f.Path, line))).ToArray();
        Assert.All(groups, group =>
        {
            Assert.Equal("green", group.Verification?.Level);
            Assert.Empty(group.Verification!.Missing);
            Assert.Equal("green", GitProgressFeatureReport.VerifyFeature(group, trusted).Level);
            Assert.All(group.Citations, citation => Assert.Contains(trusted,
                e => e.File == citation.File && e.Evidence == citation.Evidence));
            Assert.Contains("Chưa xác minh chạy thực tế", group.Verification.Reason);
        });
    }

    [Theory]
    [InlineData("Link", "db.SaveChangesAsync(ct)", "Liên kết và xem danh sách", "Khai báo API gỡ liên kết")]
    [InlineData("Unlink", "db.SaveChangesAsync(ct)", "Khai báo API gỡ liên kết", "Liên kết và xem danh sách")]
    [InlineData("Link", "db.Repositories.Add(link)", "Liên kết và xem danh sách", "Khai báo API gỡ liên kết")]
    [InlineData("Unlink", "db.Repositories.Remove(link)", "Khai báo API gỡ liên kết", "Liên kết và xem danh sách")]
    [InlineData("Commits", "github.GetCommitsAsync(", "Khai báo API xem commit", "Khai báo API xem nhánh")]
    [InlineData("Branches", "github.GetBranchesAsync(", "Khai báo API xem nhánh", "Khai báo API xem commit")]
    public void Missing_action_in_one_handler_is_not_supplied_by_a_neighbor(
        string handler, string token, string affectedName, string unaffectedName)
    {
        var files = Files();
        var index = Array.FindIndex(files, f => f.Path == Backend);
        var patch = files[index].Patch!;
        var start = patch.IndexOf("private static async Task<IResult> " + handler + "(", StringComparison.Ordinal);
        Assert.True(start >= 0);
        var end = patch.IndexOf("private static async Task<IResult> ", start + 1, StringComparison.Ordinal);
        if (end < 0) end = patch.Length;
        var method = patch[start..end];
        var removed = Assert.Single(method.Split('\n').Where(line => line.Contains(token, StringComparison.Ordinal)));
        files[index] = files[index] with { Patch = patch[..start] + method.Replace(removed, "") + patch[end..] };
        var groups = Groups(files);
        var affected = Assert.Single(groups.Where(g => g.Name.StartsWith(affectedName, StringComparison.Ordinal)));
        Assert.Equal("yellow", affected.Verification?.Level);
        Assert.Equal("green", Assert.Single(groups.Where(g => g.Name.StartsWith(unaffectedName, StringComparison.Ordinal))).Verification?.Level);
    }

    [Fact]
    public void Route_declarations_alone_stay_yellow()
    {
        var files = Files().Where(f => f.Path == Backend).Select(f => f with {
            Patch = string.Join('\n', f.Patch!.Split('\n').Where(line => line.Contains("api.Map", StringComparison.Ordinal)))
        }).ToArray();
        var groups = Groups(files);
        Assert.Equal(4, groups.Count);
        Assert.All(groups, group => Assert.Equal("yellow", group.Verification?.Level));
    }

    [Fact]
    public void Repository_code_still_does_not_prove_login_or_tests_passing()
    {
        var feature = Groups(Files())[0];
        var login = feature with { Name = "Đăng nhập tài khoản", Summary = "Xác thực tài khoản và mật khẩu." };
        var passed = feature with { Summary = "Tests passed; đã hoàn thành chức năng." };
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(login).Level);
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(passed).Level);
        Assert.Equal("red", GitProgressFeatureReport.VerifyFeature(feature, []).Level);
    }
}
