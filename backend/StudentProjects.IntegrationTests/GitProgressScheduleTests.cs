using System.Net;
using System.Net.Http.Json;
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
public sealed class GitProgressScheduleTests
{
    private sealed class Clock : TimeProvider { public DateTimeOffset Now = DateTimeOffset.Parse("2030-01-01T00:00:00Z"); public override DateTimeOffset GetUtcNow()=>Now; }
    private sealed class GitHub : HttpMessageHandler {
        public string Head = new('c',40); public int Calls; public bool Fail; public List<string> Paths=[];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request,CancellationToken ct) {
            Calls++;Paths.Add(request.RequestUri!.PathAndQuery);
            if(Fail)throw new HttpRequestException("Network failed");
            var body = request.RequestUri.AbsolutePath.EndsWith("/commits/main") ? JsonSerializer.Serialize(new{sha=Head}) : "{\"private\":false,\"default_branch\":\"main\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK){Content=new StringContent(body)});
        }
    }
    private static async Task<(WeeklyReportsIntegrationTests.TestApp App,Clock Clock,GitHub Git,Guid Project,Guid Repo,Guid Source)> Setup()
    {
        var clock=new Clock();var git=new GitHub();
        var app=new WeeklyReportsIntegrationTests.TestApp(services=>{
            services.RemoveAll<TimeProvider>();services.AddSingleton<TimeProvider>(clock);
            services.RemoveAll<GitHubSnapshotClient>();services.AddSingleton(new GitHubSnapshotClient(new HttpClient(git){BaseAddress=new Uri("https://api.github.com/")},new ConfigurationBuilder().Build()));
        });
        await app.Seed();using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
        var repo=new RepositoryLink{ProjectId=project.Id,RepositoryUrl="https://github.com/example/repo",DefaultBranch="old-branch"};db.Repositories.Add(repo);
        var run=new GitProgressRun{ProjectId=project.Id,RepositoryLinkId=repo.Id,RequestedByUserId=project.LecturerUserId,Status="COMPLETED",BaseSha=new string('a',40),HeadSha=new string('b',40),ModelName="earlier-model",CreatedAt=DateTimeOffset.UtcNow.AddDays(-1),CompletedAt=DateTimeOffset.UtcNow.AddDays(-1)};
        db.GitProgressRuns.Add(run);await db.SaveChangesAsync();return(app,clock,git,project.Id,repo.Id,run.Id);
    }
    private static async Task<Guid> Create(HttpClient client,Guid project,Guid repo,string mode,DateTimeOffset? at=null) {
        var response=await client.PostAsJsonAsync($"/api/v1/v11/projects/{project}/git-checks",new{repositoryLinkId=repo,mode,scheduledAt=at,intervalMinutes=15});
        Assert.Equal(HttpStatusCode.Created,response.StatusCode);using var json=(await response.Content.ReadFromJsonAsync<JsonDocument>())!;return json.RootElement.GetProperty("id").GetGuid();
    }
    private static async Task Tick(WeeklyReportsIntegrationTests.TestApp app) {using var scope=app.Services.CreateScope();await scope.ServiceProvider.GetRequiredService<GitProgressScheduleProcessor>().TickAsync(default);}
    private static async Task<GitProgressSchedule> Row(WeeklyReportsIntegrationTests.TestApp app,Guid id) {using var scope=app.Services.CreateScope();return await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().GitProgressSchedules.AsNoTracking().SingleAsync(s=>s.Id==id);}
    [Theory][InlineData("owner",false)][InlineData("other",false)][InlineData("wrong",false)][InlineData("lecturer",true)][InlineData("admin",true)]
    public async Task Create_list_cancel_are_limited_to_assigned_lecturer_and_admin(string name,bool allowed)
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var id=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddHours(1));using var client=await WeeklyReportsIntegrationTests.Login(app,name);
        Assert.Equal(allowed?HttpStatusCode.OK:HttpStatusCode.Forbidden,(await client.GetAsync($"/api/v1/v11/projects/{t.Project}/git-checks")).StatusCode);
        Assert.Equal(allowed?HttpStatusCode.BadRequest:HttpStatusCode.Forbidden,(await client.PostAsJsonAsync($"/api/v1/v11/projects/{t.Project}/git-checks",new{repositoryLinkId=t.Repo,mode="AUTO",intervalMinutes=15})).StatusCode);
        Assert.Equal(allowed?HttpStatusCode.NoContent:HttpStatusCode.Forbidden,(await client.PostAsync($"/api/v1/v11/git-checks/{id}/cancel",null)).StatusCode);
        Assert.Equal(0,t.Git.Calls);
    }
    [Fact]
    public async Task Time_zone_due_restart_and_baseline_are_resolved_at_execution_from_latest_successful_report()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var at=DateTimeOffset.Parse("2030-01-01T08:00:00+07:00");var id=await Create(teacher,t.Project,t.Repo,"ONCE",at);Assert.Equal(TimeSpan.Zero,(await Row(app,id)).ScheduledAt.Offset);
        await Tick(app);Assert.Equal(0,t.Git.Calls);Assert.Equal("PENDING",(await Row(app,id)).Status);
        Guid newerId;
        using(var scope=app.Services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var source=await db.GitProgressRuns.SingleAsync();
            var newer=new GitProgressRun{ProjectId=t.Project,RepositoryLinkId=t.Repo,RequestedByUserId=source.RequestedByUserId,Status="COMPLETED",HeadSha=new string('d',40),BaseSha=source.HeadSha,ModelName="new-model",CreatedAt=DateTimeOffset.UtcNow,CompletedAt=DateTimeOffset.UtcNow};db.GitProgressRuns.Add(newer);newerId=newer.Id;
            // A still newer FAILED run cannot replace the successful baseline.
            db.GitProgressRuns.Add(new GitProgressRun{ProjectId=t.Project,RepositoryLinkId=t.Repo,Status="FAILED",HeadSha=new string('e',40),CreatedAt=DateTimeOffset.UtcNow.AddMinutes(1)});await db.SaveChangesAsync();
        }
        t.Clock.Now=at.ToUniversalTime();await Tick(app);var row=await Row(app,id);Assert.Equal("QUEUED",row.Status);Assert.Equal(newerId,row.SourceRunId);Assert.Equal(new string('d',40),row.BaseSha);Assert.Equal(new string('c',40),row.HeadSha);Assert.Equal("main",row.Branch);Assert.Equal(2,t.Git.Calls);Assert.Contains("/repos/example/repo/commits/main",t.Git.Paths);
        await Tick(app);Assert.Equal(2,t.Git.Calls);using var check=app.Services.CreateScope();var dbCheck=check.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var run=await dbCheck.GitProgressRuns.SingleAsync(r=>r.Id==row.GitProgressRunId);Assert.Equal("PENDING",run.Status);Assert.Equal(row.BaseSha,run.BaseSha);Assert.Equal(row.HeadSha,run.HeadSha);Assert.Contains(await dbCheck.AuditEntries.ToListAsync(),a=>a.Action==MilestoneAssessmentRequests.Automatic&&a.EntityId==run.Id);
        run.Status="COMPLETED";run.CompletedAt=t.Clock.Now;await dbCheck.SaveChangesAsync();await Tick(app);Assert.Equal("COMPLETED",(await Row(app,id)).Status);
    }
    [Fact]
    public async Task Once_with_no_changes_finishes_without_recurrence_or_new_AI_report()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");t.Git.Head=new string('b',40);
        var id=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddMinutes(1));t.Clock.Now=t.Clock.Now.AddMinutes(2);
        await Tick(app);var row=await Row(app,id);Assert.Equal("NO_CHANGES",row.Status);Assert.Null(row.GitProgressRunId);Assert.NotNull(row.FinishedAt);
        t.Clock.Now=t.Clock.Now.AddDays(5);await Tick(app);Assert.Equal(2,t.Git.Calls);using var scope=app.Services.CreateScope();Assert.Single(await scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>().GitProgressRuns.ToListAsync());
    }
    [Fact]
    public async Task Cancel_prevents_due_run_but_an_already_dispatched_report_cannot_be_cancelled_as_a_schedule()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var id=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddMinutes(5));
        Assert.Equal(HttpStatusCode.NoContent,(await teacher.PostAsync($"/api/v1/v11/git-checks/{id}/cancel",null)).StatusCode);
        t.Clock.Now=t.Clock.Now.AddHours(1);await Tick(app);Assert.Equal(0,t.Git.Calls);
        var next=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddMinutes(1));t.Clock.Now=t.Clock.Now.AddMinutes(2);await Tick(app);
        var queued=await Row(app,next);Assert.Equal("QUEUED",queued.Status);Assert.NotNull(queued.GitProgressRunId);
        Assert.Equal(HttpStatusCode.Conflict,(await teacher.PostAsync($"/api/v1/v11/git-checks/{next}/cancel",null)).StatusCode);Assert.Equal("QUEUED",(await Row(app,next)).Status);
    }
    [Fact]
    public async Task Invalid_input_duplicate_cross_repository_and_missing_baseline_are_rejected()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var url=$"/api/v1/v11/projects/{t.Project}/git-checks";
        foreach(var payload in new object[]{new{repositoryLinkId=t.Repo,mode="ONCE",scheduledAt=t.Clock.Now.AddMinutes(-1)},new{repositoryLinkId=t.Repo,mode="ONCE",scheduledAt=t.Clock.Now.AddYears(3)},new{repositoryLinkId=t.Repo,mode="AUTO",intervalMinutes=1},new{repositoryLinkId=t.Repo,mode="WRONG"},new{repositoryLinkId=Guid.NewGuid(),mode="AUTO",intervalMinutes=15}})
            Assert.Equal(HttpStatusCode.BadRequest,(await teacher.PostAsJsonAsync(url,payload)).StatusCode);
        await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddHours(1));Assert.Equal(HttpStatusCode.Conflict,(await teacher.PostAsJsonAsync(url,new{repositoryLinkId=t.Repo,mode="ONCE",scheduledAt=t.Clock.Now.AddHours(2)})).StatusCode);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();db.GitProgressRuns.RemoveRange(db.GitProgressRuns);await db.SaveChangesAsync();}
        Assert.Equal(HttpStatusCode.Conflict,(await teacher.PostAsJsonAsync(url,new{repositoryLinkId=t.Repo,mode="ONCE",scheduledAt=t.Clock.Now.AddHours(1)})).StatusCode);
    }
    [Fact]
    public async Task Upstream_failure_is_terminal_until_teacher_creates_a_new_once_schedule()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");t.Git.Fail=true;
        var id=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddMinutes(1));t.Clock.Now=t.Clock.Now.AddMinutes(2);await Tick(app);
        Assert.Equal("FAILED",(await Row(app,id)).Status);var calls=t.Git.Calls;t.Clock.Now=t.Clock.Now.AddDays(1);await Tick(app);Assert.Equal(calls,t.Git.Calls);
        t.Git.Fail=false;var next=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddMinutes(1));t.Clock.Now=t.Clock.Now.AddMinutes(2);await Tick(app);Assert.Equal("QUEUED",(await Row(app,next)).Status);
    }
    [Fact]
    public async Task Expired_dispatch_lease_recovers_and_permission_is_rechecked_before_network()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var id=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddSeconds(1));t.Clock.Now=t.Clock.Now.AddSeconds(2);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var row=await db.GitProgressSchedules.SingleAsync();row.Status="DISPATCHING";row.LeaseUntil=t.Clock.Now.AddMinutes(5);await db.SaveChangesAsync();}
        await Tick(app);Assert.Equal(0,t.Git.Calls);t.Clock.Now=t.Clock.Now.AddMinutes(6);await Tick(app);Assert.Equal("QUEUED",(await Row(app,id)).Status);Assert.Equal(2,t.Git.Calls);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var row=await db.GitProgressSchedules.SingleAsync();row.Status="PENDING";row.ScheduledAt=t.Clock.Now;var actor=await db.Users.SingleAsync(u=>u.Id==row.RequestedByUserId);actor.IsActive=false;await db.SaveChangesAsync();}
        await Tick(app);var denied=await Row(app,id);Assert.Equal("FAILED",denied.Status);Assert.Equal(2,t.Git.Calls);
    }
    [Fact]
    public async Task Shared_queue_reuses_same_pair_and_retries_failed_run_without_losing_previous_evidence()
    {
        var t=await Setup();using var app=t.App;using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var actor=(await db.Projects.SingleAsync()).LecturerUserId;
        var first=await GitProgressQueue.PrepareAsync(db,t.Project,t.Repo,actor,new string('b',40),new string('c',40),"model",default);await db.SaveChangesAsync();Assert.True(first.Created);
        first.Run.Status="FAILED";first.Run.EvidenceJson="[]";first.Run.ErrorMessage="Earlier error";await db.SaveChangesAsync();
        var retry=await GitProgressQueue.PrepareAsync(db,t.Project,t.Repo,actor,new string('b',40),new string('c',40),"model",default);await db.SaveChangesAsync();Assert.False(retry.Created);Assert.Equal(first.Run.Id,retry.Run.Id);Assert.Equal("PENDING",retry.Run.Status);Assert.Null(retry.Run.ErrorMessage);Assert.Equal("[]",retry.Run.EvidenceJson);
        retry.Run.Status="COMPLETED";await db.SaveChangesAsync();var cached=await GitProgressQueue.PrepareAsync(db,t.Project,t.Repo,actor,new string('b',40),new string('c',40),"model",default);await db.SaveChangesAsync();Assert.False(cached.Created);Assert.Equal("COMPLETED",cached.Run.Status);Assert.Equal(2,await db.GitProgressRuns.CountAsync());
    }
    [Fact]
    public async Task Newer_success_from_another_repository_is_never_used_as_the_project_baseline()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");var id=await Create(teacher,t.Project,t.Repo,"ONCE",t.Clock.Now.AddSeconds(1));t.Clock.Now=t.Clock.Now.AddSeconds(2);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var repo=new RepositoryLink{ProjectId=t.Project,RepositoryUrl="https://github.com/example/other"};db.Repositories.Add(repo);db.GitProgressRuns.Add(new GitProgressRun{ProjectId=t.Project,RepositoryLinkId=repo.Id,Status="COMPLETED",HeadSha=new string('f',40),CreatedAt=DateTimeOffset.UtcNow.AddDays(1)});await db.SaveChangesAsync();}
        await Tick(app);Assert.Equal(t.Source,(await Row(app,id)).SourceRunId);Assert.Equal(new string('b',40),(await Row(app,id)).BaseSha);
    }

    [Fact]
    public async Task Legacy_automatic_schedules_are_retired_and_never_dispatched_or_listed()
    {
        var t=await Setup();using var app=t.App;using var teacher=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        Guid queuedRun;
        using(var scope=app.Services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var actor=(await db.Projects.SingleAsync()).LecturerUserId;
            var run=new GitProgressRun{ProjectId=t.Project,RepositoryLinkId=t.Repo,RequestedByUserId=actor,Status="PENDING"};db.GitProgressRuns.Add(run);queuedRun=run.Id;
            foreach(var status in new[]{"PENDING","DISPATCHING","QUEUED"})db.GitProgressSchedules.Add(new GitProgressSchedule{ProjectId=t.Project,RepositoryLinkId=t.Repo,RequestedByUserId=actor,Mode="AUTO",IntervalMinutes=15,ScheduledAt=t.Clock.Now.AddDays(-1),Status=status,GitProgressRunId=status=="QUEUED"?run.Id:null});
            await db.SaveChangesAsync();
        }
        Assert.Equal(HttpStatusCode.BadRequest,(await teacher.PostAsJsonAsync($"/api/v1/v11/projects/{t.Project}/git-checks",new{repositoryLinkId=t.Repo,mode="AUTO",intervalMinutes=15})).StatusCode);
        await Tick(app);Assert.Equal(0,t.Git.Calls);
        using var list=JsonDocument.Parse(await teacher.GetStringAsync($"/api/v1/v11/projects/{t.Project}/git-checks"));Assert.Equal(0,list.RootElement.GetProperty("total").GetInt32());
        using var check=app.Services.CreateScope();var dbCheck=check.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.All(await dbCheck.GitProgressSchedules.ToListAsync(),row=>Assert.Equal("CANCELLED",row.Status));Assert.Equal("PENDING",(await dbCheck.GitProgressRuns.SingleAsync(r=>r.Id==queuedRun)).Status);
    }

}
