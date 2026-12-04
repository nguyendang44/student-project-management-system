using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StudentProjects.Infrastructure.Persistence;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;
public sealed class WordFunctionFlowTests
{
    private static AiGitProgressClient Client(HttpClient http) => new(http, new ConfigurationBuilder().Build());
    [Fact]
    public async Task Grouping_reads_all_items_and_reuses_function_across_batches_before_receiving_git()
    {
        var items=Enumerable.Range(1,25).Select(i=>new WordDocumentItem(i,"Thêm thao tác " + i,"Liên kết GitHub","Đoạn " + i,"context",false)).ToArray();
        var classified=new List<int>(); var grouped=new List<int>(); var groups=0;
        using var http=new HttpClient(new Reply((_,data)=>{
            if(data.TryGetProperty("wordFunction",out var whole))
                return new{id=whole.GetProperty("id").GetInt32(),coveragePercent=0,reason="Chưa có bằng chứng cho chức năng",supportedAspects=Array.Empty<string>(),missingAspects=new[]{"Chưa có mã phù hợp"},evidenceIds=Array.Empty<int>()};
            Assert.False(data.TryGetProperty("evidence",out _));
            if(data.TryGetProperty("documentItems",out var docs)) {
                classified.AddRange(docs.EnumerateArray().Select(i=>i.GetProperty("id").GetInt32()));
                return new{items=docs.EnumerateArray().Select(i=>new{id=i.GetProperty("id").GetInt32(),kind="work"}).ToArray()};
            }
            var ids=data.GetProperty("workItems").EnumerateArray().Select(i=>i.GetProperty("id").GetInt32()).ToArray();
            grouped.AddRange(ids);groups++;
            if(groups>1)Assert.Single(data.GetProperty("existingFunctions").EnumerateArray());
            return new{functions=new[]{new{id=1,title="Liên kết GitHub",sourceIds=ids}}};
        })){BaseAddress=new("http://localhost:11434/")};
        var answer=await Client(http).RecognizeWordFunctionsAsync(new(1000,25,0,0,0,items,[]),CancellationToken.None);
        Assert.Equal(Enumerable.Range(1,25),classified);Assert.Equal(classified,grouped);
        Assert.Equal(classified,Assert.Single(answer.Functions).SourceIds);Assert.True(groups>1);
        var function=Assert.Single(answer.Functions);
        var comparison=await Client(http).CompareWordFunctionsAsync([new(function.Id,function.Title,
            items.Select(i=>new WordReportLine(i.Id,i.Text,i.Section,i.Location)).ToArray())],
            [new(1,"Git","backend/Code.cs","+db.Repositories.Add(link);")],CancellationToken.None);
        Assert.Equal(function.Title,Assert.Single(comparison.Items).Claim);Assert.Equal(1,comparison.Missing);
    }

    [Theory]
    [InlineData("{\"functions\":[]}")]
    [InlineData("{\"functions\":[{\"id\":1,\"title\":\"Test\",\"sourceIds\":[999]}]}")]
    [InlineData("{\"functions\":[{\"id\":1,\"title\":\"Test\",\"sourceIds\":[1]}]}")]
    [InlineData("{\"functions\":[{\"id\":1,\"title\":\"Test\",\"sourceIds\":[1,1]}]}")]
    [InlineData("[]")]
    public void Missing_foreign_duplicate_sources_never_change_the_denominator(string json)
    {
        using var parsed=JsonDocument.Parse(json);
        Assert.Throws<InvalidDataException>(()=>WordFunctionPolicy.ValidateGroups(parsed.RootElement,
            [new(1,"A","A","1","work",true),new(2,"B","B","2","work",true)],new Dictionary<int,WordReportedFunction>(),2));
    }

    [Fact]
    public void Percentage_counts_functions_and_requires_all_source_results()
    {
        WordReportLine[] claims=[new(1,"A"),new(2,"B"),new(3,"C")];
        WordEvidence[] e=[new(1,"Git","backend/Code.cs","+db.Repositories.Add(link);")];
        var first=WordFunctionPolicy.Aggregate(new(1,"Chức năng A",claims),[new(1,"A","full",e),new(2,"B","full",e),new(3,"C","missing",[])]);
        var second=WordFunctionPolicy.Aggregate(new(2,"Chức năng B",[new(4,"D")]),[new(4,"D","full",e)]);
        var score=GitProgressWordComparison.Score([first,second]);
        Assert.Equal("partial",first.Status);Assert.Equal(75m,score.Score);Assert.Equal(2,score.Items.Count);
        Assert.Throws<InvalidDataException>(()=>WordFunctionPolicy.Aggregate(new(1,"Thiếu ý",claims),[new(1,"A","full",e)]));
    }

