using System.IO.Compression;
using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class WordComparisonHistoryTests
{
    private sealed class Model : HttpMessageHandler
    {
        public int Calls; public bool Missing;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;using var input=JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var prompt=input.RootElement.GetProperty("prompt").GetString()!;
            using var data=JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{",StringComparison.Ordinal)+1)..]);
            var root=data.RootElement;object answer;
            if(root.TryGetProperty("documentItems",out var docs)) answer=new{items=docs.EnumerateArray().Select(i=>new{id=i.GetProperty("id").GetInt32(),kind="work"}).ToArray()};
            else if(root.TryGetProperty("workItems",out var work)) answer=new{functions=new[]{new{title="Xử lý dữ liệu",sourceIds=work.EnumerateArray().Select(i=>i.GetProperty("id").GetInt32()).ToArray()}}};
            else answer=new{id=root.GetProperty("wordFunction").GetProperty("id").GetInt32(),coveragePercent=Missing?0:100,reason="Đối chiếu toàn chức năng với Git",supportedAspects=Missing?Array.Empty<string>():new[]{"Có mã xử lý dữ liệu"},missingAspects=Missing?new[]{"Chưa có bằng chứng phù hợp"}:Array.Empty<string>(),evidenceIds=Missing?Array.Empty<int>():new[]{root.GetProperty("gitReportEvidence")[0].GetProperty("Id").GetInt32()}};
            return new(HttpStatusCode.OK){Content=new StringContent(JsonSerializer.Serialize(new{done=true,response=JsonSerializer.Serialize(answer)}))};
        }
    }
    private static byte[] Word(string text="Đã bổ sung xử lý dữ liệu")
    {
        using var buffer=new MemoryStream();
        using(var zip=new ZipArchive(buffer,ZipArchiveMode.Create,true))
        using(var writer=new StreamWriter(zip.CreateEntry("word/document.xml").Open(),Encoding.UTF8))
            writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>"+text+"</w:t></w:r></w:p></w:body></w:document>");
        return buffer.ToArray();
    }
    private static async Task<(WeeklyReportsIntegrationTests.TestApp App,HttpClient Teacher,Model Model,Guid Project,Guid Run,Guid Weekly,byte[] Bytes)> Setup()
    {
        var model=new Model();var http=new HttpClient(model){BaseAddress=new("http://localhost:11434/")};
        var app=new WeeklyReportsIntegrationTests.TestApp(services=>{services.RemoveAll<AiGitProgressClient>();services.AddSingleton(_=>new AiGitProgressClient(http,new ConfigurationBuilder().Build()));});
        await app.Seed();using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
        var run=new GitProgressRun{ProjectId=project.Id,Status="COMPLETED",BaseSha=new string('a',40),HeadSha=new string('b',40),ModelName="test-model",EvidenceJson="""[{"title":"Xử lý dữ liệu","description":"Bổ sung xử lý dữ liệu","citations":[{"file":"backend/Code.cs","evidence":"+Work();"}]}]"""};
        db.GitProgressRuns.Add(run);await db.SaveChangesAsync();var bytes=Word();
        var weekly=new WeeklyReport{ProjectId=project.Id,StudentUserId=project.StudentUserId,Title="Tuần 1",FileName="Bao-cao-tuan.docx",FileContent=bytes,FileSize=bytes.Length,CreatedAt=DateTimeOffset.UtcNow};
        var files=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();files.Reports.Add(weekly);await files.SaveChangesAsync();
        return(app,await WeeklyReportsIntegrationTests.Login(app,"lecturer"),model,project.Id,run.Id,weekly.Id,bytes);
    }
    private static async Task<WordFunctionSelection> Identify(HttpClient teacher,Guid run,byte[] bytes,Guid? weekly=null)
    {
        using var form=new MultipartFormDataContent{{new ByteArrayContent(bytes),"file","Bao-cao.docx"}};
        if(weekly is not null)form.Add(new StringContent(weekly.Value.ToString()),"weeklyReportId");
        var response=await teacher.PostAsync($"/api/v1/v11/progress/{run}/word-identify",form);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        return(await response.Content.ReadFromJsonAsync<WordFunctionSelection>())!;
    }
    private static async Task<string> Compare(HttpClient teacher,Guid run,WordFunctionSelection selection)
    {
        var f=Assert.Single(selection.Functions);
        // Server must restore its signed source even if browser changes the title or original text.
        var input=new{functions=new[]{new WordFunctionInput(f.Id,"Forged title",[new(999,"Forged source")])},selectionToken=selection.SelectionToken};
        var response=await teacher.PostAsJsonAsync($"/api/v1/v11/progress/{run}/word-functions-comparison",input);Assert.Equal(HttpStatusCode.OK,response.StatusCode);
        using var json=(await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        Assert.Equal(f.Title,json.RootElement.GetProperty("items")[0].GetProperty("claim").GetString());
        return json.RootElement.GetProperty("proof").GetString()!;
    }
    [Fact]
    public async Task Complete_snapshot_survives_reload_is_idempotent_and_links_weekly_submission()
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        var selection=await Identify(teacher,t.Run,t.Bytes,t.Weekly);var proof=await Compare(teacher,t.Run,selection);
        var payload=new{selectionToken=selection.SelectionToken,receipts=new[]{proof},score=0};
        var save=await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",payload);Assert.Equal(HttpStatusCode.OK,save.StatusCode);
        using var saved=(await save.Content.ReadFromJsonAsync<JsonDocument>())!;var id=saved.RootElement.GetProperty("id").GetGuid();Assert.Equal(100m,saved.RootElement.GetProperty("score").GetDecimal());
        Assert.Equal(HttpStatusCode.OK,(await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",payload)).StatusCode);var calls=t.Model.Calls;
        using var fresh=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        using var list=JsonDocument.Parse(await fresh.GetStringAsync($"/api/v1/v11/projects/{t.Project}/word-comparisons"));Assert.Equal(1,list.RootElement.GetProperty("total").GetInt32());Assert.False(list.RootElement.GetProperty("items")[0].TryGetProperty("resultJson",out _));
        using var detail=JsonDocument.Parse(await fresh.GetStringAsync($"/api/v1/v11/word-comparisons/{id}"));
        Assert.Equal(t.Weekly,detail.RootElement.GetProperty("weeklyReportId").GetGuid());Assert.Equal("Bao-cao-tuan.docx",detail.RootElement.GetProperty("fileName").GetString());
        Assert.Equal("whole-function",detail.RootElement.GetProperty("result").GetProperty("items")[0].GetProperty("assessmentMode").GetString());
        Assert.Contains("Đã bổ sung xử lý dữ liệu",detail.RootElement.GetProperty("selection").ToString());
        using var weekly=JsonDocument.Parse(await fresh.GetStringAsync($"/api/v1/v11/projects/{t.Project}/weekly-reports"));Assert.Equal(100m,weekly.RootElement.GetProperty("items")[0].GetProperty("lastComparisonScore").GetDecimal());Assert.Equal(calls,t.Model.Calls);
        using var scope=app.Services.CreateScope();Assert.Single(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.ToListAsync());
    }
    [Fact]
    public async Task Partial_Git_with_valid_evidence_can_compare_save_and_reload_with_a_scope_warning()
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var run=await db.GitProgressRuns.SingleAsync(r=>r.Id==t.Run);run.PartialCoverage=true;
            var rows=JsonSerializer.Deserialize<List<JsonElement>>(run.EvidenceJson)!;
            var d=new ProgressReportDiagnostics(44,0,0,0,0,new(0,0,0,0,0,0,0),0,0,0,0,"grouping-incomplete",CoverageStatus:"partial",TruncatedBatches:26);
            run.EvidenceJson=GitProgressDiagnostics.Write(rows.Select(r=>(object)r).ToArray(),d);await db.SaveChangesAsync();
        }
        var selection=await Identify(teacher,t.Run,t.Bytes,t.Weekly);
        var receipt=await Compare(teacher,t.Run,selection);
        var saved=await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",new{selectionToken=selection.SelectionToken,receipts=new[]{receipt}});
        Assert.Equal(HttpStatusCode.OK,saved.StatusCode);
        using var row=JsonDocument.Parse(await saved.Content.ReadAsStringAsync());var id=row.RootElement.GetProperty("id").GetGuid();
        using var reloaded=JsonDocument.Parse(await teacher.GetStringAsync($"/api/v1/v11/word-comparisons/{id}"));
        Assert.Equal(100m,reloaded.RootElement.GetProperty("result").GetProperty("score").GetDecimal());
        Assert.Equal(GitProgressCoverage.WordScopeWarning,reloaded.RootElement.GetProperty("result").GetProperty("gitCoverageWarning").GetString());
    }
    [Fact]
    public async Task A_new_completed_comparison_preserves_the_previous_snapshot_and_zero_percent_is_saved()
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        var first=await Identify(teacher,t.Run,t.Bytes,t.Weekly);var full=await Compare(teacher,t.Run,first);
        Assert.Equal(HttpStatusCode.OK,(await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",new{selectionToken=first.SelectionToken,receipts=new[]{full}})).StatusCode);
        t.Model.Missing=true;
        var next=await Identify(teacher,t.Run,t.Bytes,t.Weekly);var missing=await Compare(teacher,t.Run,next);
        Assert.NotEqual(first.ComparisonId,next.ComparisonId);
        Assert.Equal(HttpStatusCode.OK,(await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",new{selectionToken=next.SelectionToken,receipts=new[]{missing}})).StatusCode);
        using var list=JsonDocument.Parse(await teacher.GetStringAsync($"/api/v1/v11/projects/{t.Project}/word-comparisons"));
        Assert.Equal(2,list.RootElement.GetProperty("total").GetInt32());
        var rows=list.RootElement.GetProperty("items");Assert.Equal(0m,rows[0].GetProperty("score").GetDecimal());Assert.Equal(100m,rows[1].GetProperty("score").GetDecimal());
        using var weekly=JsonDocument.Parse(await teacher.GetStringAsync($"/api/v1/v11/projects/{t.Project}/weekly-reports"));
        Assert.Equal(next.ComparisonId,weekly.RootElement.GetProperty("items")[0].GetProperty("lastComparisonId").GetGuid());
        Assert.Equal(0m,weekly.RootElement.GetProperty("items")[0].GetProperty("lastComparisonScore").GetDecimal());
    }
    [Theory]
    [InlineData("owner",true)][InlineData("admin",true)][InlineData("other",false)][InlineData("wrong",false)]
    public async Task Permissions_are_checked_for_history_and_saving(string login,bool allowed)
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        var selection=await Identify(teacher,t.Run,t.Bytes);var proof=await Compare(teacher,t.Run,selection);var payload=new{selectionToken=selection.SelectionToken,receipts=new[]{proof}};
        var save=await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",payload);Assert.Equal(HttpStatusCode.OK,save.StatusCode);
        using var json=(await save.Content.ReadFromJsonAsync<JsonDocument>())!;var id=json.RootElement.GetProperty("id").GetGuid();using var client=await WeeklyReportsIntegrationTests.Login(app,login);
        var status=allowed?HttpStatusCode.OK:HttpStatusCode.Forbidden;
        Assert.Equal(status,(await client.GetAsync($"/api/v1/v11/projects/{t.Project}/word-comparisons")).StatusCode);
        Assert.Equal(status,(await client.GetAsync($"/api/v1/v11/word-comparisons/{id}")).StatusCode);
        Assert.False((await client.PostAsJsonAsync("/api/v1/v11/word-comparisons",payload)).IsSuccessStatusCode);
    }
    [Fact]
    public async Task Missing_tampered_duplicate_or_cross_session_receipts_never_save_scores()
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        var selection=await Identify(teacher,t.Run,t.Bytes);var proof=await Compare(teacher,t.Run,selection);var other=await Identify(teacher,t.Run,t.Bytes);var otherProof=await Compare(teacher,t.Run,other);
        foreach(var receipts in new[]{Array.Empty<string>(),new[]{proof+"x"},new[]{proof,proof},new[]{otherProof}})
            Assert.Equal(HttpStatusCode.BadRequest,(await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",new{selectionToken=selection.SelectionToken,receipts})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",new{selectionToken=selection.SelectionToken+"x",receipts=new[]{proof}})).StatusCode);
        using var scope=app.Services.CreateScope();Assert.Empty(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.ToListAsync());
    }
    [Fact]
    public async Task Weekly_link_requires_exact_bytes_and_identification_alone_creates_no_history()
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        using var form=new MultipartFormDataContent{{new ByteArrayContent(Word("Changed report")),"file","Different.docx"},{new StringContent(t.Weekly.ToString()),"weeklyReportId"}};
        Assert.Equal(HttpStatusCode.BadRequest,(await teacher.PostAsync($"/api/v1/v11/progress/{t.Run}/word-identify",form)).StatusCode);Assert.Equal(0,t.Model.Calls);
        await Identify(teacher,t.Run,t.Bytes,t.Weekly);using var scope=app.Services.CreateScope();Assert.Empty(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.ToListAsync());
    }
    [Fact]
    public async Task A_comparison_cannot_create_new_history_after_the_student_deleted_the_unassessed_submission()
    {
        var t=await Setup();using var app=t.App;using var teacher=t.Teacher;
        var selection=await Identify(teacher,t.Run,t.Bytes,t.Weekly);var proof=await Compare(teacher,t.Run,selection);
        using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");
        Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync($"/api/v1/v11/weekly-reports/{t.Weekly}")).StatusCode);
        var response=await teacher.PostAsJsonAsync("/api/v1/v11/word-comparisons",new{selectionToken=selection.SelectionToken,receipts=new[]{proof}});
        Assert.Equal(HttpStatusCode.Conflict,response.StatusCode);
        using var scope=app.Services.CreateScope();Assert.Empty(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.ToListAsync());
    }
    [Fact]
    public void Expiration_and_receipt_purpose_are_enforced()
    {
        var config=new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string,string?>{{"Jwt:Key",new string('k',40)}}).Build();var now=DateTimeOffset.UtcNow;
        var selection=new WordFunctionSelection(new(1,1,0,0,0,[new(1,"A",null,null,"work",true)],[]),[new(1,"Function",[1])],1,1,0,0);
        var ticket=new WordSelectionTicket(Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),Guid.NewGuid(),null,"Word.docx","hash","evidence","a","b","model",WordComparisonProofs.Rule,now,now.AddMinutes(-1),selection);
        Assert.Throws<InvalidDataException>(()=>WordComparisonProofs.Check(ticket,ticket.RunId,ticket.ActorId));
        Assert.Throws<InvalidDataException>(()=>WordComparisonProofs.Read<WordSelectionTicket>(WordComparisonProofs.Sign(ticket,"selection",config),"function",config));
    }
}
