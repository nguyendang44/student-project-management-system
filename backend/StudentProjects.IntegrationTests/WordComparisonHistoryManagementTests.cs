using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class WordComparisonHistoryManagementTests
{
    private static async Task<(Guid Project,Guid Report,Guid[] Histories)> Seed(WeeklyReportsIntegrationTests.TestApp app)
    {
        await app.Seed();using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
        var run=new GitProgressRun{ProjectId=project.Id,Status="COMPLETED"};db.GitProgressRuns.Add(run);await db.SaveChangesAsync();
        var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
        var report=new WeeklyReport{ProjectId=project.Id,StudentUserId=project.StudentUserId,GitProgressRunId=run.Id,Title="Báo cáo tuần gốc",FileName="Goc.docx",FileContent=[1,2,3],FileSize=3};weekly.Reports.Add(report);
        var selection=new WordFunctionSelection(new(10,1,0,0,0,[new(1,"Nội dung Word","Chức năng","Đoạn 1","work",true)],[]),[new(1,"Chức năng",[1])],1,1,0,0);
        var ids=new List<Guid>();
        foreach(var (status,index) in new[]{"missing","partial","full"}.Select((s,i)=>(s,i))) {
            var result=GitProgressWordComparison.Score([new(1,"Chức năng",status,[],AssessmentMode:"whole-function")]);
            var row=new WordComparisonHistory{Id=Guid.NewGuid(),ProjectId=project.Id,WeeklyReportId=report.Id,GitProgressRunId=run.Id,ActorUserId=project.LecturerUserId,ActorName="lecturer",FileName=report.FileName,FileHash="original-hash",ModelName="test-model",RuleVersion=WordComparisonProofs.Rule,BaseSha="base",HeadSha="head",CreatedAt=DateTimeOffset.UtcNow.AddMinutes(-10),CompletedAt=DateTimeOffset.UtcNow.AddMinutes(index-5),Score=result.Score,Full=result.Full,Partial=result.Partial,Missing=result.Missing,SelectionJson=JsonSerializer.Serialize(selection,WordComparisonProofs.Json),ResultJson=JsonSerializer.Serialize(result,WordComparisonProofs.Json)};
            weekly.Comparisons.Add(row);ids.Add(row.Id);
        }
        await weekly.SaveChangesAsync();return(project.Id,report.Id,ids.ToArray());
    }
    [Theory][InlineData("lecturer")][InlineData("admin")]
    public async Task Manager_can_rename_and_delete_but_snapshot_and_word_are_preserved_by_rename(string login)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var t=await Seed(app);using var client=await WeeklyReportsIntegrationTests.Login(app,login);var id=t.Histories[2];
        WordComparisonHistory before;using(var scope=app.Services.CreateScope())before=await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.AsNoTracking().SingleAsync(c=>c.Id==id);
        Assert.Equal(HttpStatusCode.OK,(await client.PatchAsJsonAsync($"/api/v1/v11/word-comparisons/{id}",new{title="  Tuần 3 – lần cuối  "})).StatusCode);
        using var fresh=await WeeklyReportsIntegrationTests.Login(app,login);
        using var detail=JsonDocument.Parse(await fresh.GetStringAsync($"/api/v1/v11/word-comparisons/{id}"));Assert.Equal("Tuần 3 – lần cuối",detail.RootElement.GetProperty("title").GetString());
        using var list=JsonDocument.Parse(await fresh.GetStringAsync($"/api/v1/v11/projects/{t.Project}/word-comparisons"));var item=list.RootElement.GetProperty("items")[0];Assert.Equal("Tuần 3 – lần cuối",item.GetProperty("title").GetString());Assert.True(item.GetProperty("canRename").GetBoolean());Assert.True(item.GetProperty("canDelete").GetBoolean());
        using var check=app.Services.CreateScope();var weekly=check.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();var after=await weekly.Comparisons.SingleAsync(c=>c.Id==id);
        var beforeJson=JsonSerializer.Serialize(before);after.Title="";Assert.Equal(beforeJson,JsonSerializer.Serialize(after));
        Assert.Equal("Báo cáo tuần gốc",(await weekly.Reports.SingleAsync()).Title);Assert.Equal(new byte[]{1,2,3},await(await client.GetAsync($"/api/v1/v11/weekly-reports/{t.Report}/file")).Content.ReadAsByteArrayAsync());
        Assert.Equal(HttpStatusCode.NoContent,(await client.DeleteAsync($"/api/v1/v11/word-comparisons/{id}")).StatusCode);Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"/api/v1/v11/word-comparisons/{id}")).StatusCode);
    }
    [Theory][InlineData("owner")][InlineData("other")][InlineData("wrong")]
    public async Task Student_or_unassigned_lecturer_cannot_rename_or_delete_by_direct_API(string login)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var t=await Seed(app);using var client=await WeeklyReportsIntegrationTests.Login(app,login);var url=$"/api/v1/v11/word-comparisons/{t.Histories[2]}";
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PatchAsJsonAsync(url,new{title="Forbidden"})).StatusCode);Assert.Equal(HttpStatusCode.Forbidden,(await client.DeleteAsync(url)).StatusCode);
        using var scope=app.Services.CreateScope();var rows=await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.ToListAsync();Assert.Equal(3,rows.Count);Assert.All(rows,row=>Assert.Equal("",row.Title));
        if(login=="owner") {using var list=JsonDocument.Parse(await client.GetStringAsync($"/api/v1/v11/projects/{t.Project}/word-comparisons"));Assert.All(list.RootElement.GetProperty("items").EnumerateArray(),item=>{Assert.False(item.GetProperty("canRename").GetBoolean());Assert.False(item.GetProperty("canDelete").GetBoolean());});}
    }
    [Fact]
    public async Task Title_validation_and_200_character_boundary()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var t=await Seed(app);using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var url=$"/api/v1/v11/word-comparisons/{t.Histories[2]}";
        foreach(var title in new string?[]{null,"","  ",new('x',201),"Name\nline","Name\u007f"})Assert.Equal(HttpStatusCode.BadRequest,(await teacher.PatchAsJsonAsync(url,new{title})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await teacher.PatchAsJsonAsync(url,new{title=new string('x',200)})).StatusCode);
    }
    [Fact]
    public async Task Delete_latest_falls_back_to_previous_score_then_no_score_while_retaining_word_and_git()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var t=await Seed(app);using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var url=$"/api/v1/v11/word-comparisons/{t.Histories[2]}";
        Assert.Equal(HttpStatusCode.NoContent,(await teacher.DeleteAsync(url)).StatusCode);Assert.Equal(HttpStatusCode.NotFound,(await teacher.DeleteAsync(url)).StatusCode);
        using var list=JsonDocument.Parse(await teacher.GetStringAsync($"/api/v1/v11/projects/{t.Project}/weekly-reports"));var report=list.RootElement.GetProperty("items")[0];Assert.Equal(t.Histories[1],report.GetProperty("lastComparisonId").GetGuid());Assert.Equal(50m,report.GetProperty("lastComparisonScore").GetDecimal());
        using var check=app.Services.CreateScope();var weekly=check.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();Assert.Equal(2,await weekly.Comparisons.CountAsync());Assert.Single(await weekly.Reports.ToListAsync());Assert.Single(await check.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().GitProgressRuns.ToListAsync());
        foreach(var id in t.Histories.Take(2))Assert.Equal(HttpStatusCode.NoContent,(await teacher.DeleteAsync($"/api/v1/v11/word-comparisons/{id}")).StatusCode);
        using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");using var empty=JsonDocument.Parse(await owner.GetStringAsync($"/api/v1/v11/projects/{t.Project}/weekly-reports"));var original=empty.RootElement.GetProperty("items")[0];Assert.Equal(JsonValueKind.Null,original.GetProperty("lastComparisonScore").ValueKind);Assert.True(original.GetProperty("canDelete").GetBoolean());Assert.Equal(new byte[]{1,2,3},await(await owner.GetAsync($"/api/v1/v11/weekly-reports/{t.Report}/file")).Content.ReadAsByteArrayAsync());
    }
    [Fact]
    public async Task Detached_history_and_missing_or_anonymous_requests()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();var t=await Seed(app);using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");using var anon=app.CreateClient();var url=$"/api/v1/v11/word-comparisons/{t.Histories[0]}";
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.DeleteAsync(url)).StatusCode);Assert.Equal(HttpStatusCode.Unauthorized,(await anon.PatchAsJsonAsync(url,new{title="Name"})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await teacher.PatchAsJsonAsync($"/api/v1/v11/word-comparisons/{Guid.NewGuid()}",new{title="Name"})).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent,(await teacher.DeleteAsync($"/api/v1/v11/weekly-reports/{t.Report}")).StatusCode);Assert.Equal(HttpStatusCode.OK,(await teacher.PatchAsJsonAsync(url,new{title="Lưu trữ cũ"})).StatusCode);Assert.Equal(HttpStatusCode.NoContent,(await teacher.DeleteAsync(url)).StatusCode);
    }
}
