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
public sealed class MilestoneResultsIntegrationTests
{
    private static async Task<Guid> Seed(WeeklyReportsIntegrationTests.TestApp app)
    {
        await app.Seed();using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        var p=await db.Projects.SingleAsync();var m=new Milestone{ProjectId=p.Id,Title="Kết quả",ProposalStatus="CONFIRMED",Status=MilestoneStatus.IN_PROGRESS,PercentComplete=47};
        db.Milestones.Add(m);await db.SaveChangesAsync();return m.Id;
    }
    private static async Task<Guid> Submit(HttpClient client,Guid mid,string summary="Kết quả",Guid? requestId=null)
    {
        var response=await client.PostAsJsonAsync($"/api/v1/v07/milestones/{mid}/submit",new{resultSummary=summary,documentReference="https://example.test/demo",requestId});
        response.EnsureSuccessStatusCode();return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("submissionId").GetGuid();
    }
    [Fact]
    public async Task Submission_is_idempotent_preserves_previous_versions_and_does_not_approve_or_award_progress()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);using var client=await WeeklyReportsIntegrationTests.Login(app,"owner");var rid=Guid.NewGuid();
        var id=await Submit(client,mid,"Bản 1",rid);Assert.Equal(rid,id);Assert.Equal(id,await Submit(client,mid,"Bản 1",rid));
        Assert.Equal(HttpStatusCode.Conflict,(await client.PostAsJsonAsync($"/api/v1/v07/milestones/{mid}/submit",new{resultSummary="Nội dung khác",documentReference="https://example.test/demo",requestId=rid})).StatusCode);
        await Submit(client,mid,"Bản 2");using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
        Assert.Equal(2,await db.MilestoneSubmissions.CountAsync());var m=await db.Milestones.SingleAsync();Assert.Equal(47,m.PercentComplete);Assert.Equal(MilestoneStatus.SUBMITTED,m.Status);Assert.Empty(await db.ProjectEvaluations.ToListAsync());
    }
    [Fact]
    public async Task Stale_submission_review_rejected_and_new_review_is_exactly_linked_and_idempotent()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");using var lecturer=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        var old=await Submit(owner,mid,"Cũ");var current=await Submit(owner,mid,"Mới");var url=$"/api/v1/v07/milestones/{mid}/review";
        Assert.Equal(HttpStatusCode.Conflict,(await lecturer.PostAsJsonAsync(url,new{isApproved=false,feedback="Sửa",submissionId=old})).StatusCode);
        var requestId=Guid.NewGuid();var body=new{isApproved=false,feedback="Bổ sung kiểm thử",submissionId=current,requestId};
        foreach(var _ in new[]{1,2})Assert.Equal(HttpStatusCode.OK,(await lecturer.PostAsJsonAsync(url,body)).StatusCode);
        Assert.Equal(HttpStatusCode.Conflict,(await lecturer.PostAsJsonAsync(url,new{isApproved=true,feedback="Đổi",submissionId=current,requestId})).StatusCode);
        var history=await owner.GetFromJsonAsync<JsonElement>($"/api/v1/v07/milestones/{mid}/history");var rows=history.GetProperty("reviews");Assert.Equal(1,rows.GetArrayLength());Assert.Equal(current,rows[0].GetProperty("submissionId").GetGuid());Assert.Equal("lecturer",rows[0].GetProperty("lecturerName").GetString());
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Equal(47,(await db.Milestones.SingleAsync()).PercentComplete);Assert.Equal(MilestoneStatus.REVISION_REQUIRED,(await db.Milestones.SingleAsync()).Status);
    }
    [Theory]
    [InlineData("owner",true,false)] [InlineData("lecturer",true,true)] [InlineData("admin",true,false)] [InlineData("other",false,false)] [InlineData("wrong",false,false)]
    public async Task Results_scope_and_write_roles_are_enforced(string account,bool reads,bool writes)
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");var sid=await Submit(owner,mid);using var client=await WeeklyReportsIntegrationTests.Login(app,account);
        Assert.Equal(reads?HttpStatusCode.OK:HttpStatusCode.Forbidden,(await client.GetAsync($"/api/v1/v07/milestones/{mid}/history")).StatusCode);
        Assert.Equal(writes?HttpStatusCode.OK:HttpStatusCode.Forbidden,(await client.PostAsJsonAsync($"/api/v1/v07/milestones/{mid}/review",new{isApproved=false,feedback="Sửa",submissionId=sid})).StatusCode);
        if(account!="owner")Assert.Equal(HttpStatusCode.Forbidden,(await client.PostAsJsonAsync($"/api/v1/v07/milestones/{mid}/submit",new{resultSummary="Không có quyền"})).StatusCode);
    }
    [Fact]
    public async Task Approve_keeps_existing_criteria_rule_and_legacy_review_request_targets_latest_real_submission()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);using var owner=await WeeklyReportsIntegrationTests.Login(app,"owner");var sid=await Submit(owner,mid);using var lecturer=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        Guid cid,actor;using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();actor=(await db.Users.SingleAsync(u=>u.Email=="lecturer@weekly.test")).Id;var c=new MilestoneCriterion{MilestoneId=mid,Title="Kiểm thử",AcceptanceCriteria="Đạt",Points=10};cid=c.Id;db.MilestoneCriteria.Add(c);await db.SaveChangesAsync();}
        var url=$"/api/v1/v07/milestones/{mid}/review";Assert.Equal(HttpStatusCode.Conflict,(await lecturer.PostAsJsonAsync(url,new{isApproved=true,feedback="Đạt",submissionId=sid})).StatusCode);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();db.MilestoneCriterionAssessments.Add(new(){CriterionId=cid,ActorUserId=actor,Source="REVIEW",Outcome="full",Note="Đã kiểm tra"});await db.SaveChangesAsync();}
        Assert.Equal(HttpStatusCode.OK,(await lecturer.PostAsJsonAsync(url,new{isApproved=true,feedback="Đạt"})).StatusCode);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var m=await db.Milestones.SingleAsync();Assert.Equal(MilestoneStatus.APPROVED,m.Status);Assert.Equal(100,m.PercentComplete);Assert.Equal(sid,(await db.ProjectEvaluations.SingleAsync()).SubmissionId);Assert.Equal(ProjectStatus.COMPLETED,(await db.Projects.SingleAsync()).Status);}
    }
    [Fact]
    public async Task Review_requires_a_real_submission_and_revision_requires_feedback()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);using var lecturer=await WeeklyReportsIntegrationTests.Login(app,"lecturer");
        Assert.Equal(HttpStatusCode.BadRequest,(await lecturer.PostAsJsonAsync($"/api/v1/v07/milestones/{mid}/review",new{isApproved=false,feedback=" "})).StatusCode);
        using(var scope=app.Services.CreateScope()){var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();(await db.Milestones.SingleAsync()).Status=MilestoneStatus.SUBMITTED;await db.SaveChangesAsync();}
        Assert.Equal(HttpStatusCode.Conflict,(await lecturer.PostAsJsonAsync($"/api/v1/v07/milestones/{mid}/review",new{isApproved=true,feedback="Không có bản nộp"})).StatusCode);
    }
    [Fact]
    public async Task Legacy_history_is_not_guessed_and_current_criterion_evidence_uses_real_actor_and_definition_version()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var p=await db.Projects.SingleAsync();var m=await db.Milestones.SingleAsync();m.Status=MilestoneStatus.APPROVED;m.PercentComplete=100;
            db.ProjectEvaluations.Add(new(){ProjectId=p.Id,MilestoneId=mid,LecturerUserId=p.LecturerUserId,IsApproved=true,Feedback="Dữ liệu cũ",SubmissionId=null});
            var c=new MilestoneCriterion{MilestoneId=mid,Title="ERD",AcceptanceCriteria="Có ERD",Points=10,DefinitionChangedAt=DateTimeOffset.UtcNow.AddMinutes(-1)};db.MilestoneCriteria.Add(c);
            db.MilestoneCriterionAssessments.Add(new(){CriterionId=c.Id,ActorUserId=p.LecturerUserId,Source="REVIEW",Outcome="missing",CreatedAt=DateTimeOffset.UtcNow.AddHours(-1)});
            db.MilestoneCriterionAssessments.Add(new(){CriterionId=c.Id,ActorUserId=p.LecturerUserId,Source="REVIEW",Outcome="full",Note="Đã xem ERD"});await db.SaveChangesAsync();
        }
        using var client=await WeeklyReportsIntegrationTests.Login(app,"owner");var history=await client.GetFromJsonAsync<JsonElement>($"/api/v1/v07/milestones/{mid}/history");Assert.Equal(0,history.GetProperty("submissions").GetArrayLength());Assert.Equal(JsonValueKind.Null,history.GetProperty("reviews")[0].GetProperty("submissionId").ValueKind);
        var proof=history.GetProperty("criterionEvidence")[0];Assert.Equal("full",proof.GetProperty("outcome").GetString());Assert.Equal("lecturer",proof.GetProperty("actorName").GetString());Assert.Equal("Đã xem ERD",proof.GetProperty("note").GetString());
    }
    [Fact]
    public async Task Structured_links_are_validated_but_legacy_plain_references_stay_compatible()
    {
        await using var app=new WeeklyReportsIntegrationTests.TestApp();var mid=await Seed(app);using var client=await WeeklyReportsIntegrationTests.Login(app,"owner");var url=$"/api/v1/v07/milestones/{mid}/submit";
        foreach(var reference in new[]{"links:v1:[]","links:v1:not-json","links:v1:[{\"label\":\"X\",\"url\":\"javascript:alert(1)\"}]","links:v1:[{\"label\":\"X\",\"url\":\"https://user:password@example.test\"}]"})
            Assert.Equal(HttpStatusCode.BadRequest,(await client.PostAsJsonAsync(url,new{resultSummary="Kết quả",documentReference=reference})).StatusCode);
        foreach(var reference in new[]{"Tài liệu ở thư viện khoa","links:v1:[{\"label\":\"Demo\",\"url\":\"https://example.test\"}]"})
            Assert.Equal(HttpStatusCode.OK,(await client.PostAsJsonAsync(url,new{resultSummary="Kết quả",documentReference=reference})).StatusCode);
    }
}
