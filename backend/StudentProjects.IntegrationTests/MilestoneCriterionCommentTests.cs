using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class MilestoneCriterionCommentTests
{
    private static async Task<(Guid Milestone,Guid Criterion)> Seed(WeeklyReportsIntegrationTests.TestApp app)
    {
        await app.Seed(); using var scope=app.Services.CreateScope();
        var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
        var m=new Milestone{ProjectId=project.Id,Title="Backend",ProposalStatus="CONFIRMED",Status=MilestoneStatus.IN_PROGRESS,PercentComplete=35};
        var c=new MilestoneCriterion{MilestoneId=m.Id,Title="API",AcceptanceCriteria="Có API",Points=20};
        db.Milestones.Add(m);db.MilestoneCriteria.Add(c);db.MilestoneCriterionAssessments.Add(new(){CriterionId=c.Id,Source="AI",Outcome="full",Note="original-evidence",EvidenceJson="[]"});await db.SaveChangesAsync();
        return(m.Id,c.Id);
    }
    [Fact]
    public async Task Comment_is_append_only_idempotent_and_never_changes_assessment_or_milestone_progress()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);
        using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var url=$"/api/v1/v07/milestones/{ids.Milestone}/criteria/{ids.Criterion}/comments";var requestId=Guid.NewGuid();
        foreach(var _ in new[]{1,2}) Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync(url,new{requestId,text="  Góp ý\ncho sinh viên  ",isMet=false,score=0})).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(url,new{requestId,text="Đổi nội dung cùng mã"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync(url,new{requestId=Guid.NewGuid(),text="Nhận xét tiếp"})).StatusCode);
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        Assert.Equal(2,await db.MilestoneCriterionComments.CountAsync());Assert.Equal(35,(await db.Milestones.SingleAsync()).PercentComplete);
        Assert.Equal(MilestoneStatus.IN_PROGRESS,(await db.Milestones.SingleAsync()).Status);
        var assessment=await db.MilestoneCriterionAssessments.SingleAsync();Assert.Equal("AI",assessment.Source);Assert.Equal("full",assessment.Outcome);Assert.Equal("original-evidence",assessment.Note);
        Assert.Empty(await db.Notifications.ToListAsync());
        var comment=await db.MilestoneCriterionComments.SingleAsync(c=>c.Id==requestId);Assert.Equal("Góp ý\ncho sinh viên",comment.Text);Assert.Equal("lecturer",comment.ActorName);
    }
    [Theory]
    [InlineData("owner",true)] [InlineData("admin",true)] [InlineData("other",false)] [InlineData("wrong",false)]
    public async Task Comments_share_project_read_scope_and_only_assigned_lecturer_writes(string account,bool canRead)
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);using var client=await WeeklyReportsIntegrationTests.Login(app,account);
        Assert.Equal(canRead?HttpStatusCode.OK:HttpStatusCode.Forbidden,(await client.GetAsync($"/api/v1/v07/milestones/{ids.Milestone}/criterion-comments")).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync($"/api/v1/v07/milestones/{ids.Milestone}/criteria/{ids.Criterion}/comments",new{requestId=Guid.NewGuid(),text="Không có quyền"})).StatusCode);
    }
    [Fact]
    public async Task Reject_invalid_text_wrong_or_deleted_criterion_and_closed_project()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);using var client=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var url=$"/api/v1/v07/milestones/{ids.Milestone}/criteria/{ids.Criterion}/comments";
        foreach(var text in new[]{""," ",new string('a',1001),"bad\u0000text"}) Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(url,new{requestId=Guid.NewGuid(),text})).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(url,new{requestId=Guid.Empty,text="Valid"})).StatusCode);
        Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync(url,new{requestId=Guid.NewGuid(),text=new string('a',1000)})).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync($"/api/v1/v07/milestones/{ids.Milestone}/criteria/{Guid.NewGuid()}/comments",new{requestId=Guid.NewGuid(),text="Wrong"})).StatusCode);
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var criterion=await db.MilestoneCriteria.SingleAsync();criterion.IsDeleted=true;await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.NotFound,(await client.PostAsJsonAsync(url,new{requestId=Guid.NewGuid(),text="Deleted"})).StatusCode);
        criterion.IsDeleted=false;(await db.Projects.SingleAsync()).Status=ProjectStatus.COMPLETED;await db.SaveChangesAsync();
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync(url,new{requestId=Guid.NewGuid(),text="Closed"})).StatusCode);
    }
    [Fact]
    public async Task Student_reads_twenty_latest_comments_and_other_milestones_are_excluded()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var ids=await Seed(app);
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var project=await db.Projects.SingleAsync();
            var m=new Milestone{ProjectId=project.Id,Title="Other"};var c=new MilestoneCriterion{MilestoneId=m.Id,Title="Other",Points=1};db.Milestones.Add(m);db.MilestoneCriteria.Add(c);
            db.MilestoneCriterionComments.Add(new(){CriterionId=c.Id,Text="Do not leak",ActorName="lecturer"});
            for(var i=0;i<25;i++)db.MilestoneCriterionComments.Add(new(){CriterionId=ids.Criterion,Text=$"Comment {i}",ActorName="lecturer",CreatedAt=DateTimeOffset.UtcNow.AddMinutes(i)});
            await db.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"owner");using var data=(await client.GetFromJsonAsync<JsonDocument>($"/api/v1/v07/milestones/{ids.Milestone}/criterion-comments"))!;
        var rows=data.RootElement.GetProperty("items");Assert.Equal(20,rows.GetArrayLength());Assert.Equal("Comment 24",rows[0].GetProperty("text").GetString());Assert.All(rows.EnumerateArray(),row=>Assert.Equal(ids.Criterion,row.GetProperty("criterionId").GetGuid()));
        using var anon=app.CreateClient();Assert.Equal(HttpStatusCode.Unauthorized,(await anon.GetAsync($"/api/v1/v07/milestones/{ids.Milestone}/criterion-comments")).StatusCode);
    }
}
