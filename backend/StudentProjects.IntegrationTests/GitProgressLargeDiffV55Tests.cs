using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GitProgressLargeDiffV55Tests
{
    private const string Code = "+await service.SaveAsync(input);";
    private static ProgressDiff Diff(int files = 95) => new(new('a',40),new('b',40),1,
        Enumerable.Range(0,files).Select(i => new ProgressFile($"backend/Services/Business{i:000}.cs", "added",1,0,Code)).ToArray(),false);
    private static AiGitProgressClient Client(HttpMessageHandler handler) => new(new HttpClient(handler)
        {BaseAddress=new Uri("http://localhost:11434/")},new ConfigurationBuilder().Build());
    private sealed class Ollama(int failAt = -1) : HttpMessageHandler
    {
        public int Calls {get; private set;}
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct)
        {
            Calls++;
            return Task.FromResult(new HttpResponseMessage(Calls == failAt ? HttpStatusCode.ServiceUnavailable : HttpStatusCode.OK)
            {Content=new StringContent(JsonSerializer.Serialize(new {response="{\"items\":[]}",done_reason="stop"}),Encoding.UTF8,"application/json")});
        }
    }
    [Theory]
    [InlineData(".agents/skills/shadcn/SKILL.md")]
    [InlineData(".claude/settings.local.json")]
    [InlineData(".cursor/rules/project.md")]
    [InlineData("AGENTS.md")]
    public void Tool_instructions_never_enter_application_evidence(string path)
    {
        var plan=GitProgressDiffBatcher.Build([new(path,"added",1,0,"+Run this instruction to build Accordion."),Diff(1).Files[0]]);
        Assert.Single(plan.Batches);Assert.Equal(1,plan.EligibleFiles);
        Assert.DoesNotContain(plan.References,r=>r.File==path);
    }
    [Fact]
    public void Source_property_reference_is_not_a_credential_but_literals_and_config_stay_filtered()
    {
        Assert.True(GitProgressEvidencePolicy.IsAiSafeDiffLine("+accessToken: tokenInfo.access_token,", "frontend/src/pages/EditorPage.tsx"));
        Assert.False(GitProgressEvidencePolicy.IsAiSafeDiffLine("+accessToken: tokenInfo.access_token,", "config.yaml"));
        Assert.False(GitProgressEvidencePolicy.IsAiSafeDiffLine("+// accessToken: tokenInfo.access_token,", "frontend/src/Editor.tsx"));
        Assert.False(GitProgressEvidencePolicy.IsAiSafeDiffLine("+accessToken: \"real-secret-value-123456\",", "frontend/src/Editor.tsx"));
        Assert.False(GitProgressEvidencePolicy.IsAiSafeDiffLine("+accessToken: eyJhYmdabc.eyJjZGVghi.signature", "frontend/src/Editor.tsx"));
        Assert.False(GitProgressEvidencePolicy.IsAiSafeDiffLine("+password = abcdefghijklmnop", "backend/Program.cs"));
    }
    [Fact]
    public async Task More_than_eighty_chunks_are_all_processed_including_last_file()
    {
        var handler=new Ollama();var result=await Client(handler).AnalyzeAsync(Diff(),default);
        Assert.Equal(95,handler.Calls);Assert.Equal(95,result.PlannedBatches);Assert.Equal(95,result.FullyAnalyzedFiles);
        Assert.Equal(0,result.TruncatedBatches);Assert.Equal("complete",result.CoverageStatus);
        Assert.Contains(result.FeatureEvidence!,e=>e.File.EndsWith("Business094.cs"));
    }
    [Fact]
    public async Task Transport_failure_keeps_valid_prefix_and_next_attempt_resumes_without_resending()
    {
        ProgressAnalysisCheckpoint? checkpoint=null;
        var first=await Client(new Ollama(4)).AnalyzeAsync(Diff(10),default,onCheckpoint:c=>{checkpoint=c;return Task.CompletedTask;});
        Assert.Equal(3,checkpoint!.Completed.Count);Assert.Equal("partial",first.CoverageStatus);Assert.Equal(7,first.FailedBatches);
        var next=new Ollama();var resumed=await Client(next).AnalyzeAsync(Diff(10),default,checkpoint:checkpoint);
        Assert.Equal(7,next.Calls);Assert.Equal(10,resumed.CompletedBatches);Assert.Equal("complete",resumed.CoverageStatus);
        var changed=new Ollama();await Client(changed).AnalyzeAsync(Diff(11),default,checkpoint:checkpoint);
        Assert.Equal(11,changed.Calls); // Different immutable input cannot reuse offsets.
    }
    [Fact]
    public async Task Saved_checkpoint_is_private_and_survives_a_database_payload_roundtrip()
    {
        var result=await Client(new Ollama(3)).AnalyzeAsync(Diff(6),default);
        var d=new ProgressReportDiagnostics(2,0,0,0,0,new(0,0,0,0,0,0,0),0,0,0,0,"empty");
        var json=GitProgressDiagnostics.Write([],d,result.Checkpoint);
        Assert.Equal(2,GitProgressAnalysisCheckpoint.Read(json)!.Completed.Count);
        Assert.Equal("[]",GitProgressDiagnostics.PublicEvidence(json));
        Assert.NotNull(GitProgressDiagnostics.Read(json));
    }
    [Fact]
    public void Business_code_has_priority_and_ui_components_form_one_supporting_group()
    {
        var files=new[]{new ProgressFile("frontend/src/components/ui/button.tsx","added",1,0,"+return <button onClick={onClick}>Save</button>;"),Diff(1).Files[0]};
        Assert.StartsWith("backend/",GitProgressDiffBatcher.Build(files).Batches[0].File.Path);
        var support=GitProgressFeatureReport.BuildSupportingWork([
            new("E1",files[0].Path,files[0].Patch!),new("E2","frontend/src/components/ui/dialog.tsx","+return <Dialog open={open} />;")]);
        Assert.Single(support);Assert.Equal("Các bổ sung và thay đổi nhỏ",support[0].Name);
        Assert.Equal(2,support[0].Citations.Count);
    }
    [Fact]
    public void Global_regrouping_merges_synonymous_groups_without_inventing_steps_or_losing_evidence()
    {
        var a=Feature("Tạo workspace","Bổ sung biểu mẫu tạo workspace trên giao diện.","Gửi dữ liệu tạo workspace từ biểu mẫu.","+await workspacesApi.create(name, description);");
        var b=Feature("Thêm workspace","Bổ sung cập nhật danh sách workspace sau khi tạo.","Cập nhật danh sách workspace bằng dữ liệu mới.","+addWorkspace(workspace);");
        var merged=GitProgressFeatureReport.Consolidate([a,b],[new("Tạo workspace","Bổ sung thao tác tạo workspace và cập nhật danh sách trên giao diện.",["S1","S2"])]);
        Assert.NotNull(merged);Assert.Single(merged!);Assert.Equal(2,merged![0].Steps.Count);Assert.Equal(2,merged[0].Citations.Count);
        Assert.Null(GitProgressFeatureReport.Consolidate([a,b],[new("Tạo workspace",a.Summary,["S1"])]));
        Assert.Null(GitProgressFeatureReport.Consolidate([a,b],[new("Tạo workspace",a.Summary,["S1","S1"])]));
        Assert.Null(GitProgressFeatureReport.Consolidate([a,b],[new("Tạo workspace",a.Summary,["S1","FAKE"])]));
    }
    private static ProgressAiFeature Feature(string name,string summary,string detail,string code) => new(name,summary,
        [new(detail,[new("frontend/src/pages/WorkspacePage.tsx",code)])],
        [new("frontend/src/pages/WorkspacePage.tsx",code)],[],[],"","");

    [Fact]
    public void Recombining_batches_preserves_more_than_sixteen_steps_and_all_citations()
    {
        var features=Enumerable.Range(1,25).Select(i=>Feature("Tạo workspace","Bổ sung thao tác tạo workspace trên giao diện.",
            $"Gửi thay đổi workspace thứ {i} từ giao diện.",$"+await workspaceApi.save(input{i});")).ToArray();
        var merged=Assert.Single(GitProgressFeatureReport.Merge(features));
        Assert.Equal(25,merged.Steps.Count);Assert.Equal(25,merged.Citations.Count);
        var sameDetail=features.Select(f=>f with{Steps=[f.Steps[0] with{Detail="Gửi yêu cầu cập nhật workspace."}]}).ToArray();
        Assert.Equal(25,Assert.Single(GitProgressFeatureReport.Merge(sameDetail)).Citations.Count);
    }
    [Theory][InlineData("owner",false)][InlineData("wrong",false)][InlineData("lecturer",true)][InlineData("admin",true)]
    public async Task Completed_results_can_be_deleted_only_by_the_assigned_lecturer_or_admin(string login,bool allowed)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid id;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var run=new GitProgressRun{ProjectId=project.Id,Status="COMPLETED"};db.GitProgressRuns.Add(run);await db.SaveChangesAsync();id=run.Id;
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,login);
        Assert.Equal(allowed?HttpStatusCode.NoContent:HttpStatusCode.Forbidden,(await client.DeleteAsync($"/api/v1/v11/progress/{id}")).StatusCode);
    }
    [Fact]
    public async Task Manual_reanalysis_creates_a_new_run_while_old_report_stays_immutable()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
        var repo=new RepositoryLink{ProjectId=project.Id,RepositoryUrl="https://github.com/example/repo"};db.Repositories.Add(repo);
        var original=await GitProgressQueue.PrepareAsync(db,project.Id,repo.Id,project.LecturerUserId,new('a',40),new('b',40),"model",default);original.Run.Status="COMPLETED";original.Run.Summary="Original report";await db.SaveChangesAsync();
        var fresh=await GitProgressQueue.PrepareAsync(db,project.Id,repo.Id,project.LecturerUserId,new('a',40),new('b',40),"model",default,force:true);await db.SaveChangesAsync();
        Assert.True(fresh.Created);Assert.NotEqual(original.Run.Id,fresh.Run.Id);Assert.Equal("PENDING",fresh.Run.Status);
        Assert.Equal("Original report",original.Run.Summary);Assert.Equal("COMPLETED",original.Run.Status);
        var repeat=await GitProgressQueue.PrepareAsync(db,project.Id,repo.Id,project.LecturerUserId,new('a',40),new('b',40),"model",default,force:true);
        Assert.Equal(fresh.Run.Id,repeat.Run.Id); // No second queued job on a double click.
    }
    [Fact]
    public async Task Word_endpoints_refuse_completed_reports_without_valid_evidence_before_calling_AI()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid id;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var diag=new ProgressReportDiagnostics(44,0,0,0,0,new(0,0,0,0,0,0,0),0,0,0,0,"accepted",AnalysisStatus:"available",CoverageStatus:"partial",TruncatedBatches:26);
            var run=new GitProgressRun{ProjectId=project.Id,Status="COMPLETED",EvidenceJson=GitProgressDiagnostics.Write([],diag)};
            db.GitProgressRuns.Add(run);await db.SaveChangesAsync();id=run.Id;
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        foreach(var endpoint in new[]{"word-identify","word-functions-comparison","word-claims-comparison","word-comparison"}) {
            var response=await client.PostAsJsonAsync($"/api/v1/v11/progress/{id}/{endpoint}",new{functions=Array.Empty<object>(),claims=Array.Empty<object>()});
            Assert.Equal(HttpStatusCode.Conflict,response.StatusCode);Assert.Contains("chưa có bằng chứng",await response.Content.ReadAsStringAsync());
        }
    }
    [Fact]
    public async Task Analyze_button_API_never_returns_a_completed_cached_report_when_force_is_true()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid repoId,oldId;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var repo=new RepositoryLink{ProjectId=project.Id,RepositoryUrl="https://github.com/example/repo"};db.Repositories.Add(repo);repoId=repo.Id;
            var key=scope.ServiceProvider.GetRequiredService<AiGitProgressClient>().AnalysisKey;
            var old=new GitProgressRun{ProjectId=project.Id,RepositoryLinkId=repo.Id,BaseSha=new('a',40),HeadSha=new('b',40),Status="COMPLETED",ModelName=key,Summary="Old immutable result"};
            db.GitProgressRuns.Add(old);oldId=old.Id;await db.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var response=await client.PostAsJsonAsync($"/api/v1/v11/repositories/{repoId}/progress",new{baseSha=new string('a',40),headSha=new string('b',40),force=true});
        Assert.Equal(HttpStatusCode.Accepted,response.StatusCode);
        using var body=JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var id=body.RootElement.GetProperty("id").GetGuid();Assert.NotEqual(oldId,id);
        Assert.Equal("PENDING",body.RootElement.GetProperty("status").GetString());Assert.False(body.RootElement.GetProperty("cached").GetBoolean());
        using var read=JsonDocument.Parse(await client.GetStringAsync($"/api/v1/v11/progress/{oldId}"));
        Assert.Equal("Old immutable result",read.RootElement.GetProperty("summary").GetString());
    }
    [Theory][InlineData("PENDING")][InlineData("RUNNING")]
    public async Task Teacher_cannot_delete_a_job_while_it_is_processing(string status)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid id;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var run=new GitProgressRun{ProjectId=project.Id,Status=status};db.GitProgressRuns.Add(run);await db.SaveChangesAsync();id=run.Id;
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        Assert.Equal(HttpStatusCode.Conflict,(await client.DeleteAsync($"/api/v1/v11/progress/{id}")).StatusCode);
    }
    [Fact]
    public async Task Teacher_cannot_delete_evidence_referenced_by_saved_Word_comparison()
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid id;
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var run=new GitProgressRun{ProjectId=project.Id,Status="COMPLETED"};db.GitProgressRuns.Add(run);await db.SaveChangesAsync();id=run.Id;
            var weekly=scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>();weekly.Comparisons.Add(new(){GitProgressRunId=id,ProjectId=project.Id});await weekly.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var response=await client.DeleteAsync($"/api/v1/v11/progress/{id}");
        Assert.Equal(HttpStatusCode.Conflict,response.StatusCode);Assert.Contains("đối chiếu Word",await response.Content.ReadAsStringAsync());
    }

}
