using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GitProgressGoalFragmentsTests
{
    private const string Path = "backend/Endpoints/Requests.cs";
    private const string Accept = "+    private static async Task<IResult> AcceptRequest(Guid id)";
    private const string Update = "+    private static async Task<IResult> UpdateCapacity(Input body)";
    private const string Transaction = "+        await using var tx = db.Database.IsSqlServer();";
    private const string Period = "+        if (!await db.RegistrationPeriods.AnyAsync()) return Results.NotFound();";
    private const string Save = "+        await db.SaveChangesAsync();";
    private static ProgressAiFeature F(string name, string line, string? path = null) {
        var cite = new ProgressFeatureCitation(path ?? Path, line);
        return new(name, "Bổ sung mã xử lý phục vụ thao tác người dùng được mô tả trong các bước.",
            [new(name + ": bổ sung phần xử lý có dòng Git đối chiếu.", [cite])], [cite], [], [], "", "");
    }
    private static ProgressFile File(string patch) => new(Path, "added", 20, 0, patch);

    [Fact]
    public void Guards_and_transactions_become_steps_of_their_actual_parent_function()
    {
        var hints = GitProgressFlowHints.Build([File(string.Join('\n',
            "+    api.MapPost(\"/requests/{id}/accept\", AcceptRequest);", Accept, "+    {", Transaction, Period,
            "+        await service.AcceptAsync(id);", "+    }", Update, "+    {", Save, "+    }"))]);
        var input = new[] { F("Chấp nhận yêu cầu hướng dẫn", Accept), F("Bắt đầu giao dịch nếu là SQL Server", Transaction),
            F("Kiểm tra xem kỳ đăng ký có tồn tại không", Period), F("Cập nhật sức chứa giảng viên", Update),
            F("Gửi lại yêu cầu hướng dẫn", Save), F("Cập nhật chỉ mục cho StudentUserId", "+builder.HasIndex(x => x.StudentUserId).IsUnique();", "backend/Persistence/DbContext.cs") };
        var result = GitProgressFeatureReport.CollapseTechnicalFragments(input, hints);
        Assert.Equal(2, result.Business.Count); Assert.Single(result.Support);
        var accepted = Assert.Single(result.Business, f => f.Name == "Chấp nhận yêu cầu hướng dẫn");
        Assert.Equal(3, accepted.Steps.Count); Assert.Contains(accepted.Citations, c => c.Evidence == Transaction);
        var capacity = Assert.Single(result.Business, f => f.Name == "Cập nhật sức chứa giảng viên");
        Assert.Contains(capacity.Citations, c => c.Evidence == Save);
        Assert.Equal(input.SelectMany(f => f.Citations).Distinct().OrderBy(c => c.Evidence),
            result.Business.Concat(result.Support).SelectMany(f => f.Citations).Distinct().OrderBy(c => c.Evidence));
    }

    [Fact]
    public void Shared_lines_do_not_borrow_an_unrelated_handler_and_hunk_boundaries_reset_context()
    {
        var hints = GitProgressFlowHints.Build([File(string.Join('\n', Accept, "+    {", Period, "+    }", Update, "+    {", Period, "+    }",
            "@@ -10,2 +12,3 @@", Save))]);
        Assert.Null(hints.SingleParent([new(Path, Period)])); Assert.Null(hints.SingleParent([new(Path, Save)]));
        var result = GitProgressFeatureReport.CollapseTechnicalFragments([
            F("Chấp nhận yêu cầu hướng dẫn", Accept), F("Cập nhật sức chứa giảng viên", Update),
            F("Kiểm tra xem kỳ đăng ký có tồn tại không", Period)], hints);
        Assert.All(result.Business, f => Assert.DoesNotContain(f.Citations, c => c.Evidence == Period));
        Assert.Contains(result.Support.SelectMany(f => f.Citations), c => c.Evidence == Period);
    }

    [Theory]
    [InlineData("Cập nhật chỉ mục cho StudentUserId", "+builder.HasIndex(x => x.StudentUserId);")]
    [InlineData("Bổ sung join với Topics và RegistrationPeriods", "+join t in db.Topics on r.TopicId equals t.Id")]
    [InlineData("Bổ sung sắp xếp theo CreatedAt", "+rows.OrderByDescending(r => r.CreatedAt);")]
    [InlineData("Xử lý lỗi và kết thúc tải", "+finally { loading.value = false }")]
    [InlineData("Bổ sung các trường mới cho yêu cầu giám sát", "+public string? DraftTitle { get; set; }")]
    public void Technical_details_from_the_report_are_not_standalone_user_features(string name, string code)
    {
        var result = GitProgressFeatureReport.CollapseTechnicalFragments([F(name, code)], GitProgressFlowHints.Build([]));
        Assert.Empty(result.Business); var support = Assert.Single(result.Support);
        Assert.Equal("Các bổ sung và thay đổi nhỏ", support.Name); Assert.Contains(support.Citations, c => c.Evidence == code);
    }

    [Fact]
    public void User_visible_check_endpoints_and_test_functions_are_not_hidden_as_internal_guards()
    {
        var endpoint = F("Kiểm tra trạng thái yêu cầu", "+api.MapGet(\"/requests/{id}/status\", CheckStatus);");
        Assert.False(GitProgressFeatureReport.IsTechnicalFragment(endpoint));
        var tests = F("Kiểm tra quyền của người hướng dẫn", "+Assert.Equal(403, result.StatusCode);", "backend/StudentProjects.IntegrationTests/AccessTests.cs");
        Assert.False(GitProgressFeatureReport.IsTechnicalFragment(tests));
    }

    [Fact]
    public void Common_support_groups_are_combined_once_without_losing_evidence()
    {
        var a = F("Các bổ sung và thay đổi nhỏ", "+builder.HasIndex(x => x.Id);");
        var b = F("Các bổ sung và thay đổi nhỏ", "+return <Button onClick={onClick} />;", "frontend/src/components/ui/button.tsx");
        var merged = Assert.Single(GitProgressFeatureReport.MergeSupportGroups([a, b]));
        Assert.Equal(2, merged.Citations.Count); Assert.Equal("yellow", merged.Verification!.Level);
    }
}
