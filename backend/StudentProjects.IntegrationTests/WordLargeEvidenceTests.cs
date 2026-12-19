using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class WordLargeEvidenceTests
{
    private static readonly WordFunctionInput Function = new(7, "Cập nhật xử lý dữ liệu", [
        new(10, "Mục đích: lưu thay đổi dữ liệu người dùng gửi lên.", "Chức năng › Mục đích", "Đoạn 1"),
        new(11, "Input: dữ liệu biểu mẫu. Output: bản ghi được cập nhật.", "Chức năng › Input và Output", "Đoạn 2"),
        new(12, "Giao diện gửi yêu cầu; backend kiểm tra, lưu thay đổi và trả kết quả.", "Chức năng › Quy trình", "Đoạn 3")]);
    private static WordEvidence[] Evidence(int count = 500) => Enumerable.Range(1,count).Select(i => new WordEvidence(i,
        "Xử lý dữ liệu", $"backend/Services/Data{i}.cs", $"+await data.SaveAsync(input{i}); // " + new string('x',150),
        Guid.Parse("11111111-1111-1111-1111-111111111111"),new('a',40),new('b',40), "Mô tả gợi ý của nhóm dữ liệu", "Có mã xử lý dữ liệu để đối chiếu.")).ToArray();
    private static AiGitProgressClient Client(HttpMessageHandler handler) => new(new HttpClient(handler) {
        BaseAddress=new Uri("http://localhost:11434/") },new ConfigurationBuilder().Build());

    [Fact]
    public async Task Large_git_scope_reads_every_eligible_line_and_scores_the_whole_function_exactly_once()
    {
        var fake=new Replies(); var source=Evidence();
        var result=await Client(fake).CompareWordFunctionsAsync([Function],source,default);
        var row=Assert.Single(result.Items);
        Assert.Equal(1,fake.FinalCalls);Assert.True(fake.SelectionCalls>1);
        Assert.Equal(source.Select(e=>e.Id).Order(),fake.Seen.Order());
        Assert.InRange(fake.MaxPrompt,1,40_000);Assert.InRange(fake.FinalInput.Count,1,24);
        Assert.Contains(1,fake.FinalInput);Assert.Contains(source.Length,fake.FinalInput);
        Assert.Equal(85m,row.CoveragePercent);Assert.Equal("full",row.Status);Assert.Equal(100m,result.Score);
        Assert.Null(row.Details);Assert.Equal("whole-function",row.AssessmentMode);
        Assert.Equal(500,row.EvidenceProcessing!.Read);Assert.Equal(500,row.EvidenceProcessing.Eligible);
        Assert.Equal(fake.SelectionCalls,row.EvidenceProcessing.SelectionRounds);
        Assert.All(row.Evidence,c=>Assert.Equal(new string('a',40),c.BaseSha));
    }

    [Fact]
    public async Task Long_AI_group_context_is_compacted_without_truncating_exact_code_or_changing_the_threshold()
    {
        var source=Evidence(1)[0] with { FeatureDescription=new string('v',50_000),ImplementationSteps=new string('s',50_000) };
        var fake=new Replies { Percent=80 };
        var result=await Client(fake).CompareWordFunctionsAsync([Function],[source],default);
        Assert.Equal(0,fake.SelectionCalls);Assert.Equal(1,fake.FinalCalls);
        var row=Assert.Single(result.Items);Assert.Equal("partial",row.Status);Assert.Equal(50m,result.Score);
        Assert.True(row.EvidenceProcessing!.ContextCompacted);
        Assert.Equal(source.Evidence,Assert.Single(row.Evidence).Evidence);
    }

    [Fact]
    public async Task Failed_shortlisting_does_not_produce_a_zero_or_a_completed_percentage()
    {
        var fake=new Replies { InvalidSelection=true };
        var exception=await Assert.ThrowsAsync<InvalidDataException>(()=>Client(fake).CompareWordFunctionsAsync([Function],Evidence(),default));
        Assert.Contains("Chưa tính tỷ lệ mới",exception.Message);
        Assert.Equal(2,fake.SelectionCalls);Assert.Equal(0,fake.FinalCalls);
    }

    [Fact]
    public async Task No_matching_lines_after_all_parts_is_one_missing_function_not_many_missing_steps()
    {
        var fake=new Replies { EmptySelection=true };
        var result=await Client(fake).CompareWordFunctionsAsync([Function],Evidence(200),default);
        Assert.Equal(200,fake.Seen.Count);Assert.Equal(0,fake.FinalCalls);
        var row=Assert.Single(result.Items);Assert.Equal("missing",row.Status);Assert.Equal(0m,result.Score);
        Assert.Equal(200,row.EvidenceProcessing!.Read);Assert.Empty(row.Evidence);
    }

    [Fact]
    public async Task Cancellation_stops_evidence_selection_and_never_reaches_the_final_estimate()
    {
        using var cancelled=new CancellationTokenSource();cancelled.Cancel();var fake=new Replies();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Client(fake).CompareWordFunctionsAsync([Function],Evidence(),cancelled.Token));
        Assert.Equal(0,fake.SelectionCalls);Assert.Equal(0,fake.FinalCalls);
    }

    [Fact]
    public async Task Evidence_processing_metadata_roundtrips_for_saved_results()
    {
        var row=Assert.Single((await Client(new Replies()).CompareWordFunctionsAsync([Function],Evidence(100),default)).Items);
        var restored=JsonSerializer.Deserialize<WordComparisonRow>(JsonSerializer.Serialize(row))!;
        Assert.Equal(row.EvidenceProcessing,restored.EvidenceProcessing);Assert.Equal(row.CoveragePercent,restored.CoveragePercent);
    }

    private sealed class Replies:HttpMessageHandler
    {
        public int SelectionCalls {get;private set;} public int FinalCalls {get;private set;}
        public int MaxPrompt {get;private set;} public HashSet<int> Seen {get;}=[];public List<int> FinalInput {get;}=[];
        public bool InvalidSelection {get;init;} public bool EmptySelection {get;init;} public decimal Percent {get;init;}=85;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var body=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var prompt=body.RootElement.GetProperty("prompt").GetString()!;MaxPrompt=Math.Max(MaxPrompt,prompt.Length);
            using var data=JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{",StringComparison.Ordinal)+1)..]);
            var function=data.RootElement.GetProperty("wordFunction");
            Assert.Equal(Function.Id,function.GetProperty("id").GetInt32());
            Assert.Equal(Function.Claims.Select(c=>c.Text),function.GetProperty("sourceParagraphs").EnumerateArray().Select(x=>x.GetProperty("Text").GetString()));
            var ids=data.RootElement.GetProperty("gitReportEvidence").EnumerateArray().Select(e=>e.GetProperty("Id").GetInt32()).ToArray();
            object answer;
            if(data.RootElement.TryGetProperty("task",out var task)&&task.GetString()=="select-word-evidence") {
                SelectionCalls++;foreach(var id in ids)Seen.Add(id);
                Assert.False(body.RootElement.GetProperty("format").GetProperty("properties").TryGetProperty("coveragePercent",out _));
                var cap=body.RootElement.GetProperty("format").GetProperty("properties").GetProperty("evidenceIds").GetProperty("maxItems").GetInt32();
                answer=new { evidenceIds=InvalidSelection?new[]{int.MaxValue}:EmptySelection?Array.Empty<int>():ids.Take(Math.Max(0,cap-1)).Append(ids[^1]).Distinct().ToArray() };
            } else {
                FinalCalls++;FinalInput.AddRange(ids);
                answer=new { id=Function.Id,coveragePercent=Percent,reason="Đánh giá toàn bộ chức năng với các dòng Git trực tiếp liên quan.",
                    supportedAspects=new[]{"Có mã xử lý dữ liệu"},missingAspects=Percent<100?new[]{"Chưa có bằng chứng kiểm tra toàn bộ hành vi"}:Array.Empty<string>(),evidenceIds=ids.Take(1).ToArray() };
            }
            return new(HttpStatusCode.OK) {Content=new StringContent(JsonSerializer.Serialize(new{response=JsonSerializer.Serialize(answer),done=true,done_reason="stop"}),Encoding.UTF8,"application/json")};
        }
    }
}
