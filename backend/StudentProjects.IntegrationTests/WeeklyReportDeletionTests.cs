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
public sealed class WeeklyReportDeletionTests
{
    private static async Task<(Guid Project,Guid Report,Guid? History)> SeedReport(WeeklyReportsIntegrationTests.TestApp app,bool assessed=false,bool gitReference=false)
    {
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var project=await db.Projects.SingleAsync();Guid? runId=null;
        if(gitReference) {var run=new GitProgressRun{ProjectId=project.Id,Status="COMPLETED"};db.GitProgressRuns.Add(run);await db.SaveChangesAsync();runId=run.Id;}
        var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();
        var row=new WeeklyReport{ProjectId=project.Id,StudentUserId=project.StudentUserId,GitProgressRunId=runId,Title="Báo cáo nộp thừa",FileName="Bao-cao.docx",FileContent=[1,2,3],FileSize=3};weekly.Reports.Add(row);
        Guid? historyId=null;
        if(assessed) {
            var selection=new WordFunctionSelection(new(10,1,0,0,0,[new(1,"Mô tả công việc","Chức năng","Đoạn 1","work",true)],[]),[new(1,"Chức năng",[1])],1,1,0,0);
            var result=GitProgressWordComparison.Score([new(1,"Chức năng","missing",[],Reason:"Chưa có căn cứ",CoveragePercent:0,AssessmentMode:"whole-function")]);
            var history=new WordComparisonHistory{Id=Guid.NewGuid(),ProjectId=project.Id,WeeklyReportId=row.Id,ActorUserId=project.LecturerUserId,
                ActorName="lecturer",FileName=row.FileName,FileHash="hash",RuleVersion=WordComparisonProofs.Rule,CreatedAt=DateTimeOffset.UtcNow,CompletedAt=DateTimeOffset.UtcNow,
                Score=0,Missing=1,SelectionJson=JsonSerializer.Serialize(selection,WordComparisonProofs.Json),ResultJson=JsonSerializer.Serialize(result,WordComparisonProofs.Json)};
            weekly.Comparisons.Add(history);historyId=history.Id;
        }
        await weekly.SaveChangesAsync();return(project.Id,row.Id,historyId);
    }
    [Fact]
    public async Task Owner_can_delete_unassessed_word_even_when_it_references_a_completed_git_report()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();var row=await SeedReport(app,gitReference:true);using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");
        using var list=JsonDocument.Parse(await owner.GetStringAsync($"/api/v1/v11/projects/{row.Project}/weekly-reports"));
        Assert.True(list.RootElement.GetProperty("items")[0].GetProperty("canDelete").GetBoolean());Assert.False(list.RootElement.GetProperty("items")[0].GetProperty("hasComparison").GetBoolean());
        Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await owner.GetAsync($"/api/v1/v11/weekly-reports/{row.Report}/file")).StatusCode);
        using var fresh=JsonDocument.Parse(await owner.GetStringAsync($"/api/v1/v11/projects/{row.Project}/weekly-reports"));Assert.Equal(0,fresh.RootElement.GetProperty("total").GetInt32());
    }
    [Fact]
    public async Task Owner_cannot_delete_assessed_word_even_if_score_is_zero_and_the_UI_is_bypassed()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();var row=await SeedReport(app,assessed:true);using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");
        using var list=JsonDocument.Parse(await owner.GetStringAsync($"/api/v1/v11/projects/{row.Project}/weekly-reports"));
        Assert.False(list.RootElement.GetProperty("items")[0].GetProperty("canDelete").GetBoolean());Assert.True(list.RootElement.GetProperty("items")[0].GetProperty("hasComparison").GetBoolean());
        Assert.Equal(HttpStatusCode.Conflict,(await owner.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await owner.GetAsync($"/api/v1/v11/weekly-reports/{row.Report}/file")).StatusCode);
        using var scope=app.Services.CreateScope();var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();Assert.Single(await weekly.Reports.ToListAsync());Assert.Equal(row.Report,(await weekly.Comparisons.SingleAsync()).WeeklyReportId);
    }
    [Theory]
    [InlineData("lecturer")][InlineData("admin")]
    public async Task Assigned_lecturer_or_admin_can_remove_an_assessed_file_without_deleting_or_rewriting_history(string login)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();var row=await SeedReport(app,assessed:true);using var client=await WeeklyReportsIntegrationTests.Login(app,login);
        string before;using(var scope=app.Services.CreateScope())before=(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Comparisons.SingleAsync()).ResultJson;
        Assert.Equal(HttpStatusCode.NoContent,(await client.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);
        using var check=app.Services.CreateScope();var weekly=check.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();Assert.Empty(await weekly.Reports.ToListAsync());var history=await weekly.Comparisons.SingleAsync();
        Assert.Null(history.WeeklyReportId);Assert.Equal(before,history.ResultJson);Assert.Equal("lecturer",history.ActorName);Assert.Equal("hash",history.FileHash);Assert.Equal(0m,history.Score);
        Assert.Equal(HttpStatusCode.OK,(await client.GetAsync($"/api/v1/v11/word-comparisons/{row.History}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await client.GetAsync($"/api/v1/v11/weekly-reports/{row.Report}/file")).StatusCode);
    }
    [Theory]
    [InlineData("other")][InlineData("wrong")]
    public async Task Another_student_or_unassigned_lecturer_cannot_delete_a_file(string login)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();var row=await SeedReport(app);using var client=await WeeklyReportsIntegrationTests.Login(app,login);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);
        using var scope=app.Services.CreateScope();Assert.Single(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Reports.ToListAsync());
    }
    [Fact]
    public async Task Anonymous_cannot_delete_and_a_second_delete_returns_not_found()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();var row=await SeedReport(app);using var anon=app.CreateClient();
        Assert.Equal(HttpStatusCode.Unauthorized,(await anon.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);
        using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");Assert.Equal(HttpStatusCode.NoContent,(await owner.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);Assert.Equal(HttpStatusCode.NotFound,(await owner.DeleteAsync($"/api/v1/v11/weekly-reports/{row.Report}")).StatusCode);
    }
}
