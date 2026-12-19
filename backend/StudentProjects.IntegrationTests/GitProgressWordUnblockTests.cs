using System.Text.Json;
using System.Text.Json.Nodes;
using StudentProjects.Api.Services;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class GitProgressWordUnblockTests
{
    private static ProgressAiFeature Feature(params string[] missing)
    {
        var cite=new ProgressFeatureCitation("backend/Services/CapacityService.cs","+var rows = await db.LecturerCapacities.ToListAsync();");
        return new("Xem sức chứa giảng viên","Bổ sung phần xử lý lấy danh sách sức chứa của các giảng viên.",
            [new("Backend lấy danh sách sức chứa.",[cite])],[cite],[],[],"",""){UnverifiedSteps=missing};
    }
    [Theory]
    [InlineData("Chưa có quy tắc đối chiếu đủ cụ thể để tự xác minh toàn bộ mô tả này.")]
    [InlineData("Cập nhật integration tests để kiểm tra các endpoint mới.")]
    [InlineData("Thêm trường RegistrationPeriodId vào bảng LecturerCapacities.")]
    public void Optional_rules_tests_and_schema_preparation_do_not_downgrade_verified_application_behavior(string recommendation)
    {
        var result=GitProgressFeatureReport.VerifyFeature(Feature(recommendation));
        Assert.Equal("green",result.Level);Assert.Empty(result.Missing);
        Assert.Contains("Chưa xác minh",result.Reason);
    }
    [Fact]
    public void Missing_functionality_and_absent_evidence_remain_unverified()
    {
        Assert.Equal("yellow",GitProgressFeatureReport.VerifyFeature(Feature("Chưa có xử lý kiểm tra dữ liệu đầu vào.")).Level);
        var noEvidence=Feature() with{Citations=[]};
        Assert.Equal("red",GitProgressFeatureReport.VerifyFeature(noEvidence).Level);
        var declaration=new ProgressFeatureCitation("backend/Services/CapacityService.cs","+public Task SaveAsync(Input input);");
        Assert.NotEqual("green",GitProgressFeatureReport.VerifyFeature(Feature() with{Citations=[declaration],Steps=[]}).Level);
        Assert.NotEqual("green",GitProgressFeatureReport.VerifyFeature(Feature("Thêm test cho chức năng") with{Name="Bổ sung integration tests"}).Level);
    }
    [Fact]
    public void Existing_yellow_unknown_rule_can_refresh_without_rerunning_AI_but_red_does_not()
    {
        var feature=Feature();var green=JsonSerializer.SerializeToNode(GitProgressFeatureReport.BuildAi([feature])[0])!;
        green["verification"]=JsonNode.Parse("""{"level":"yellow","missing":["Chưa có quy tắc đối chiếu đủ cụ thể để tự xác minh toàn bộ mô tả này."]}""");
        var red=green.DeepClone();red["verification"]!["level"]="red";red["source"]="verification-review";
        var result=JsonNode.Parse(GitProgressFeatureReport.RefreshVerification(new JsonArray(green,red).ToJsonString()))!.AsArray();
        Assert.Equal("green",result[0]!["verification"]!["level"]!.GetValue<string>());
        Assert.Equal("red",result[1]!["verification"]!["level"]!.GetValue<string>());
    }
    [Fact]
    public void Word_source_uses_only_safe_non_red_citations_and_warns_on_incomplete_coverage()
    {
        const string data="""[{"title":"Dữ liệu hợp lệ","verification":{"level":"green"},"citations":[{"file":"backend/Code.cs","evidence":"+await db.SaveChangesAsync();"}]},{"title":"Chưa có căn cứ","source":"verification-review","verification":{"level":"red"},"citations":[{"file":"backend/Other.cs","evidence":"+Other();"}]}]""";
        Assert.True(GitProgressCoverage.HasWordEvidence(data));
        Assert.Single(GitProgressWordComparison.ReadEvidence(data,complete:true));
        Assert.False(GitProgressCoverage.HasWordEvidence("[]"));
        Assert.False(GitProgressCoverage.HasWordEvidence("not-json"));
        var result=GitProgressCoverage.AnnotateWord(new(100,1,0,0,[]),new(){PartialCoverage=true});
        Assert.Equal(GitProgressCoverage.WordScopeWarning,result.GitCoverageWarning);
    }
}
