using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;

namespace StudentProjects.Infrastructure.Persistence;

/// <summary>
/// Week 3 relational model plus functional Users/Roles authentication schema.
/// No automatic migrations run on startup. Fresh installations use database/StudentProjectsFull.sql once.
/// Business invariants spanning multiple rows still require transactional application logic.
/// </summary>
public sealed class StudentProjectsDbContext(DbContextOptions<StudentProjectsDbContext> options) : DbContext(options)
{
    public DbSet<Role> Roles => Set<Role>();
    public DbSet<User> Users => Set<User>();
    public DbSet<StudentProfile> Students => Set<StudentProfile>();
    public DbSet<LecturerProfile> Lecturers => Set<LecturerProfile>();
    public DbSet<RegistrationPeriod> RegistrationPeriods => Set<RegistrationPeriod>();
    public DbSet<LecturerCapacity> LecturerCapacities => Set<LecturerCapacity>();
    public DbSet<Topic> Topics => Set<Topic>();
    public DbSet<TopicStateHistory> TopicStateHistories => Set<TopicStateHistory>();
    public DbSet<TopicRegistration> TopicRegistrations => Set<TopicRegistration>();
    public DbSet<LecturerRequest> LecturerRequests => Set<LecturerRequest>();
    public DbSet<Project> Projects => Set<Project>();
    public DbSet<Milestone> Milestones => Set<Milestone>();
    public DbSet<ProgressUpdate> ProgressUpdates => Set<ProgressUpdate>();
    public DbSet<MilestoneSubmission> MilestoneSubmissions => Set<MilestoneSubmission>();
    public DbSet<ProjectEvaluation> ProjectEvaluations => Set<ProjectEvaluation>();
    public DbSet<RepositoryLink> Repositories => Set<RepositoryLink>();
    public DbSet<CodeAnalysisReport> CodeAnalysisReports => Set<CodeAnalysisReport>();
    public DbSet<CodeAnalysisRun> CodeAnalysisRuns => Set<CodeAnalysisRun>();
    public DbSet<GitProgressSchedule> GitProgressSchedules => Set<GitProgressSchedule>();
    public DbSet<GitProgressRun> GitProgressRuns => Set<GitProgressRun>();
    public DbSet<MilestoneCriterion> MilestoneCriteria => Set<MilestoneCriterion>();
    public DbSet<MilestoneCriterionComment> MilestoneCriterionComments => Set<MilestoneCriterionComment>();
    public DbSet<MilestoneCriterionAssessment> MilestoneCriterionAssessments => Set<MilestoneCriterionAssessment>();
    public DbSet<CodeAnalysisFinding> CodeAnalysisFindings => Set<CodeAnalysisFinding>();
    public DbSet<CodeAnalysisReview> CodeAnalysisReviews => Set<CodeAnalysisReview>();


    public DbSet<Notification> Notifications => Set<Notification>();
    public DbSet<GuidanceSession> GuidanceSessions => Set<GuidanceSession>(); // // V080_AUTOMATION_GUIDANCE
    public DbSet<AutomationRun> AutomationRuns => Set<AutomationRun>();
    public DbSet<SystemError> SystemErrors => Set<SystemError>();
    public DbSet<AuditEntry> AuditEntries => Set<AuditEntry>();
    public DbSet<SystemSetting> SystemSettings => Set<SystemSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Avoid cascade paths between multiple user-owned relationships and retain audit history.
        // Deletion semantics and sensitive-data retention will be decided before production.
        const DeleteBehavior onDelete = DeleteBehavior.NoAction;