    [Fact]
    public async Task Incomplete_comparison_is_split_with_constrained_ids_and_without_fabricating_missing_rows()
    {
        var calls=new List<int>();
        using var http=new HttpClient(new Reply((payload,data)=>{
            var claims=data.GetProperty("claims").EnumerateArray().ToArray();calls.Add(claims.Length);
            var context=data.GetProperty("evidence")[0];
            Assert.Equal(new string('x',900),context.GetProperty("FeatureDescription").GetString());
            Assert.Equal("Bước triển khai trong báo cáo Git",context.GetProperty("ImplementationSteps").GetString());
            var schema=payload.GetProperty("format").GetProperty("properties").GetProperty("items");
            Assert.Equal(claims.Length,schema.GetProperty("minItems").GetInt32());
            Assert.Equal(claims.Length,schema.GetProperty("maxItems").GetInt32());
            if(claims.Length>1)return new{items=Array.Empty<object>()};
            return new{items=claims.Select(c=>new{id=c.GetProperty("Id").GetInt32(),status="missing",evidenceIds=Array.Empty<int>()}).ToArray()};
        })){BaseAddress=new("http://localhost:11434/")};
        var answer=await Client(http).CompareWordAsync(Enumerable.Range(1,4).Select(i=>new WordReportLine(i,"Thêm thao tác " + i)).ToArray(),
            [new(1,"Git","backend/Code.cs","+db.Repositories.Add(link);",FeatureDescription:new string('x',900),ImplementationSteps:"Bước triển khai trong báo cáo Git")],CancellationToken.None);
        Assert.Equal(new[]{4,2,1,1,2,1,1},calls);Assert.Equal(Enumerable.Range(1,4),answer.Items.Select(i=>i.Id));
    }

