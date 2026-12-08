using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
namespace StudentProjects.Api.Operations;
public sealed class AutomationJob
{
 public string Id{get;set;}="";public bool Enabled{get;set;}=true;public DateTimeOffset NextCheckAt{get;set;}
 public DateTimeOffset? LastCheckedAt{get;set;} public DateTimeOffset? LastStartedAt{get;set;} public DateTimeOffset? LastFinishedAt{get;set;}
 public string LastOutcome{get;set;}="";public Guid? LeaseOwner{get;set;}public DateTimeOffset? LeaseUntil{get;set;}public Guid Version{get;set;}=Guid.NewGuid();public Guid LeaseVersion{get;set;}=Guid.NewGuid();
}
public sealed class AutomationDetail { public Guid Id{get;set;}public string JobId{get;set;}="";public Guid LeaseOwner{get;set;}public string Outcome{get;set;}="RUNNING";public string Summary{get;set;}=""; }
public sealed class AuditDetail { public Guid Id{get;set;}public string ActorName{get;set;}="";public string EntityLabel{get;set;}="";public string BeforeJson{get;set;}="{}";public string AfterJson{get;set;}="{}"; }
public sealed class ErrorCase { public string Id{get;set;}="";public string Status{get;set;}="open";public string Note{get;set;}="";public Guid? ActorId{get;set;}public DateTimeOffset UpdatedAt{get;set;}public Guid Version{get;set;}=Guid.NewGuid(); }
public sealed record JobDefinition(string Id,string Name,string Description,int Seconds);
public static class JobCatalog
{
 public static readonly JobDefinition[] All=[new("notifications","Kiểm tra hạn và thông báo","Nhắc hạn đồ án, đầu việc và các thay đổi cần xử lý.",60),new("git-schedules","Kiểm tra lịch phân tích Git","Gửi các lịch một lần đến hạn và cập nhật trạng thái báo cáo.",10),new("assessments","Xử lý đối chiếu Milestone","Xử lý yêu cầu đối chiếu theo quy tắc tiến độ hiện có.",5)];
}
public sealed class OperationsDbContext(DbContextOptions<OperationsDbContext> options):DbContext(options)
{
 public DbSet<AutomationJob> Jobs=>Set<AutomationJob>();public DbSet<AutomationDetail> RunDetails=>Set<AutomationDetail>();public DbSet<AuditDetail> AuditDetails=>Set<AuditDetail>();public DbSet<ErrorCase> ErrorCases=>Set<ErrorCase>();
 public DbSet<AutomationRun> Runs=>Set<AutomationRun>();public DbSet<SystemError> Errors=>Set<SystemError>();public DbSet<AuditEntry> Audits=>Set<AuditEntry>();
 protected override void OnModelCreating(ModelBuilder b){
  b.Entity<AutomationJob>(e=>{e.ToTable("AdminAutomationJobs");e.HasKey(x=>x.Id);e.Property(x=>x.Id).HasMaxLength(40);e.Property(x=>x.LastOutcome).HasMaxLength(40);e.Property(x=>x.Version).IsConcurrencyToken();e.Property(x=>x.LeaseVersion).IsConcurrencyToken();});
  b.Entity<AutomationDetail>(e=>{e.ToTable("AdminAutomationRunDetails");e.Property(x=>x.JobId).HasMaxLength(40);e.Property(x=>x.Outcome).HasMaxLength(40);e.Property(x=>x.Summary).HasMaxLength(1000);e.HasOne<AutomationRun>().WithOne().HasForeignKey<AutomationDetail>(x=>x.Id).OnDelete(DeleteBehavior.NoAction);});
  b.Entity<AuditDetail>(e=>{e.ToTable("AdminAuditDetails");e.Property(x=>x.ActorName).HasMaxLength(200);e.Property(x=>x.EntityLabel).HasMaxLength(300);e.HasOne<AuditEntry>().WithOne().HasForeignKey<AuditDetail>(x=>x.Id).OnDelete(DeleteBehavior.NoAction);});
  b.Entity<ErrorCase>(e=>{e.ToTable("AdminErrorCases");e.Property(x=>x.Id).HasMaxLength(64);e.Property(x=>x.Status).HasMaxLength(20);e.Property(x=>x.Note).HasMaxLength(2000);e.Property(x=>x.Version).IsConcurrencyToken();});
  b.Entity<AutomationRun>(e=>{e.ToTable("AutomationRuns");e.Property(x=>x.Status).HasConversion<string>().HasMaxLength(32);e.Property(x=>x.JobName).HasMaxLength(200);e.Property(x=>x.ErrorMessage).HasMaxLength(4000);});
  b.Entity<SystemError>(e=>{e.ToTable("SystemErrors");e.Property(x=>x.Origin).HasMaxLength(200);e.Property(x=>x.Severity).HasMaxLength(40);e.Property(x=>x.Message).HasMaxLength(4000);});
  b.Entity<AuditEntry>(e=>{e.ToTable("AuditEntries");e.Property(x=>x.Action).HasMaxLength(200);e.Property(x=>x.EntityName).HasMaxLength(200);});
 }
}