        modelBuilder.Entity<Role>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(32).IsRequired();
            e.HasIndex(x => x.Name).IsUnique();
            var at = new DateTimeOffset(2026, 1, 1, 0, 0, 0, TimeSpan.Zero);
            e.HasData(
                new { Id = RoleIds.Student, Name = "Student", CreatedAt = at, UpdatedAt = at },
                new { Id = RoleIds.Lecturer, Name = "Lecturer", CreatedAt = at, UpdatedAt = at },
                new { Id = RoleIds.Admin, Name = "Admin", CreatedAt = at, UpdatedAt = at });
        });

        modelBuilder.Entity<User>(e =>
        {
            e.Property(x => x.FullName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Email).HasMaxLength(256).IsRequired();
            e.Property(x => x.PasswordHash).HasMaxLength(512).IsRequired();
            e.HasOne(x => x.Role).WithMany().HasForeignKey(x => x.RoleId).OnDelete(onDelete);
            e.HasIndex(x => x.Email).IsUnique();
            e.HasIndex(x => x.RoleId);
            e.ToTable(t => t.HasCheckConstraint("CK_Users_TokenVersion", "[TokenVersion] >= 0"));
        });

        modelBuilder.Entity<StudentProfile>(e =>
        {
            e.Property(x => x.StudentCode).HasMaxLength(40).IsRequired();
            e.Property(x => x.Faculty).HasMaxLength(200);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(onDelete);
            e.HasIndex(x => x.UserId).IsUnique();
            e.HasIndex(x => x.StudentCode).IsUnique();
        });

        modelBuilder.Entity<LecturerProfile>(e =>
        {
            e.Property(x => x.Specialty).HasMaxLength(300);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.UserId).OnDelete(onDelete);
            e.HasIndex(x => x.UserId).IsUnique();
        });

        modelBuilder.Entity<RegistrationPeriod>(e =>
        {
            e.Property(x => x.Name).HasMaxLength(200).IsRequired();
            e.ToTable(t => t.HasCheckConstraint("CK_RegistrationPeriod_Dates", "[EndsAt] > [StartsAt]"));
        });

        modelBuilder.Entity<LecturerCapacity>(e =>
        {
            e.HasOne<User>().WithMany().HasForeignKey(x => x.LecturerUserId).OnDelete(onDelete);
            e.HasOne<RegistrationPeriod>().WithMany().HasForeignKey(x => x.RegistrationPeriodId).OnDelete(onDelete);
            e.HasIndex(x => new { x.LecturerUserId, x.RegistrationPeriodId }).IsUnique();
            e.Property(x => x.RowVersion).IsRowVersion();
            e.ToTable(t => t.HasCheckConstraint("CK_LecturerCapacity_Bounds", "[MaxStudents] >= 0 AND [CurrentStudents] >= 0 AND [CurrentStudents] <= [MaxStudents]"));
        });

        modelBuilder.Entity<Topic>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Objective).HasMaxLength(2000);
            e.Property(x => x.ExpectedContent).HasMaxLength(2000);
            e.Property(x => x.ProposedTechnology).HasMaxLength(1000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ProposedByUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.Status, x.IsRegistrationOpen });
        });

        modelBuilder.Entity<TopicStateHistory>(e =>
        {
            e.Property(x => x.FromStatus).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.ToStatus).HasConversion<string>().HasMaxLength(32);
            e.Property(x => x.Reason).HasMaxLength(2000);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.TopicId, x.CreatedAt });
        });

        modelBuilder.Entity<TopicRegistration>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(onDelete);
            e.HasOne<RegistrationPeriod>().WithMany().HasForeignKey(x => x.RegistrationPeriodId).OnDelete(onDelete);
            e.HasIndex(x => new { x.StudentUserId, x.RegistrationPeriodId, x.Status });
            // Multiple active topic choices are allowed in the same registration period.
            // Uniqueness is per (student, topic), regardless of registration period.
            e.HasIndex(x => new { x.StudentUserId, x.TopicId }).IsUnique()
                .HasFilter("[Status] IN ('PENDING','ACCEPTED')");
        });

        modelBuilder.Entity<LecturerRequest>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.RejectionReason).HasMaxLength(2000);
            e.Property(x => x.DraftTitle).HasMaxLength(300);
            e.Property(x => x.DraftDescription).HasMaxLength(4000);
            e.Property(x => x.DraftObjective).HasMaxLength(2000);
            e.Property(x => x.DraftExpectedContent).HasMaxLength(2000);
            e.Property(x => x.DraftProposedTechnology).HasMaxLength(1000);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.LecturerUserId).OnDelete(onDelete);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(onDelete);
            e.HasOne<RegistrationPeriod>().WithMany().HasForeignKey(x => x.RegistrationPeriodId).OnDelete(onDelete);
            e.HasIndex(x => new { x.LecturerUserId, x.RegistrationPeriodId, x.Status });
            e.HasIndex(x => new { x.StudentUserId, x.RegistrationPeriodId, x.Status });
            e.HasIndex(x => x.StudentUserId).IsUnique().HasDatabaseName("UX_LecturerRequests_OneAcceptedPerStudent")
                .HasFilter("[Status] = 'ACCEPTED'");
            e.HasIndex(x => new { x.StudentUserId, x.LecturerUserId, x.TopicId, x.RegistrationPeriodId }).IsUnique()
                .HasDatabaseName("UX_LecturerRequests_OnePendingPerStudentLecturerTopicPeriod")
                .HasFilter("[Status] = 'PENDING'");
        });

        modelBuilder.Entity<Project>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000);
            e.HasOne<Topic>().WithMany().HasForeignKey(x => x.TopicId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.LecturerUserId).OnDelete(onDelete);
            e.HasOne<RegistrationPeriod>().WithMany().HasForeignKey(x => x.RegistrationPeriodId).OnDelete(onDelete);
            e.HasOne<LecturerRequest>().WithMany().HasForeignKey(x => x.AcceptedLecturerRequestId).OnDelete(onDelete);
            e.HasIndex(x => x.AcceptedLecturerRequestId).IsUnique(); // SQL Server filters nullable unique indexes
            e.HasIndex(x => new { x.StudentUserId, x.RegistrationPeriodId });
            e.HasIndex(x => x.StudentUserId).IsUnique().HasDatabaseName("UX_Projects_OneActiveProjectPerStudent")
                .HasFilter("[Status] <> 'CANCELLED'");
            e.HasIndex(x => x.TopicId).IsUnique().HasDatabaseName("UX_Projects_OneActiveProjectPerTopic")
                .HasFilter("[Status] <> 'CANCELLED'");
        });

        modelBuilder.Entity<Milestone>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(300).IsRequired();
            e.Property(x => x.Description).HasMaxLength(4000);
            e.Property(x => x.ExpectedResult).HasMaxLength(2000);
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.ProposalStatus).HasMaxLength(32).IsRequired();
            e.Property(x => x.ProposalFeedback).HasMaxLength(2000);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(onDelete);
            e.HasIndex(x => new { x.ProjectId, x.DeadlineAt });
            e.ToTable(t =>
            {
                t.HasCheckConstraint("CK_Milestone_Percent", "[PercentComplete] BETWEEN 0 AND 100");
                t.HasCheckConstraint("CK_Milestone_Dates", "[DeadlineAt] >= [StartAt]");
            });
        });

        modelBuilder.Entity<ProgressUpdate>(e =>
        {
            e.Property(x => x.WorkDone).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Note).HasMaxLength(2000);
            e.HasOne<Milestone>().WithMany().HasForeignKey(x => x.MilestoneId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.StudentUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.MilestoneId, x.CreatedAt });
            e.ToTable(t => t.HasCheckConstraint("CK_ProgressUpdate_Percent", "[PercentComplete] BETWEEN 0 AND 100"));
        });

        modelBuilder.Entity<MilestoneSubmission>(e =>
        {
            e.Property(x => x.ResultSummary).HasMaxLength(4000).IsRequired();
            e.Property(x => x.DocumentReference).HasMaxLength(1000);
            e.HasOne<Milestone>().WithMany().HasForeignKey(x => x.MilestoneId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.SubmittedByStudentUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.MilestoneId, x.SubmittedAt });
        });

        modelBuilder.Entity<ProjectEvaluation>(e =>
        {
            e.HasOne<MilestoneSubmission>().WithMany().HasForeignKey(x => x.SubmissionId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => x.SubmissionId);
            e.Property(x => x.Feedback).HasMaxLength(4000);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.LecturerUserId).OnDelete(onDelete);
            e.HasOne<Milestone>().WithMany().HasForeignKey(x => x.MilestoneId).OnDelete(onDelete);
            e.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        });

        modelBuilder.Entity<RepositoryLink>(e =>
        {
            e.Property(x => x.RepositoryUrl).HasMaxLength(1000).IsRequired();
            e.Property(x => x.DefaultBranch).HasMaxLength(200);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(onDelete);
            e.HasIndex(x => x.ProjectId);
        });

                // V011_AI_CODE_ANALYSIS: new tables; keep v0.10 entities and migrations intact.
        modelBuilder.Entity<CodeAnalysisRun>(e =>
        {
            e.Property(x => x.Branch).HasMaxLength(200).IsRequired();
            e.Property(x => x.CommitSha).HasMaxLength(40).IsRequired();
            e.Property(x => x.Scope).HasMaxLength(30).IsRequired();
            e.Property(x => x.ModelName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Status).HasMaxLength(24).IsRequired();
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.DevelopmentWork).HasMaxLength(4000);
            e.Property(x => x.ErrorMessage).HasMaxLength(1000);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<RepositoryLink>().WithMany().HasForeignKey(x => x.RepositoryLinkId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.RepositoryLinkId, x.CommitSha, x.Scope, x.ModelName }).IsUnique();
            e.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        });
        // V011_GIT_PROGRESS: separate table; CodeAnalysisRuns and prior migrations unchanged.
        modelBuilder.Entity<GitProgressSchedule>(e =>
        {
            e.Property(x => x.Mode).HasMaxLength(8).IsRequired();
            e.Property(x => x.LastOutcome).HasMaxLength(24).IsRequired();
            e.Property(x => x.Status).HasMaxLength(24).IsRequired();
            e.Property(x => x.BaseSha).HasMaxLength(40).IsRequired();
            e.Property(x => x.HeadSha).HasMaxLength(40).IsRequired();
            e.Property(x => x.Branch).HasMaxLength(200).IsRequired();
            e.Property(x => x.Message).HasMaxLength(1000).IsRequired();
            e.Property(x => x.ConcurrencyStamp).IsConcurrencyToken();
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(onDelete);
            e.HasOne<RepositoryLink>().WithMany().HasForeignKey(x => x.RepositoryLinkId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(onDelete);
            e.HasOne<GitProgressRun>().WithMany().HasForeignKey(x => x.SourceRunId).OnDelete(onDelete);
            e.HasOne<GitProgressRun>().WithMany().HasForeignKey(x => x.GitProgressRunId).OnDelete(onDelete);
            e.HasIndex(x => new { x.Status, x.ScheduledAt });
            e.HasIndex(x => new { x.ProjectId, x.RepositoryLinkId, x.Mode }).IsUnique()
                .HasFilter("[Status] IN ('PENDING','DISPATCHING','QUEUED')");
            e.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        });
        modelBuilder.Entity<GitProgressRun>(e =>
        {
            e.Property(x => x.BaseSha).HasMaxLength(40).IsRequired();
            e.Property(x => x.HeadSha).HasMaxLength(40).IsRequired();
            e.Property(x => x.ModelName).HasMaxLength(100).IsRequired();
            e.Property(x => x.Status).HasMaxLength(24).IsRequired();
            e.Property(x => x.Summary).HasMaxLength(4000);
            e.Property(x => x.ErrorMessage).HasMaxLength(1000);
            e.Property(x => x.FilesJson).HasColumnType("nvarchar(max)").IsRequired();
            e.Property(x => x.EvidenceJson).HasColumnType("nvarchar(max)").IsRequired();
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<RepositoryLink>().WithMany().HasForeignKey(x => x.RepositoryLinkId).OnDelete(DeleteBehavior.NoAction);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RequestedByUserId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.RepositoryLinkId, x.BaseSha, x.HeadSha, x.ModelName }).IsUnique();
            e.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        });
        modelBuilder.Entity<CodeAnalysisFinding>(e =>
        {
            e.Property(x => x.Category).HasMaxLength(40).IsRequired();
            e.Property(x => x.Severity).HasMaxLength(16).IsRequired();
            e.Property(x => x.FilePath).HasMaxLength(1000).IsRequired();
            e.Property(x => x.Evidence).HasMaxLength(400).IsRequired();
            e.Property(x => x.Explanation).HasMaxLength(3000).IsRequired();
            e.Property(x => x.Recommendation).HasMaxLength(3000).IsRequired();
            e.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
            e.HasOne<CodeAnalysisRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
            e.HasIndex(x => new { x.RunId, x.Fingerprint });
        });
        modelBuilder.Entity<CodeAnalysisReview>(e =>
        {
            e.Property(x => x.Comment).HasMaxLength(2000).IsRequired();
            e.HasOne<CodeAnalysisRun>().WithMany().HasForeignKey(x => x.RunId).OnDelete(DeleteBehavior.Cascade);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.LecturerUserId).OnDelete(DeleteBehavior.NoAction);
            e.HasIndex(x => new { x.RunId, x.CreatedAt });
        });

        modelBuilder.Entity<CodeAnalysisReport>(e =>
        {
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.CodeQuality).HasMaxLength(2000);
            e.Property(x => x.Complexity).HasMaxLength(2000);
            e.Property(x => x.Maintainability).HasMaxLength(2000);
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(onDelete);
            e.HasOne<RepositoryLink>().WithMany().HasForeignKey(x => x.RepositoryLinkId).OnDelete(onDelete);
            e.HasIndex(x => new { x.ProjectId, x.CreatedAt });
        });

        modelBuilder.Entity<Notification>(e =>
        {
            e.Property(x => x.Type).HasMaxLength(100).IsRequired();
            e.Property(x => x.Message).HasMaxLength(4000).IsRequired();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.RecipientUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.RecipientUserId, x.IsRead, x.CreatedAt });
        });

        modelBuilder.Entity<GuidanceSession>(e =>
        {
            e.Property(x => x.Title).HasMaxLength(200).IsRequired();
            e.Property(x => x.Questions).HasMaxLength(4000).IsRequired();
            e.Property(x => x.ReviewStatus).HasMaxLength(24).IsRequired();
            e.Property(x => x.UpdatedAt).IsConcurrencyToken();
            e.HasOne<Milestone>().WithMany().HasForeignKey(x => x.MilestoneId).OnDelete(onDelete);
            e.HasOne<GitProgressRun>().WithMany().HasForeignKey(x => x.GitProgressRunId).OnDelete(onDelete);
            e.HasOne<MilestoneCriterion>().WithMany().HasForeignKey(x => x.NextCriterionId).OnDelete(onDelete);
            e.Property(x => x.Summary).HasMaxLength(4000).IsRequired();
            e.Property(x => x.Feedback).HasMaxLength(4000).IsRequired();
            e.Property(x => x.NextActions).HasMaxLength(4000).IsRequired();
            e.HasOne<Project>().WithMany().HasForeignKey(x => x.ProjectId).OnDelete(onDelete);
            e.HasOne<User>().WithMany().HasForeignKey(x => x.CreatedByUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.ProjectId, x.MeetingAt });
        });
        modelBuilder.Entity<AutomationRun>(e =>
        {
            e.Property(x => x.JobName).HasMaxLength(200).IsRequired();
            e.Property(x => x.Status).HasConversion<string>().HasMaxLength(32).IsRequired();
            e.Property(x => x.ErrorMessage).HasMaxLength(4000);
            e.HasIndex(x => new { x.JobName, x.StartedAt });
        });

        modelBuilder.Entity<SystemError>(e =>
        {
            e.Property(x => x.Origin).HasMaxLength(200).IsRequired();
            e.Property(x => x.Severity).HasMaxLength(40).IsRequired();
            e.Property(x => x.Message).HasMaxLength(4000).IsRequired();
        });

        modelBuilder.Entity<AuditEntry>(e =>
        {
            e.Property(x => x.Action).HasMaxLength(200).IsRequired();
            e.Property(x => x.EntityName).HasMaxLength(200).IsRequired();
            e.HasOne<User>().WithMany().HasForeignKey(x => x.ActorUserId).OnDelete(onDelete);
            e.HasIndex(x => new { x.EntityName, x.EntityId, x.CreatedAt });
        });

        modelBuilder.Entity<SystemSetting>(e =>
        {
            e.Property(x => x.Key).HasMaxLength(200).IsRequired();
            e.Property(x => x.Value).HasMaxLength(4000).IsRequired();
            e.HasIndex(x => x.Key).IsUnique();
        });

        // InitialAuth migration must create only Users and Roles. Other modules are
        // drafted in the model but their schema is deliberately NOT migrated yet.
        // Remove an exclusion in a later feature-specific migration after its rules are approved.
        modelBuilder.Entity<StudentProfile>().ToTable("Students");
        modelBuilder.Entity<LecturerProfile>().ToTable("Lecturers");
        modelBuilder.Entity<LecturerCapacity>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<LecturerRequest>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<Project>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<Milestone>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<MilestoneCriterion>().ToTable("MilestoneCriteria", t => t.ExcludeFromMigrations());
        modelBuilder.Entity<MilestoneCriterionComment>(e => {
            e.ToTable("MilestoneCriterionComments", t => t.ExcludeFromMigrations());
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.Text).HasMaxLength(1000);
            e.HasIndex(x => new { x.CriterionId, x.CreatedAt });
            e.HasOne<MilestoneCriterion>().WithMany().HasForeignKey(x => x.CriterionId).OnDelete(DeleteBehavior.NoAction);
        });
        modelBuilder.Entity<MilestoneCriterionAssessment>().ToTable("MilestoneCriterionAssessments", t => t.ExcludeFromMigrations());
        modelBuilder.Entity<ProgressUpdate>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<MilestoneSubmission>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<ProjectEvaluation>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<RepositoryLink>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<CodeAnalysisReport>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<Notification>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<GuidanceSession>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<AutomationRun>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<SystemError>().ToTable(t => t.ExcludeFromMigrations());
        modelBuilder.Entity<AuditEntry>().ToTable("AuditEntries");
        modelBuilder.Entity<SystemSetting>().ToTable(t => t.ExcludeFromMigrations());

    }
}
