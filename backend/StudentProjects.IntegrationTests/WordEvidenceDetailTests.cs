using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;
public sealed class WordEvidenceDetailTests
{
    [Theory]
    [InlineData(4,0,1,"partial",80)]
    [InlineData(3,2,0,"partial",80)]
    [InlineData(5,0,1,"full",83.33)]
    [InlineData(4,1,0,"full",90)]
    [InlineData(0,0,5,"missing",0)]
    public void Strictly_above_80_is_full_and_contributes_one(int full,int partial,int missing,string status,double percent)
    {
        var claims=Enumerable.Range(1,full+partial+missing).Select(i=>new WordReportLine(i,"Ý " + i)).ToArray();
        WordEvidence[] evidence=[new(1,"Git","backend/Code.cs","+Work();")];
        var rows=claims.Select((c,i)=>new WordComparisonRow(c.Id,c.Text,i<full?"full":i<full+partial?"partial":"missing",i<full+partial?evidence:[])).ToArray();
        var result=WordFunctionPolicy.Aggregate(new(1,"Chức năng",claims),rows);
        Assert.Equal(status,result.Status);Assert.Equal((decimal)percent,result.CoveragePercent);
        Assert.Equal(status=="full"?100m:status=="partial"?50m:0m,GitProgressWordComparison.Score([result]).Score);
    }

    [Fact]
    public void Operation_boundaries_block_cross_assigned_citations_but_keep_both_commit_and_branch_when_required()
    {
        WordEvidence[] lines=[new(1,"Liên kết GitHub","backend/GitHub.cs","+db.Repositories.Add(link);"),
            new(2,"Gỡ liên kết GitHub","backend/GitHub.cs","+db.Repositories.Remove(link);"),
            new(3,"Xem commit","backend/GitHub.cs","+var commits = await github.GetCommitsAsync(owner, repo, ct);"),
            new(4,"Xem nhánh GitHub","backend/GitHub.cs","+var branches = await github.GetBranchesAsync(owner, repo, ct);")];
        Assert.Equal(new[]{2},WordEvidenceRelevance.Filter("Gỡ liên kết repository",null,lines).Select(e=>e.Id));
        Assert.Equal(new[]{3},WordEvidenceRelevance.Filter("Xem danh sách commit",null,lines).Select(e=>e.Id));
        Assert.Equal(new[]{3,4},WordEvidenceRelevance.Filter("Xem commit và nhánh",null,lines).Select(e=>e.Id));
        Assert.Empty(WordEvidenceRelevance.Filter("Thêm kiểm thử liên kết",null,lines));
        Assert.Empty(WordEvidenceRelevance.Filter("Program.cs đăng ký dịch vụ",null,lines));
    }

    [Fact]
    public async Task Function_comparison_never_uses_production_handlers_for_test_work()
    {
        var calls=0;
        using var http=new HttpClient(new WholeReply(data=>{
            calls++;var evidence=data.GetProperty("gitReportEvidence").EnumerateArray().ToArray();
            Assert.All(evidence,e=>Assert.Contains("Tests",e.GetProperty("File").GetString()));
            Assert.Equal("Thêm ca kiểm thử liên kết repository.",data.GetProperty("wordFunction").GetProperty("sourceParagraphs")[0].GetProperty("Text").GetString());
            return new{id=1,coveragePercent=100,reason="Có mã bổ sung kiểm thử tương ứng",supportedAspects=new[]{"Có ca kiểm thử liên kết"},missingAspects=Array.Empty<string>(),evidenceIds=new[]{3}};
        })){BaseAddress=new("http://localhost:11434/")};
        var client=new AiGitProgressClient(http,new ConfigurationBuilder().Build());
        WordFunctionInput[] input=[new(1,"Bổ sung kiểm thử GitHub",[new(42,"Thêm ca kiểm thử liên kết repository.","Kiểm thử","Đoạn 3")])];
        WordEvidence[] production=[new(1,"Repository","backend/Endpoints.cs","+public async Task Link()"),new(2,"Liên kết","backend/Endpoints.cs","+db.Repositories.Add(link);")];
        var noTest=await client.CompareWordFunctionsAsync(input,production,CancellationToken.None);Assert.Equal(0,calls);Assert.Equal("missing",Assert.Single(noTest.Items).Status);
        var test=new WordEvidence(3,"Kiểm thử GitHub","backend/IntegrationTests/GitHubTests.cs","+public async Task Student_can_link()");
        var found=await client.CompareWordFunctionsAsync(input,[..production,test],CancellationToken.None);
        var row=Assert.Single(found.Items);Assert.Equal("full",row.Status);Assert.Equal(100m,row.CoveragePercent);Assert.Null(row.Details);Assert.Equal(3,Assert.Single(row.Evidence).Id);Assert.Equal(1,calls);
    }

