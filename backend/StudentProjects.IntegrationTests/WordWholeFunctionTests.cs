using System.Net;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StudentProjects.Api.Services;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class WordWholeFunctionTests
{
    private static object Answer(int id,decimal pct,int[] refs)=>new{id,coveragePercent=pct,reason="Bằng chứng hỗ trợ chức năng chính trong báo cáo",supportedAspects=pct>0?new[]{"Có mã xử lý chính"}:Array.Empty<string>(),missingAspects=pct<100?new[]{"Chưa đủ bằng chứng phần còn lại"}:Array.Empty<string>(),evidenceIds=refs};
    [Fact]
    public async Task Actual_word_keeps_five_functions_and_one_support_group_and_sends_each_whole_group_once()
    {
        using var stream=File.OpenRead(Path.Combine(AppContext.BaseDirectory,"Fixtures","WordStructuredFunctions.docx"));var doc=GitProgressWordComparison.ReadDocument(stream);
        var sent=new List<int>();var calls=0;
        using var http=new HttpClient(new Reply(data=>{
            if(data.TryGetProperty("documentItems",out var items))return new{items=items.EnumerateArray().Select(i=>new{id=i.GetProperty("id").GetInt32(),kind=WordFunctionOutline.Owner(i.GetProperty("section").GetString()) is null?"context":"work"}).ToArray()};
            Assert.False(data.TryGetProperty("workItems",out _));Assert.False(data.TryGetProperty("claims",out _));
            calls++;var function=data.GetProperty("wordFunction");var paragraphs=function.GetProperty("sourceParagraphs").EnumerateArray().ToArray();
            sent.AddRange(paragraphs.Select(p=>p.GetProperty("Id").GetInt32()));
            return Answer(function.GetProperty("id").GetInt32(),85,[data.GetProperty("gitReportEvidence")[0].GetProperty("Id").GetInt32()]);
        })){BaseAddress=new("http://localhost:11434/")};
        var client=new AiGitProgressClient(http,new ConfigurationBuilder().Build());var selection=await client.RecognizeWordFunctionsAsync(doc,CancellationToken.None);
        Assert.Equal(6,selection.Functions.Count);Assert.Equal(5,selection.Functions.Count(f=>f.Kind=="function"));Assert.Single(selection.Functions,f=>f.Kind=="support");
        Assert.Equal("Liên kết và xem danh sách repository GitHub của đồ án",selection.Functions[0].Title);Assert.Equal("Các sửa đổi nhỏ và phần hỗ trợ triển khai",selection.Functions[5].Title);
        Assert.DoesNotContain(selection.Functions,f=>f.Title=="Xem danh sách Repository GitHub");
        var firstIds=selection.Functions[0].SourceIds;
        Assert.Contains(selection.Document.Items,i=>firstIds.Contains(i.Id)&&i.Text.StartsWith("Input:"));Assert.Contains(selection.Document.Items,i=>firstIds.Contains(i.Id)&&i.Text.StartsWith("Output:"));
        WordEvidence[] evidence=[new(1,"Liên kết và xem danh sách repository của đồ án","backend/GitHub.cs","+db.Repositories.Add(link);"),
            new(2,"Xem commit","backend/GitHub.cs","+var commits = await github.GetCommitsAsync(owner, repo, ct);"),
            new(3,"Xem nhánh","backend/GitHub.cs","+var branches = await github.GetBranchesAsync(owner, repo, ct);"),
            new(4,"Gỡ liên kết","backend/GitHub.cs","+db.Repositories.Remove(link);"),new(5,"Kiểm thử GitHub","backend/IntegrationTests/GitHubTests.cs","+public async Task Student_can_link()")];
        foreach(var f in selection.Functions) {
            var function=new WordFunctionInput(f.Id,f.Title,selection.Document.Items.Where(i=>f.SourceIds.Contains(i.Id)).Select(i=>new WordReportLine(i.Id,i.Text,i.Section,i.Location)).ToArray(),f.Kind);
            var result=await client.CompareWordFunctionsAsync([function],evidence,CancellationToken.None);Assert.Equal(100m,result.Score);Assert.Null(Assert.Single(result.Items).Details);
        }
        Assert.Equal(6,calls);Assert.Equal(selection.Functions.SelectMany(f=>f.SourceIds).Order(),sent.Order());Assert.Equal(sent.Count,sent.Distinct().Count());
    }
    [Fact]
    public void Unnumbered_heading_one_keeps_workflow_and_input_in_one_function()
    {
        WordDocumentItem[] items=[new(1,"Input: tài khoản","Đăng nhập › Input","1","context",false,"Đăng nhập"),new(2,"Backend kiểm tra; tạo token; trả kết quả.","Đăng nhập › Quy trình","2","work",true,"Đăng nhập")];
        var f=Assert.Single(WordFunctionOutline.Build(items)!);Assert.Equal("Đăng nhập",f.Title);Assert.Equal(new[]{1,2},f.SourceIds);
    }
    [Fact]
    public async Task Invalid_reply_retries_the_whole_function_once_and_cancellation_stops_all_calls()
    {
        var calls=0;using var http=new HttpClient(new Reply(_=>{calls++;return new{};})){BaseAddress=new("http://localhost:11434/")};
        var ai=new AiGitProgressClient(http,new ConfigurationBuilder().Build());
        WordFunctionInput[] functions=[new(1,"Xử lý dữ liệu",[new(1,"Nhiều bước A; B; C; D.")])];WordEvidence[] evidence=[new(1,"Git","backend/Code.cs","+Work();")];
        await Assert.ThrowsAsync<InvalidDataException>(()=>ai.CompareWordFunctionsAsync(functions,evidence,CancellationToken.None));Assert.Equal(2,calls);
        using var cancel=new CancellationTokenSource();cancel.Cancel();await Assert.ThrowsAnyAsync<OperationCanceledException>(()=>ai.CompareWordFunctionsAsync(functions,evidence,cancel.Token));Assert.Equal(2,calls);
    }
    [Theory]
    [InlineData(80,"partial",50)][InlineData(80.01,"full",100)][InlineData(100,"full",100)][InlineData(0,"missing",0)]
    public void Strict_threshold_is_applied_to_whole_function_estimate(double pct,string status,int score)
    {
        using var answer=JsonDocument.Parse(JsonSerializer.Serialize(Answer(1,(decimal)pct,pct>0?[4]:[])));
        var row=WordWholeFunctionPolicy.Validate(new(1,"Chức năng",[new(1,"Nhiều câu; nhiều bước.")]),[new(4,"Git","backend/Code.cs","+Work();")],answer.RootElement);
        Assert.Equal(status,row.Status);Assert.Equal(score,GitProgressWordComparison.Score([row]).Score);Assert.Null(row.Details);
    }
    [Theory]
    [InlineData(85,true)][InlineData(85,false)][InlineData(0,true)]
    public void Invalid_or_foreign_citations_never_become_a_completed_score(int pct,bool foreign)
    {
        using var answer=JsonDocument.Parse(JsonSerializer.Serialize(Answer(1,pct,foreign?[999]:[])));
        Assert.Throws<InvalidDataException>(()=>WordWholeFunctionPolicy.Validate(new(1,"Chức năng",[new(1,"Mô tả")]),[new(1,"Git","Code.cs","+Work();")],answer.RootElement));
    }
    private sealed class Reply(Func<JsonElement,object> reply):HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            using var input=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));var prompt=input.RootElement.GetProperty("prompt").GetString()!;
            using var data=JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{",StringComparison.Ordinal)+1)..]);return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,response=JsonSerializer.Serialize(reply(data.RootElement))}))};
        }
    }
}
