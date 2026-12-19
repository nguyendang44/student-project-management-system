using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;
namespace StudentProjects.IntegrationTests;
public sealed class AdminWorkspaceIntegrationTests
{
    private sealed class Clock:TimeProvider { public override DateTimeOffset GetUtcNow()=>DateTimeOffset.Parse("2026-12-08T08:00:00Z"); }
    private static WeeklyReportsIntegrationTests.TestApp App()=>new(services=>services.AddSingleton<TimeProvider>(new Clock()));
    [Theory]
    [InlineData("owner")] [InlineData("other")] [InlineData("lecturer")] [InlineData("wrong")]
    public async Task Admin_workspace_endpoints_reject_other_roles(string account)
    {
        await using var app=App();await app.Seed();using var client=await WeeklyReportsIntegrationTests.Login(app,account);
        foreach(var path in new[]{"admin-dashboard","proposal-archive"})Assert.Equal(HttpStatusCode.Forbidden,(await client.GetAsync("/api/v1/v08/"+path)).StatusCode);
    }
    [Fact]
    public async Task Anonymous_is_rejected_and_archive_has_no_write_routes()
    {
        await using var app=App();await app.Seed();using var anonymous=app.CreateClient();
        foreach(var path in new[]{"admin-dashboard","proposal-archive"})Assert.Equal(HttpStatusCode.Unauthorized,(await anonymous.GetAsync("/api/v1/v08/"+path)).StatusCode);
        using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");Assert.Equal(HttpStatusCode.MethodNotAllowed,(await admin.PostAsJsonAsync("/api/v1/v08/proposal-archive",new{status="APPROVED"})).StatusCode);
    }
    [Fact]
    public async Task Admin_counts_distinct_attention_and_reuses_evidence_global_capacity_and_active_period_rules()
    {
        await using var app=App();await app.Seed();
        using(var scope=app.Services.CreateScope()){
            var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var p1=await db.Projects.SingleAsync();var teacher=p1.LecturerUserId;var student=p1.StudentUserId;
            var period=new RegistrationPeriod{Name="Đợt đang mở",IsOpen=true,StartsAt=DateTimeOffset.Parse("2026-12-01T00:00:00Z"),EndsAt=DateTimeOffset.Parse("2026-12-10T10:00:00Z")};
            var later=new RegistrationPeriod{Name="Đợt dài",IsOpen=true,StartsAt=DateTimeOffset.Parse("2026-12-01T00:00:00Z"),EndsAt=DateTimeOffset.Parse("2026-12-20T10:00:00Z")};
            db.RegistrationPeriods.AddRange(period,later,new(){Name="Chưa bắt đầu",IsOpen=true,StartsAt=DateTimeOffset.Parse("2026-12-09T00:00:00Z"),EndsAt=DateTimeOffset.Parse("2026-12-10T00:00:00Z")},new(){Name="Đã đóng",IsOpen=false,StartsAt=period.StartsAt,EndsAt=period.EndsAt});p1.RegistrationPeriodId=period.Id;
            var risk=new Project{StudentUserId=student,LecturerUserId=teacher,RegistrationPeriodId=period.Id,Status=ProjectStatus.IN_PROGRESS,StartAt=DateTimeOffset.Parse("2026-11-14T00:00:00Z"),DeadlineAt=DateTimeOffset.Parse("2026-12-20T10:00:00Z")};
            var good=new Project{StudentUserId=student,LecturerUserId=teacher,RegistrationPeriodId=later.Id,Status=ProjectStatus.IN_PROGRESS,StartAt=risk.StartAt,DeadlineAt=risk.DeadlineAt};
            var overdue=new Project{StudentUserId=student,LecturerUserId=teacher,RegistrationPeriodId=period.Id,Status=ProjectStatus.IN_PROGRESS,StartAt=risk.StartAt,DeadlineAt=DateTimeOffset.Parse("2026-12-07T10:00:00Z")};
            db.Projects.AddRange(risk,good,overdue,new(){StudentUserId=student,LecturerUserId=teacher,Status=ProjectStatus.COMPLETED},new(){StudentUserId=student,LecturerUserId=teacher,Status=ProjectStatus.CANCELLED});
            var m=new Milestone{ProjectId=risk.Id,ProposalStatus="CONFIRMED",Status=MilestoneStatus.IN_PROGRESS};var c1=new MilestoneCriterion{MilestoneId=m.Id,Points=10};var c2=new MilestoneCriterion{MilestoneId=m.Id,Points=30};
            db.Milestones.AddRange(m,new(){ProjectId=good.Id,ProposalStatus="CONFIRMED",Status=MilestoneStatus.APPROVED},new(){ProjectId=overdue.Id,ProposalStatus="CONFIRMED"});db.MilestoneCriteria.AddRange(c1,c2);db.MilestoneCriterionAssessments.Add(new(){CriterionId=c1.Id,Source="AI",Outcome="full",Note=MilestoneAutoAssessment.EvidenceVersion});
            db.LecturerCapacities.AddRange(new(){LecturerUserId=teacher,RegistrationPeriodId=period.Id,MaxStudents=2},new(){LecturerUserId=teacher,RegistrationPeriodId=later.Id,MaxStudents=3});await db.SaveChangesAsync();
        }
        using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");var response=await admin.GetAsync("/api/v1/v08/admin-dashboard");response.EnsureSuccessStatusCode();Assert.Contains("no-store",response.Headers.CacheControl!.ToString());var json=await response.Content.ReadFromJsonAsync<JsonElement>();var s=json.GetProperty("summary");
        Assert.Equal(2,s.GetProperty("students").GetInt32());Assert.Equal(2,s.GetProperty("lecturers").GetInt32());Assert.Equal(4,s.GetProperty("activeProjects").GetInt32());Assert.Equal(3,s.GetProperty("attentionProjects").GetInt32());Assert.Equal(1,s.GetProperty("missingSchedule").GetInt32());Assert.Equal(1,s.GetProperty("missingPlan").GetInt32());Assert.Equal(1,s.GetProperty("fullLecturers").GetInt32());Assert.Equal(1,s.GetProperty("closingPeriods").GetInt32());
        var rows=json.GetProperty("projects").EnumerateArray().ToArray();Assert.Single(rows,r=>r.GetProperty("health").GetString()=="risk");Assert.Equal(25m,rows.Single(r=>r.GetProperty("health").GetString()=="risk").GetProperty("percent").GetDecimal());Assert.Single(rows,r=>r.GetProperty("health").GetString()=="overdue");
        var caps=json.GetProperty("capacities").EnumerateArray().ToArray();Assert.Single(caps,c=>c.GetProperty("remaining").ValueKind==JsonValueKind.Null);var full=caps.Single(c=>c.GetProperty("remaining").ValueKind!=JsonValueKind.Null);Assert.Equal(4,full.GetProperty("currentStudents").GetInt32());Assert.Equal(3,full.GetProperty("maxStudents").GetInt32());
        using var verify=app.Services.CreateScope();var db2=verify.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Empty(await db2.AuditEntries.ToListAsync());Assert.Equal(6,await db2.Projects.CountAsync());
    }
    private static async Task SeedArchive(WeeklyReportsIntegrationTests.TestApp app)
    {
        await app.Seed();using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();var owner=await db.Users.SingleAsync(u=>u.Email=="owner@weekly.test");
        var legacy=new Topic{Title="Đề xuất cũ",Description="Nội dung gốc\nDòng hai",ProposedByUserId=owner.Id,Status=TopicStatus.PENDING_APPROVAL,CreatedAt=DateTimeOffset.Parse("2026-12-07T17:00:00Z")};
        var unknown=new Topic{Title="Chưa rõ nguồn",ProposedByUserId=owner.Id,Status=TopicStatus.REJECTED,CreatedAt=DateTimeOffset.Parse("2026-12-08T17:00:00Z")};
        var joint=new Topic{Title="Đăng ký kết hợp mới",ProposedByUserId=owner.Id,Status=TopicStatus.PENDING_APPROVAL};
        var reused=new Topic{Title="Cũ đã được dùng lại",ProposedByUserId=owner.Id,Status=TopicStatus.APPROVED,CreatedAt=DateTimeOffset.Parse("2026-11-01T00:00:00Z")};
        db.Topics.AddRange(legacy,unknown,joint,reused);db.AuditEntries.AddRange(new(){Action="TOPIC_PROPOSED",EntityName="Topic",EntityId=legacy.Id,ActorUserId=owner.Id},new(){Action="TOPIC_PROPOSED",EntityName="Topic",EntityId=reused.Id,ActorUserId=owner.Id});
        db.LecturerRequests.AddRange(new(){TopicId=joint.Id,StudentUserId=owner.Id,IsCombined=true},new(){TopicId=reused.Id,StudentUserId=owner.Id,IsCombined=true});await db.SaveChangesAsync();
    }
    [Fact]
    public async Task Archive_keeps_original_data_distinguishes_unknown_origin_and_excludes_new_joint_requests()
    {
        await using var app=App();await SeedArchive(app);using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");var json=await admin.GetFromJsonAsync<JsonElement>("/api/v1/v08/proposal-archive?pageSize=100");var rows=json.GetProperty("items").EnumerateArray().ToArray();Assert.Equal(3,json.GetProperty("total").GetInt32());
        Assert.DoesNotContain(rows,r=>r.GetProperty("title").GetString()=="Đăng ký kết hợp mới");Assert.True(rows.Single(r=>r.GetProperty("title").GetString()=="Đề xuất cũ").GetProperty("legacyOriginKnown").GetBoolean());Assert.False(rows.Single(r=>r.GetProperty("title").GetString()=="Chưa rõ nguồn").GetProperty("legacyOriginKnown").GetBoolean());Assert.Contains(rows,r=>r.GetProperty("title").GetString()=="Cũ đã được dùng lại");
        using var scope=app.Services.CreateScope();var db=scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();Assert.Equal(4,await db.Topics.CountAsync());Assert.Equal(2,await db.AuditEntries.CountAsync());Assert.Equal(2,await db.LecturerRequests.CountAsync());Assert.Equal(TopicStatus.PENDING_APPROVAL,(await db.Topics.SingleAsync(t=>t.Title=="Đề xuất cũ")).Status);
    }
    [Fact]
    public async Task Archive_filters_before_paging_and_uses_Vietnam_calendar_date_boundaries()
    {
        await using var app=App();await SeedArchive(app);using var admin=await WeeklyReportsIntegrationTests.Login(app,"admin");
        var date=await admin.GetFromJsonAsync<JsonElement>("/api/v1/v08/proposal-archive?from=2026-12-08&to=2026-12-08");Assert.Equal(1,date.GetProperty("total").GetInt32());Assert.Equal("Đề xuất cũ",date.GetProperty("items")[0].GetProperty("title").GetString());
        var filter=await admin.GetFromJsonAsync<JsonElement>("/api/v1/v08/proposal-archive?search=owner&status=REJECTED&pageSize=1");Assert.Equal(1,filter.GetProperty("total").GetInt32());Assert.Equal("Chưa rõ nguồn",filter.GetProperty("items")[0].GetProperty("title").GetString());
        foreach(var query in new[]{"page=0","pageSize=101","from=2026-12-09&to=2026-12-08","status=999"})Assert.Equal(HttpStatusCode.BadRequest,(await admin.GetAsync("/api/v1/v08/proposal-archive?"+query)).StatusCode);
    }
}