    [Fact]
    public async Task Whole_function_is_sent_once_without_splitting_sentences_or_counting_them_for_percentage()
    {
        var calls=0;var source="1. Thêm xử lý A; Thêm xử lý B; Thêm xử lý C; Thêm xử lý D; Thêm xử lý E; Thêm xử lý F";
        using var http=new HttpClient(new WholeReply(data=>{
            calls++;var paragraphs=data.GetProperty("wordFunction").GetProperty("sourceParagraphs");Assert.Equal(1,paragraphs.GetArrayLength());Assert.Equal(source,paragraphs[0].GetProperty("Text").GetString());
            return new{id=1,coveragePercent=85,reason="Phần chính của chức năng có bằng chứng",supportedAspects=new[]{"Có xử lý chính"},missingAspects=new[]{"Chưa đủ mã phần hỗ trợ"},evidenceIds=new[]{1}};
        })){BaseAddress=new("http://localhost:11434/")};
        var result=await new AiGitProgressClient(http,new ConfigurationBuilder().Build()).CompareWordFunctionsAsync(
            [new(1,"Xử lý dữ liệu",[new(7,source,"Báo cáo","Đoạn 1")])],[new(1,"Xử lý dữ liệu","backend/Code.cs","+Work();")],CancellationToken.None);
        var row=Assert.Single(result.Items);Assert.Equal("full",row.Status);Assert.Equal(85m,row.CoveragePercent);Assert.Equal(100m,result.Score);Assert.Null(row.Details);Assert.Single(row.MissingAspects!);Assert.Equal(1,calls);
    }

    [Fact]
    public async Task Frontend_invocation_is_not_forced_to_prove_backend_storage_or_new_login()
    {
        using var http=new HttpClient(new Reply((claims,_)=>new{items=claims.Select(c=>new{id=c.GetProperty("Id").GetInt32(),status="full",evidenceIds=new[]{1}}).ToArray()})){BaseAddress=new("http://localhost:11434/")};
        var result=await new AiGitProgressClient(http,new ConfigurationBuilder().Build()).CompareWordAsync(
            [new(1,"Frontend của sinh viên đang đăng nhập gọi githubApi.link(projectId, repositoryUrl).","Liên kết GitHub")],
            [new(1,"Liên kết GitHub","frontend/GitHub.vue","+await githubApi.link(projectId, url);")],CancellationToken.None);
        Assert.Equal("full",Assert.Single(result.Items).Status);
    }

    [Fact]
    public void Repeating_a_clause_does_not_increase_its_weight()
    {
        var source="Thêm xử lý A; Thêm xử lý A; Thêm xử lý B";
        var details=WordClaimBreakdown.Split([new(1,source)]);
        Assert.Equal(2,details.Count);Assert.All(details,d=>Assert.Equal(source,d.SourceText));
        var numbered=WordClaimBreakdown.Split([new(2,"1.2. Thêm xử lý A; Thêm xử lý B")]);
        Assert.Equal(2,numbered.Count);Assert.Equal("Thêm xử lý A",numbered[0].Text);
    }

    private sealed class WholeReply(Func<JsonElement,object> reply):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var input=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));var prompt=input.RootElement.GetProperty("prompt").GetString()!;
            using var data=JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{",StringComparison.Ordinal)+1)..]);
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,response=JsonSerializer.Serialize(reply(data.RootElement))}))};
        }
    }
    private sealed class Reply(Func<JsonElement[],JsonElement[],object> reply):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var payload=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));var prompt=payload.RootElement.GetProperty("prompt").GetString()!;
            using var data=JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{",StringComparison.Ordinal)+1)..]);
            var result=reply(data.RootElement.GetProperty("claims").EnumerateArray().ToArray(),data.RootElement.GetProperty("evidence").EnumerateArray().ToArray());
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,response=JsonSerializer.Serialize(result)}))};
        }
    }
}
