using System.Net;
using System.Net.Http.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class GitProgressRoleAccessTests
{
    [Theory][InlineData("owner",false)][InlineData("other",false)][InlineData("wrong",false)][InlineData("lecturer",true)][InlineData("admin",true)]
    public async Task Only_assigned_lecturer_or_admin_can_start_and_open_commit_analysis(string login,bool allowed)
    {
        using var app=new WeeklyReportsIntegrationTests.TestApp();await app.Seed();Guid repoId,runId;
        using(var scope=app.Services.CreateScope()) {
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var repo=new RepositoryLink{ProjectId=project.Id,RepositoryUrl="https://github.com/example/repo",DefaultBranch="main"};
            db.Repositories.Add(repo);var run=new GitProgressRun{ProjectId=project.Id,RepositoryLinkId=repo.Id,Status="FAILED",BaseSha=new string('c',40),HeadSha=new string('d',40)};db.GitProgressRuns.Add(run);await db.SaveChangesAsync();repoId=repo.Id;runId=run.Id;
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,login);
        Assert.Equal(allowed?HttpStatusCode.Accepted:HttpStatusCode.Forbidden,(await client.PostAsJsonAsync($"/api/v1/v11/repositories/{repoId}/progress",new{baseSha=new string('a',40),headSha=new string('b',40)})).StatusCode);
        Assert.Equal(allowed?HttpStatusCode.OK:HttpStatusCode.Forbidden,(await client.GetAsync($"/api/v1/v11/progress/{runId}")).StatusCode);
        Assert.Equal(allowed?HttpStatusCode.NoContent:HttpStatusCode.Forbidden,(await client.DeleteAsync($"/api/v1/v11/progress/{runId}")).StatusCode);
        // Student submission forms can still list report metadata for attaching a reference.
        if(login=="owner")Assert.Equal(HttpStatusCode.OK,(await client.GetAsync($"/api/v1/v11/repositories/{repoId}/progress")).StatusCode);
    }
}