    [Fact]
    public async Task Invalid_single_item_has_one_retry_and_cancellation_makes_no_more_calls()
    {
        var calls=0;
        using var http=new HttpClient(new Reply((_,_)=>{calls++;return new{items=Array.Empty<object>()};})){BaseAddress=new("http://localhost:11434/")};
        WordReportLine[] claims=[new(1,"A")];WordEvidence[] e=[new(1,"Git","backend/Code.cs","+db.Repositories.Add(link);")];
        await Assert.ThrowsAsync<InvalidDataException>(()=>Client(http).CompareWordAsync(claims,e,CancellationToken.None));
        Assert.Equal(2,calls);using var c=new CancellationTokenSource();c.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Client(http).CompareWordAsync(claims,e,c.Token));Assert.Equal(2,calls);
    }

    [Fact]
    public async Task Function_endpoint_requires_assigned_lecturer_and_returns_one_function_for_many_source_items()
    {
        var calls=0;
        using var http=new HttpClient(new Reply((_,data)=>{
            calls++;
            return new{id=data.GetProperty("wordFunction").GetProperty("id").GetInt32(),coveragePercent=0,reason="Chưa có bằng chứng cho chức năng",supportedAspects=Array.Empty<string>(),missingAspects=new[]{"Chưa có mã phù hợp"},evidenceIds=Array.Empty<int>()};
        })){BaseAddress=new("http://localhost:11434/")};
        using var app=new WeeklyReportsIntegrationTests.TestApp(services=>{
            services.RemoveAll<AiGitProgressClient>();services.AddSingleton(_=>Client(http));
        });
        await app.Seed();Guid runId;
        using(var scope=app.Services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var run=new StudentProjects.Domain.Entities.GitProgressRun{ProjectId=(await db.Projects.SingleAsync()).Id,Status="COMPLETED",
                EvidenceJson="""[{"title":"Liên kết GitHub","citations":[{"file":"backend/Code.cs","evidence":"+db.Repositories.Add(link);"}]}]"""};
            db.GitProgressRuns.Add(run);await db.SaveChangesAsync();runId=run.Id;
        }
        var input=new {functions=new[]{new WordFunctionInput(1,"Liên kết GitHub",[new(1,"Thêm thao tác A"),new(2,"Thêm thao tác B")])}};
        foreach(var login in new[]{"owner","wrong"}) {
            using var client=await WeeklyReportsIntegrationTests.Login(app,login);
            Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync($"/api/v1/v11/progress/{runId}/word-functions-comparison",input)).StatusCode);
        }
        Assert.Equal(0,calls);
        using var assigned=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var response=await assigned.PostAsJsonAsync($"/api/v1/v11/progress/{runId}/word-functions-comparison",input);
        Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        var result=(await response.Content.ReadFromJsonAsync<WordComparisonResult>())!;
        Assert.Equal("Liên kết GitHub",Assert.Single(result.Items).Claim);Assert.Equal(1,result.Missing);Assert.True(calls>0);
    }

    [Fact]
    public async Task Grouping_recovers_from_missing_groups_by_splitting_and_preserves_sparse_word_ids()
    {
        var ids=new[]{11,22,33,44};var calls=new List<int>();
        var items=ids.Select(i=>new WordDocumentItem(i,"Thêm xử lý " + i,"Liên kết GitHub","Đoạn " + i,"context",false)).ToArray();
        using var http=new HttpClient(new Reply((payload,data)=>{
            if(data.TryGetProperty("documentItems",out var docs))
                return new{items=docs.EnumerateArray().Select(i=>new{id=i.GetProperty("id").GetInt32(),kind="work"}).ToArray()};
            var work=data.GetProperty("workItems").EnumerateArray().ToArray();calls.Add(work.Length);
            var required=payload.GetProperty("format").GetProperty("properties").GetProperty("functions").GetProperty("items").GetProperty("required").EnumerateArray().Select(i=>i.GetString()).ToArray();
            Assert.DoesNotContain("id",required);
            if(work.Length>1)return new{functions=Array.Empty<object>()};
            return new{functions=new[]{new{title="Liên kết GitHub",sourceIds=new[]{work[0].GetProperty("id").GetInt32()}}}};
        })){BaseAddress=new("http://localhost:11434/")};
        var result=await Client(http).RecognizeWordFunctionsAsync(new(100,4,0,0,0,items,[]),CancellationToken.None);
        Assert.Equal(new[]{4,2,1,1,2,1,1},calls);
        var function=Assert.Single(result.Functions);Assert.Equal(1,function.Id);Assert.Equal(ids,function.SourceIds);
    }

    [Fact]
    public void Backend_owns_function_ids_and_merges_only_typographic_title_duplicates()
    {
        using var json=JsonDocument.Parse("""{"functions":[{"id":999,"title":"  Liên kết  GitHub ","sourceIds":[1]},{"id":-8,"title":"LIÊN KẾT GITHUB","sourceIds":[2]}]}""");
        var result=WordFunctionPolicy.ValidateGroups(json.RootElement,
            [new(1,"A","A","1","work",true),new(2,"B","B","2","work",true)],new Dictionary<int,WordReportedFunction>(),2);
        var function=Assert.Single(result);Assert.Equal(1,function.Id);Assert.Equal(new[]{1,2},function.SourceIds);
        using var next=JsonDocument.Parse("""{"functions":[{"title":"liên kết github","sourceIds":[3]}]}""");
        var reused=Assert.Single(WordFunctionPolicy.ValidateGroups(next.RootElement,[new(3,"C","C","3","work",true)],new Dictionary<int,WordReportedFunction>{{1,function}},3));
        Assert.Equal(1,reused.Id);Assert.Equal(function.Title,reused.Title);
    }

    [Fact]
    public async Task Persistent_bad_group_reference_has_one_single_item_retry_and_clear_stage_reason()
    {
        var calls=0;
        using var http=new HttpClient(new Reply((_,data)=>{
            if(data.TryGetProperty("documentItems",out _))return new{items=new[]{new{id=7,kind="work"}}};
            calls++;return new{functions=new[]{new{title="Liên kết GitHub",sourceIds=new[]{999}}}};
        })){BaseAddress=new("http://localhost:11434/")};
        var error=await Assert.ThrowsAsync<InvalidDataException>(()=>Client(http).RecognizeWordFunctionsAsync(
            new(10,1,0,0,0,[new(7,"Thêm xử lý","GitHub","Đoạn 1","context",false)],[]),CancellationToken.None));
        Assert.Equal(2,calls);Assert.Contains("Bước tổng hợp chức năng",error.Message);Assert.Contains("ngoài",error.Message);
    }

    [Fact]
    public async Task Cancelling_grouping_does_not_start_any_retry()
    {
        using var cancel=new CancellationTokenSource();var calls=0;
        using var http=new HttpClient(new Reply((_,data)=>{
            if(data.TryGetProperty("documentItems",out _))return new{items=new[]{new{id=7,kind="work"}}};
            calls++;cancel.Cancel();return new{functions=Array.Empty<object>()};
        })){BaseAddress=new("http://localhost:11434/")};
        await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>Client(http).RecognizeWordFunctionsAsync(
            new(10,1,0,0,0,[new(7,"Thêm xử lý","GitHub","Đoạn 1","context",false)],[]),cancel.Token));
        Assert.Equal(1,calls);
    }

    private sealed class Reply(Func<JsonElement,JsonElement,object> callback):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var payload=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var prompt=payload.RootElement.GetProperty("prompt").GetString()!;
            using var data=JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{",StringComparison.Ordinal)+1)..]);
            var answer=callback(payload.RootElement,data.RootElement);
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,response=JsonSerializer.Serialize(answer)}))};
        }
    }
}
