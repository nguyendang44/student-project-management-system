-- STUDENTPROJECTS: COMPLETE LATEST SCHEMA (fresh installation)
-- Based on the application code and all schema upgrades through 08/12/2026.
-- 40 tables = 39 application tables + __EFMigrationsHistory.
-- This does not merge or delete data in StudentProjectsDev.
-- Default destination: StudentProjectsFull. Change this name consistently if needed.
-- Single schema source: database/StudentProjectsFull.sql.
-- Run ONCE for a new/empty database. Verification is included below.
-- Run the ENTIRE file in a new SSMS query window, without SQLCMD mode.
USE [master];
GO
IF DB_ID(N'StudentProjectsFull') IS NULL
    EXEC(N'CREATE DATABASE [StudentProjectsFull]');
GO
USE [StudentProjectsFull];
GO
SET NOCOUNT ON;
SET XACT_ABORT ON;
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET ARITHABORT ON;
SET NUMERIC_ROUNDABORT OFF;
IF DB_NAME() <> N'StudentProjectsFull'
    THROW 51980, N'Wrong target database. Stop before creating schema.', 1;
IF @@TRANCOUNT <> 0
    THROW 51981, N'Run in a new query window without an existing transaction.', 1;
BEGIN TRY
    IF EXISTS(SELECT 1 FROM sys.tables WHERE is_ms_shipped=0)
        THROW 51982, N'Target database already contains tables. No changes made. Use a new or empty database; do not delete the existing database.', 1;
    BEGIN TRANSACTION;

-- Core, Git/AI, Word, guidance, Admin operations and settings, ordered by dependencies.
CREATE TABLE [dbo].[__EFMigrationsHistory] (
    [MigrationId] nvarchar(150) NOT NULL,
    [ProductVersion] nvarchar(32) NOT NULL,
    CONSTRAINT [PK___EFMigrationsHistory] PRIMARY KEY ([MigrationId])
);

CREATE TABLE [dbo].[AdminAutomationJobs] (
    [Id] nvarchar(40) NOT NULL,
    [Enabled] bit NOT NULL DEFAULT CAST(1 AS bit),
    [NextCheckAt] datetimeoffset NOT NULL,
    [LastCheckedAt] datetimeoffset NULL,
    [LastStartedAt] datetimeoffset NULL,
    [LastFinishedAt] datetimeoffset NULL,
    [LastOutcome] nvarchar(40) NOT NULL DEFAULT N'',
    [LeaseOwner] uniqueidentifier NULL,
    [LeaseUntil] datetimeoffset NULL,
    [Version] uniqueidentifier NOT NULL DEFAULT (NEWID()),
    [LeaseVersion] uniqueidentifier NOT NULL DEFAULT (NEWID()),
    CONSTRAINT [PK_AdminAutomationJobs] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[AdminErrorCases] (
    [Id] nvarchar(64) NOT NULL,
    [Status] nvarchar(20) NOT NULL,
    [Note] nvarchar(2000) NOT NULL,
    [ActorId] uniqueidentifier NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    [Version] uniqueidentifier NOT NULL DEFAULT (NEWID()),
    CONSTRAINT [PK_AdminErrorCases] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[AdminSettingsHistory] (
    [Id] uniqueidentifier NOT NULL,
    [Version] uniqueidentifier NOT NULL,
    [Section] nvarchar(100) NOT NULL,
    [BeforeJson] nvarchar(4000) NOT NULL,
    [AfterJson] nvarchar(4000) NOT NULL,
    [ActorId] uniqueidentifier NOT NULL,
    [ActorName] nvarchar(200) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_AdminSettingsHistory] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[AutomationRuns] (
    [Id] uniqueidentifier NOT NULL,
    [JobName] nvarchar(200) NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [StartedAt] datetimeoffset NOT NULL,
    [FinishedAt] datetimeoffset NULL,
    [ErrorMessage] nvarchar(4000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_AutomationRuns] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[RegistrationPeriods] (
    [Id] uniqueidentifier NOT NULL,
    [Name] nvarchar(200) NOT NULL,
    [StartsAt] datetimeoffset NOT NULL,
    [EndsAt] datetimeoffset NOT NULL,
    [IsOpen] bit NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_RegistrationPeriods] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_RegistrationPeriod_Dates] CHECK ([EndsAt] > [StartsAt])
);

CREATE TABLE [dbo].[Roles] (
    [Id] uniqueidentifier NOT NULL,
    [Name] nvarchar(32) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Roles] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[SystemErrors] (
    [Id] uniqueidentifier NOT NULL,
    [Origin] nvarchar(200) NOT NULL,
    [Severity] nvarchar(40) NOT NULL,
    [Message] nvarchar(4000) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SystemErrors] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[SystemSettings] (
    [Id] uniqueidentifier NOT NULL,
    [Key] nvarchar(200) NOT NULL,
    [Value] nvarchar(4000) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SystemSettings] PRIMARY KEY ([Id])
);

CREATE TABLE [dbo].[AdminAutomationRunDetails] (
    [Id] uniqueidentifier NOT NULL,
    [JobId] nvarchar(40) NOT NULL,
    [LeaseOwner] uniqueidentifier NOT NULL,
    [Outcome] nvarchar(40) NOT NULL,
    [Summary] nvarchar(1000) NOT NULL,
    CONSTRAINT [PK_AdminAutomationRunDetails] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_AdminAutomationRunDetails_AutomationRuns_Id] FOREIGN KEY ([Id]) REFERENCES [dbo].[AutomationRuns] ([Id])
);

CREATE TABLE [dbo].[Users] (
    [Id] uniqueidentifier NOT NULL,
    [FullName] nvarchar(200) NOT NULL,
    [Email] nvarchar(256) NOT NULL,
    [PasswordHash] nvarchar(512) NOT NULL,
    [RoleId] uniqueidentifier NOT NULL,
    [IsActive] bit NOT NULL,
    [TokenVersion] int NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Users] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Users_TokenVersion] CHECK ([TokenVersion] >= 0),
    CONSTRAINT [FK_Users_Roles_RoleId] FOREIGN KEY ([RoleId]) REFERENCES [dbo].[Roles] ([Id])
);

CREATE TABLE [dbo].[AuditEntries] (
    [Id] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NULL,
    [Action] nvarchar(200) NOT NULL,
    [EntityName] nvarchar(200) NOT NULL,
    [EntityId] uniqueidentifier NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_AuditEntries] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_AuditEntries_Users_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[LecturerCapacities] (
    [Id] uniqueidentifier NOT NULL,
    [LecturerUserId] uniqueidentifier NOT NULL,
    [RegistrationPeriodId] uniqueidentifier NOT NULL,
    [MaxStudents] int NOT NULL,
    [CurrentStudents] int NOT NULL,
    [RowVersion] rowversion NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_LecturerCapacities] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_LecturerCapacity_Bounds] CHECK ([MaxStudents] >= 0 AND [CurrentStudents] >= 0 AND [CurrentStudents] <= [MaxStudents]),
    CONSTRAINT [FK_LecturerCapacities_RegistrationPeriods_RegistrationPeriodId] FOREIGN KEY ([RegistrationPeriodId]) REFERENCES [dbo].[RegistrationPeriods] ([Id]),
    CONSTRAINT [FK_LecturerCapacities_Users_LecturerUserId] FOREIGN KEY ([LecturerUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[Lecturers] (
    [Id] uniqueidentifier NOT NULL,
    [UserId] uniqueidentifier NOT NULL,
    [Specialty] nvarchar(300) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Lecturers] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Lecturers_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[Notifications] (
    [Id] uniqueidentifier NOT NULL,
    [RecipientUserId] uniqueidentifier NOT NULL,
    [Type] nvarchar(100) NOT NULL,
    [Message] nvarchar(4000) NOT NULL,
    [IsRead] bit NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Notifications] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Notifications_Users_RecipientUserId] FOREIGN KEY ([RecipientUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[Students] (
    [Id] uniqueidentifier NOT NULL,
    [UserId] uniqueidentifier NOT NULL,
    [StudentCode] nvarchar(40) NOT NULL,
    [Faculty] nvarchar(200) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Students] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Students_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[Topics] (
    [Id] uniqueidentifier NOT NULL,
    [Title] nvarchar(300) NOT NULL,
    [Description] nvarchar(4000) NOT NULL,
    [Objective] nvarchar(2000) NULL,
    [ExpectedContent] nvarchar(2000) NULL,
    [ProposedTechnology] nvarchar(1000) NULL,
    [ProposedByUserId] uniqueidentifier NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [IsRegistrationOpen] bit NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Topics] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Topics_Users_ProposedByUserId] FOREIGN KEY ([ProposedByUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[AdminAuditDetails] (
    [Id] uniqueidentifier NOT NULL,
    [ActorName] nvarchar(200) NOT NULL,
    [EntityLabel] nvarchar(300) NOT NULL,
    [BeforeJson] nvarchar(max) NOT NULL,
    [AfterJson] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_AdminAuditDetails] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_AdminAuditDetails_AuditEntries_Id] FOREIGN KEY ([Id]) REFERENCES [dbo].[AuditEntries] ([Id])
);

CREATE TABLE [dbo].[LecturerRequests] (
    [Id] uniqueidentifier NOT NULL,
    [StudentUserId] uniqueidentifier NOT NULL,
    [LecturerUserId] uniqueidentifier NOT NULL,
    [TopicId] uniqueidentifier NOT NULL,
    [RegistrationPeriodId] uniqueidentifier NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [RejectionReason] nvarchar(2000) NULL,
    [IsCombined] bit NOT NULL,
    [DraftTitle] nvarchar(300) NULL,
    [DraftDescription] nvarchar(4000) NULL,
    [DraftObjective] nvarchar(2000) NULL,
    [DraftExpectedContent] nvarchar(2000) NULL,
    [DraftProposedTechnology] nvarchar(1000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_LecturerRequests] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_LecturerRequests_Status] CHECK ([Status] IN ('PENDING','OFFERED','ACCEPTED','REJECTED','CANCELLED','REVISION_REQUIRED')),
    CONSTRAINT [FK_LecturerRequests_RegistrationPeriods_RegistrationPeriodId] FOREIGN KEY ([RegistrationPeriodId]) REFERENCES [dbo].[RegistrationPeriods] ([Id]),
    CONSTRAINT [FK_LecturerRequests_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [dbo].[Topics] ([Id]),
    CONSTRAINT [FK_LecturerRequests_Users_LecturerUserId] FOREIGN KEY ([LecturerUserId]) REFERENCES [dbo].[Users] ([Id]),
    CONSTRAINT [FK_LecturerRequests_Users_StudentUserId] FOREIGN KEY ([StudentUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[TopicRegistrations] (
    [Id] uniqueidentifier NOT NULL,
    [TopicId] uniqueidentifier NOT NULL,
    [StudentUserId] uniqueidentifier NOT NULL,
    [RegistrationPeriodId] uniqueidentifier NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_TopicRegistrations] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_TopicRegistrations_RegistrationPeriods_RegistrationPeriodId] FOREIGN KEY ([RegistrationPeriodId]) REFERENCES [dbo].[RegistrationPeriods] ([Id]),
    CONSTRAINT [FK_TopicRegistrations_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [dbo].[Topics] ([Id]),
    CONSTRAINT [FK_TopicRegistrations_Users_StudentUserId] FOREIGN KEY ([StudentUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[TopicStateHistories] (
    [Id] uniqueidentifier NOT NULL,
    [TopicId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [FromStatus] nvarchar(32) NOT NULL,
    [ToStatus] nvarchar(32) NOT NULL,
    [Reason] nvarchar(2000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_TopicStateHistories] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_TopicStateHistories_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [dbo].[Topics] ([Id]),
    CONSTRAINT [FK_TopicStateHistories_Users_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[Projects] (
    [Id] uniqueidentifier NOT NULL,
    [TopicId] uniqueidentifier NOT NULL,
    [StudentUserId] uniqueidentifier NOT NULL,
    [LecturerUserId] uniqueidentifier NOT NULL,
    [RegistrationPeriodId] uniqueidentifier NOT NULL,
    [AcceptedLecturerRequestId] uniqueidentifier NULL,
    [Description] nvarchar(4000) NULL,
    [StartAt] datetimeoffset NULL,
    [DeadlineAt] datetimeoffset NULL,
    [Status] nvarchar(32) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Projects] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Projects_Status] CHECK ([Status] IN ('DRAFT','REGISTERED','IN_PROGRESS','COMPLETED','CANCELLED')),
    CONSTRAINT [FK_Projects_LecturerRequests_AcceptedLecturerRequestId] FOREIGN KEY ([AcceptedLecturerRequestId]) REFERENCES [dbo].[LecturerRequests] ([Id]),
    CONSTRAINT [FK_Projects_RegistrationPeriods_RegistrationPeriodId] FOREIGN KEY ([RegistrationPeriodId]) REFERENCES [dbo].[RegistrationPeriods] ([Id]),
    CONSTRAINT [FK_Projects_Topics_TopicId] FOREIGN KEY ([TopicId]) REFERENCES [dbo].[Topics] ([Id]),
    CONSTRAINT [FK_Projects_Users_LecturerUserId] FOREIGN KEY ([LecturerUserId]) REFERENCES [dbo].[Users] ([Id]),
    CONSTRAINT [FK_Projects_Users_StudentUserId] FOREIGN KEY ([StudentUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[Milestones] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [Title] nvarchar(300) NOT NULL,
    [Description] nvarchar(4000) NULL,
    [StartAt] datetimeoffset NOT NULL,
    [DeadlineAt] datetimeoffset NOT NULL,
    [ExpectedResult] nvarchar(2000) NULL,
    [PercentComplete] int NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [ProposedByStudent] bit NOT NULL,
    [ProposalStatus] nvarchar(32) NOT NULL,
    [ProposalFeedback] nvarchar(2000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Milestones] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Milestone_Dates] CHECK ([DeadlineAt] >= [StartAt]),
    CONSTRAINT [CK_Milestone_Percent] CHECK ([PercentComplete] BETWEEN 0 AND 100),
    CONSTRAINT [CK_Milestones_ProposalStatus] CHECK ([ProposalStatus] IN ('PENDING_REVIEW','CHANGES_REQUESTED','CONFIRMED')),
    CONSTRAINT [FK_Milestones_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id])
);

CREATE TABLE [dbo].[Repositories] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [RepositoryUrl] nvarchar(1000) NOT NULL,
    [DefaultBranch] nvarchar(200) NULL,
    [LastCommitAt] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_Repositories] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_Repositories_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id])
);

CREATE TABLE [dbo].[WeeklyReports] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [StudentUserId] uniqueidentifier NOT NULL,
    [GitProgressRunId] uniqueidentifier NULL,
    [Title] nvarchar(200) NOT NULL,
    [WeekStart] date NOT NULL,
    [WeekEnd] date NOT NULL,
    [Summary] nvarchar(4000) NOT NULL,
    [FileName] nvarchar(180) NOT NULL,
    [FileSize] int NOT NULL,
    [FileContent] varbinary(max) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_WeeklyReports] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_WeeklyReports_Dates] CHECK ([WeekEnd] >= [WeekStart] AND DATEDIFF(day,[WeekStart],[WeekEnd]) <= 6),
    CONSTRAINT [CK_WeeklyReports_FileSize] CHECK ([FileSize] > 0 AND [FileSize] <= 10485760 AND DATALENGTH([FileContent])=[FileSize]),
    CONSTRAINT [FK_WeeklyReports_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_WeeklyReports_Users_StudentUserId] FOREIGN KEY ([StudentUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[MilestoneCriteria] (
    [Id] uniqueidentifier NOT NULL,
    [MilestoneId] uniqueidentifier NOT NULL,
    [Title] nvarchar(200) NOT NULL,
    [AcceptanceCriteria] nvarchar(250) NOT NULL,
    [Points] int NOT NULL,
    [IsDeleted] bit NOT NULL DEFAULT CAST(0 AS bit),
    [DefinitionChangedAt] datetimeoffset NULL,
    [DeadlineAt] datetimeoffset NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_MilestoneCriteria] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_MilestoneCriteria_Points] CHECK ([Points] BETWEEN 1 AND 100),
    CONSTRAINT [FK_MilestoneCriteria_Milestones_MilestoneId] FOREIGN KEY ([MilestoneId]) REFERENCES [dbo].[Milestones] ([Id])
);

CREATE TABLE [dbo].[MilestoneSubmissions] (
    [Id] uniqueidentifier NOT NULL,
    [MilestoneId] uniqueidentifier NOT NULL,
    [SubmittedByStudentUserId] uniqueidentifier NOT NULL,
    [ResultSummary] nvarchar(4000) NOT NULL,
    [DocumentReference] nvarchar(1000) NULL,
    [SubmittedAt] datetimeoffset NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_MilestoneSubmissions] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_MilestoneSubmissions_Milestones_MilestoneId] FOREIGN KEY ([MilestoneId]) REFERENCES [dbo].[Milestones] ([Id]),
    CONSTRAINT [FK_MilestoneSubmissions_Users_SubmittedByStudentUserId] FOREIGN KEY ([SubmittedByStudentUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[ProgressUpdates] (
    [Id] uniqueidentifier NOT NULL,
    [MilestoneId] uniqueidentifier NOT NULL,
    [StudentUserId] uniqueidentifier NOT NULL,
    [PercentComplete] int NOT NULL,
    [WorkDone] nvarchar(4000) NOT NULL,
    [Note] nvarchar(2000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ProgressUpdates] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_ProgressUpdate_Percent] CHECK ([PercentComplete] BETWEEN 0 AND 100),
    CONSTRAINT [FK_ProgressUpdates_Milestones_MilestoneId] FOREIGN KEY ([MilestoneId]) REFERENCES [dbo].[Milestones] ([Id]),
    CONSTRAINT [FK_ProgressUpdates_Users_StudentUserId] FOREIGN KEY ([StudentUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[CodeAnalysisReports] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [RepositoryLinkId] uniqueidentifier NOT NULL,
    [Status] nvarchar(32) NOT NULL,
    [CodeQuality] nvarchar(2000) NULL,
    [Complexity] nvarchar(2000) NULL,
    [Maintainability] nvarchar(2000) NULL,
    [PotentialIssuesJson] nvarchar(max) NULL,
    [SecurityIssuesJson] nvarchar(max) NULL,
    [RecommendationsJson] nvarchar(max) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_CodeAnalysisReports] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_CodeAnalysisReports_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_CodeAnalysisReports_Repositories_RepositoryLinkId] FOREIGN KEY ([RepositoryLinkId]) REFERENCES [dbo].[Repositories] ([Id])
);

CREATE TABLE [dbo].[CodeAnalysisRuns] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [RepositoryLinkId] uniqueidentifier NOT NULL,
    [RequestedByUserId] uniqueidentifier NOT NULL,
    [Branch] nvarchar(200) NOT NULL,
    [CommitSha] nvarchar(40) NOT NULL,
    [Scope] nvarchar(30) NOT NULL,
    [ModelName] nvarchar(100) NOT NULL,
    [Status] nvarchar(24) NOT NULL,
    [Summary] nvarchar(4000) NOT NULL,
    [DevelopmentWork] nvarchar(4000) NOT NULL,
    [AnalyzedPathsJson] nvarchar(max) NOT NULL,
    [SkippedFiles] int NOT NULL,
    [ErrorMessage] nvarchar(1000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [StartedAt] datetimeoffset NULL,
    [CompletedAt] datetimeoffset NULL,
    CONSTRAINT [PK_CodeAnalysisRuns] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_CodeAnalysisRuns_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_CodeAnalysisRuns_Repositories_RepositoryLinkId] FOREIGN KEY ([RepositoryLinkId]) REFERENCES [dbo].[Repositories] ([Id]),
    CONSTRAINT [FK_CodeAnalysisRuns_Users_RequestedByUserId] FOREIGN KEY ([RequestedByUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[GitProgressRuns] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [RepositoryLinkId] uniqueidentifier NOT NULL,
    [RequestedByUserId] uniqueidentifier NOT NULL,
    [BaseSha] nvarchar(40) NOT NULL,
    [HeadSha] nvarchar(40) NOT NULL,
    [ModelName] nvarchar(100) NOT NULL,
    [Status] nvarchar(24) NOT NULL,
    [TotalCommits] int NOT NULL,
    [TotalFiles] int NOT NULL,
    [Additions] int NOT NULL,
    [Deletions] int NOT NULL,
    [SentFiles] int NOT NULL,
    [PartialCoverage] bit NOT NULL,
    [Summary] nvarchar(4000) NOT NULL,
    [FilesJson] nvarchar(max) NOT NULL,
    [EvidenceJson] nvarchar(max) NOT NULL,
    [ErrorMessage] nvarchar(1000) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [StartedAt] datetimeoffset NULL,
    [CompletedAt] datetimeoffset NULL,
    CONSTRAINT [PK_GitProgressRuns] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_GitProgressRuns_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_GitProgressRuns_Repositories_RepositoryLinkId] FOREIGN KEY ([RepositoryLinkId]) REFERENCES [dbo].[Repositories] ([Id]),
    CONSTRAINT [FK_GitProgressRuns_Users_RequestedByUserId] FOREIGN KEY ([RequestedByUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[MilestoneCriterionComments] (
    [Id] uniqueidentifier NOT NULL,
    [CriterionId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [ActorName] nvarchar(200) NOT NULL,
    [Text] nvarchar(1000) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_MilestoneCriterionComments] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_MilestoneCriterionComments_MilestoneCriteria_CriterionId] FOREIGN KEY ([CriterionId]) REFERENCES [dbo].[MilestoneCriteria] ([Id])
);

CREATE TABLE [dbo].[ProjectEvaluations] (
    [Id] uniqueidentifier NOT NULL,
    [SubmissionId] uniqueidentifier NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [LecturerUserId] uniqueidentifier NOT NULL,
    [MilestoneId] uniqueidentifier NULL,
    [Feedback] nvarchar(4000) NULL,
    [IsApproved] bit NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_ProjectEvaluations] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_ProjectEvaluations_MilestoneSubmissions_SubmissionId] FOREIGN KEY ([SubmissionId]) REFERENCES [dbo].[MilestoneSubmissions] ([Id]),
    CONSTRAINT [FK_ProjectEvaluations_Milestones_MilestoneId] FOREIGN KEY ([MilestoneId]) REFERENCES [dbo].[Milestones] ([Id]),
    CONSTRAINT [FK_ProjectEvaluations_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_ProjectEvaluations_Users_LecturerUserId] FOREIGN KEY ([LecturerUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[CodeAnalysisFindings] (
    [Id] uniqueidentifier NOT NULL,
    [RunId] uniqueidentifier NOT NULL,
    [Category] nvarchar(40) NOT NULL,
    [Severity] nvarchar(16) NOT NULL,
    [FilePath] nvarchar(1000) NOT NULL,
    [LineNumber] int NOT NULL,
    [Evidence] nvarchar(400) NOT NULL,
    [Explanation] nvarchar(3000) NOT NULL,
    [Recommendation] nvarchar(3000) NOT NULL,
    [Fingerprint] nvarchar(64) NOT NULL,
    CONSTRAINT [PK_CodeAnalysisFindings] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_CodeAnalysisFindings_CodeAnalysisRuns_RunId] FOREIGN KEY ([RunId]) REFERENCES [dbo].[CodeAnalysisRuns] ([Id]) ON DELETE CASCADE
);

CREATE TABLE [dbo].[CodeAnalysisReviews] (
    [Id] uniqueidentifier NOT NULL,
    [RunId] uniqueidentifier NOT NULL,
    [LecturerUserId] uniqueidentifier NOT NULL,
    [Comment] nvarchar(2000) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_CodeAnalysisReviews] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_CodeAnalysisReviews_CodeAnalysisRuns_RunId] FOREIGN KEY ([RunId]) REFERENCES [dbo].[CodeAnalysisRuns] ([Id]) ON DELETE CASCADE,
    CONSTRAINT [FK_CodeAnalysisReviews_Users_LecturerUserId] FOREIGN KEY ([LecturerUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[GitProgressSchedules] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [RepositoryLinkId] uniqueidentifier NOT NULL,
    [RequestedByUserId] uniqueidentifier NOT NULL,
    [ScheduledAt] datetimeoffset NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [Mode] nvarchar(8) NOT NULL,
    [IntervalMinutes] int NOT NULL,
    [LastCheckedAt] datetimeoffset NULL,
    [LastOutcome] nvarchar(24) NOT NULL,
    [Status] nvarchar(24) NOT NULL,
    [SourceRunId] uniqueidentifier NULL,
    [GitProgressRunId] uniqueidentifier NULL,
    [BaseSha] nvarchar(40) NOT NULL,
    [HeadSha] nvarchar(40) NOT NULL,
    [Branch] nvarchar(200) NOT NULL,
    [Message] nvarchar(1000) NOT NULL,
    [FinishedAt] datetimeoffset NULL,
    [LeaseUntil] datetimeoffset NULL,
    [ConcurrencyStamp] uniqueidentifier NOT NULL,
    CONSTRAINT [PK_GitProgressSchedules] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_GitProgressSchedules_Interval] CHECK ([IntervalMinutes]=0),
    CONSTRAINT [CK_GitProgressSchedules_Mode] CHECK ([Mode]='ONCE'),
    CONSTRAINT [CK_GitProgressSchedules_Status] CHECK ([Status] IN ('PENDING','DISPATCHING','QUEUED','COMPLETED','NO_CHANGES','FAILED','CANCELLED')),
    CONSTRAINT [FK_GitProgressSchedules_GitProgressRuns_GitProgressRunId] FOREIGN KEY ([GitProgressRunId]) REFERENCES [dbo].[GitProgressRuns] ([Id]),
    CONSTRAINT [FK_GitProgressSchedules_GitProgressRuns_SourceRunId] FOREIGN KEY ([SourceRunId]) REFERENCES [dbo].[GitProgressRuns] ([Id]),
    CONSTRAINT [FK_GitProgressSchedules_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_GitProgressSchedules_Repositories_RepositoryLinkId] FOREIGN KEY ([RepositoryLinkId]) REFERENCES [dbo].[Repositories] ([Id]),
    CONSTRAINT [FK_GitProgressSchedules_Users_RequestedByUserId] FOREIGN KEY ([RequestedByUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[GuidanceSessions] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [CreatedByUserId] uniqueidentifier NOT NULL,
    [MeetingAt] datetimeoffset NOT NULL,
    [Title] nvarchar(200) NOT NULL,
    [WeeklyReportId] uniqueidentifier NULL,
    [NextActionDeadlineAt] datetimeoffset NULL,
    [Summary] nvarchar(4000) NOT NULL,
    [Feedback] nvarchar(4000) NOT NULL,
    [NextActions] nvarchar(4000) NOT NULL,
    [LecturerConfirmedAt] datetimeoffset NULL,
    [MilestoneId] uniqueidentifier NULL,
    [GitProgressRunId] uniqueidentifier NULL,
    [NextCriterionId] uniqueidentifier NULL,
    [Questions] nvarchar(4000) NOT NULL,
    [ReviewStatus] nvarchar(24) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_GuidanceSessions] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_GuidanceSessions_ReviewStatus] CHECK ([ReviewStatus] IN ('PENDING','CONFIRMED','CHANGES_REQUESTED')),
    CONSTRAINT [FK_GuidanceSessions_GitProgressRuns_GitProgressRunId] FOREIGN KEY ([GitProgressRunId]) REFERENCES [dbo].[GitProgressRuns] ([Id]),
    CONSTRAINT [FK_GuidanceSessions_MilestoneCriteria_NextCriterionId] FOREIGN KEY ([NextCriterionId]) REFERENCES [dbo].[MilestoneCriteria] ([Id]),
    CONSTRAINT [FK_GuidanceSessions_Milestones_MilestoneId] FOREIGN KEY ([MilestoneId]) REFERENCES [dbo].[Milestones] ([Id]),
    CONSTRAINT [FK_GuidanceSessions_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_GuidanceSessions_Users_CreatedByUserId] FOREIGN KEY ([CreatedByUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[MilestoneCriterionAssessments] (
    [Id] uniqueidentifier NOT NULL,
    [CriterionId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [GitProgressRunId] uniqueidentifier NULL,
    [Source] nvarchar(8) NOT NULL,
    [Outcome] nvarchar(8) NOT NULL,
    [Note] nvarchar(1000) NULL,
    [EvidenceJson] nvarchar(max) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [UpdatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_MilestoneCriterionAssessments] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_MilestoneCriterionAssessments_Outcome] CHECK ([Outcome] IN ('full','partial','missing')),
    CONSTRAINT [CK_MilestoneCriterionAssessments_Source] CHECK ([Source] IN ('AI','REVIEW')),
    CONSTRAINT [FK_MilestoneCriterionAssessments_GitProgressRuns_GitProgressRunId] FOREIGN KEY ([GitProgressRunId]) REFERENCES [dbo].[GitProgressRuns] ([Id]),
    CONSTRAINT [FK_MilestoneCriterionAssessments_MilestoneCriteria_CriterionId] FOREIGN KEY ([CriterionId]) REFERENCES [dbo].[MilestoneCriteria] ([Id]),
    CONSTRAINT [FK_MilestoneCriterionAssessments_Users_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [dbo].[Users] ([Id])
);

CREATE TABLE [dbo].[WordComparisonHistories] (
    [Id] uniqueidentifier NOT NULL,
    [ProjectId] uniqueidentifier NOT NULL,
    [WeeklyReportId] uniqueidentifier NULL,
    [GitProgressRunId] uniqueidentifier NOT NULL,
    [ActorUserId] uniqueidentifier NOT NULL,
    [ActorName] nvarchar(200) NOT NULL,
    [FileName] nvarchar(180) NOT NULL,
    [Title] nvarchar(200) NOT NULL DEFAULT N'',
    [FileHash] nvarchar(64) NOT NULL,
    [BaseSha] nvarchar(64) NOT NULL,
    [HeadSha] nvarchar(64) NOT NULL,
    [ModelName] nvarchar(200) NOT NULL,
    [RuleVersion] nvarchar(100) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [CompletedAt] datetimeoffset NOT NULL,
    [Score] decimal(5,2) NOT NULL,
    [Full] int NOT NULL,
    [Partial] int NOT NULL,
    [Missing] int NOT NULL,
    [SelectionJson] nvarchar(max) NOT NULL,
    [ResultJson] nvarchar(max) NOT NULL,
    CONSTRAINT [PK_WordComparisonHistories] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_WordComparisonHistories_Full] CHECK ([Full]>=0),
    CONSTRAINT [CK_WordComparisonHistories_Missing] CHECK ([Missing]>=0),
    CONSTRAINT [CK_WordComparisonHistories_Partial] CHECK ([Partial]>=0),
    CONSTRAINT [CK_WordComparisonHistories_Score] CHECK ([Score] BETWEEN 0 AND 100),
    CONSTRAINT [FK_WordComparisonHistories_GitProgressRuns_GitProgressRunId] FOREIGN KEY ([GitProgressRunId]) REFERENCES [dbo].[GitProgressRuns] ([Id]),
    CONSTRAINT [FK_WordComparisonHistories_Projects_ProjectId] FOREIGN KEY ([ProjectId]) REFERENCES [dbo].[Projects] ([Id]),
    CONSTRAINT [FK_WordComparisonHistories_Users_ActorUserId] FOREIGN KEY ([ActorUserId]) REFERENCES [dbo].[Users] ([Id]),
    CONSTRAINT [FK_WordComparisonHistories_WeeklyReports_WeeklyReportId] FOREIGN KEY ([WeeklyReportId]) REFERENCES [dbo].[WeeklyReports] ([Id])
);

CREATE TABLE [dbo].[WordComparisonAnnotations] (
    [ComparisonId] uniqueidentifier NOT NULL,
    [SourceKind] nvarchar(16) NOT NULL DEFAULT N'unknown',
    [Text] nvarchar(4000) NOT NULL DEFAULT N'',
    [ActorUserId] uniqueidentifier NULL,
    [ActorName] nvarchar(200) NOT NULL DEFAULT N'',
    [UpdatedAt] datetimeoffset NULL,
    [Version] uniqueidentifier NOT NULL DEFAULT (NEWID()),
    CONSTRAINT [PK_WordComparisonAnnotations] PRIMARY KEY ([ComparisonId]),
    CONSTRAINT [FK_WordComparisonAnnotations_WordComparisonHistories_ComparisonId] FOREIGN KEY ([ComparisonId]) REFERENCES [dbo].[WordComparisonHistories] ([Id]) ON DELETE CASCADE
);

IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'CreatedAt', N'Name', N'UpdatedAt') AND [object_id] = OBJECT_ID(N'[dbo].[Roles]'))
    SET IDENTITY_INSERT [dbo].[Roles] ON;
INSERT INTO [dbo].[Roles] ([Id], [CreatedAt], [Name], [UpdatedAt])
VALUES ('11111111-1111-4111-8111-111111111111', '2026-01-01T00:00:00.0000000+00:00', N'Student', '2026-01-01T00:00:00.0000000+00:00'),
('22222222-2222-4222-8222-222222222222', '2026-01-01T00:00:00.0000000+00:00', N'Lecturer', '2026-01-01T00:00:00.0000000+00:00'),
('33333333-3333-4333-8333-333333333333', '2026-01-01T00:00:00.0000000+00:00', N'Admin', '2026-01-01T00:00:00.0000000+00:00');
IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'CreatedAt', N'Name', N'UpdatedAt') AND [object_id] = OBJECT_ID(N'[dbo].[Roles]'))
    SET IDENTITY_INSERT [dbo].[Roles] OFF;

IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'MigrationId', N'ProductVersion') AND [object_id] = OBJECT_ID(N'[dbo].[__EFMigrationsHistory]'))
    SET IDENTITY_INSERT [dbo].[__EFMigrationsHistory] ON;
INSERT INTO [dbo].[__EFMigrationsHistory] ([MigrationId], [ProductVersion])
VALUES (N'20261008025923_InitialAuth', N'10.0.10'),
(N'20261008034714_UserManagementV04Schema', N'10.0.10'),
(N'20261008074743_TopicManagementV05', N'10.0.10'),
(N'20261106073736_V011AiCodeAnalysis', N'10.0.10'),
(N'20261106112402_V011GitProgressAnalysis', N'10.0.10');
IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'MigrationId', N'ProductVersion') AND [object_id] = OBJECT_ID(N'[dbo].[__EFMigrationsHistory]'))
    SET IDENTITY_INSERT [dbo].[__EFMigrationsHistory] OFF;

CREATE INDEX [IX_AdminSettingsHistory_CreatedAt] ON [dbo].[AdminSettingsHistory] ([CreatedAt]);

CREATE INDEX [IX_AuditEntries_ActorUserId] ON [dbo].[AuditEntries] ([ActorUserId]);

CREATE INDEX [IX_AuditEntries_EntityName_EntityId_CreatedAt] ON [dbo].[AuditEntries] ([EntityName], [EntityId], [CreatedAt]);

CREATE INDEX [IX_AdminAutomationRuns_StartedAt] ON [dbo].[AutomationRuns] ([StartedAt] DESC);

CREATE INDEX [IX_AutomationRuns_JobName_StartedAt] ON [dbo].[AutomationRuns] ([JobName], [StartedAt]);

CREATE INDEX [IX_CodeAnalysisFindings_RunId_Fingerprint] ON [dbo].[CodeAnalysisFindings] ([RunId], [Fingerprint]);

CREATE INDEX [IX_CodeAnalysisReports_ProjectId_CreatedAt] ON [dbo].[CodeAnalysisReports] ([ProjectId], [CreatedAt]);

CREATE INDEX [IX_CodeAnalysisReports_RepositoryLinkId] ON [dbo].[CodeAnalysisReports] ([RepositoryLinkId]);

CREATE INDEX [IX_CodeAnalysisReviews_LecturerUserId] ON [dbo].[CodeAnalysisReviews] ([LecturerUserId]);

CREATE INDEX [IX_CodeAnalysisReviews_RunId_CreatedAt] ON [dbo].[CodeAnalysisReviews] ([RunId], [CreatedAt]);

CREATE INDEX [IX_CodeAnalysisRuns_ProjectId_CreatedAt] ON [dbo].[CodeAnalysisRuns] ([ProjectId], [CreatedAt]);

CREATE UNIQUE INDEX [IX_CodeAnalysisRuns_RepositoryLinkId_CommitSha_Scope_ModelName] ON [dbo].[CodeAnalysisRuns] ([RepositoryLinkId], [CommitSha], [Scope], [ModelName]);

CREATE INDEX [IX_CodeAnalysisRuns_RequestedByUserId] ON [dbo].[CodeAnalysisRuns] ([RequestedByUserId]);

CREATE INDEX [IX_GitProgressRuns_ProjectId_CreatedAt] ON [dbo].[GitProgressRuns] ([ProjectId], [CreatedAt]);

CREATE UNIQUE INDEX [IX_GitProgressRuns_RepositoryLinkId_BaseSha_HeadSha_ModelName] ON [dbo].[GitProgressRuns] ([RepositoryLinkId], [BaseSha], [HeadSha], [ModelName]);

CREATE INDEX [IX_GitProgressRuns_RequestedByUserId] ON [dbo].[GitProgressRuns] ([RequestedByUserId]);

CREATE INDEX [IX_GitProgressSchedules_GitProgressRunId] ON [dbo].[GitProgressSchedules] ([GitProgressRunId]);

CREATE INDEX [IX_GitProgressSchedules_ProjectId_CreatedAt] ON [dbo].[GitProgressSchedules] ([ProjectId], [CreatedAt]);

CREATE UNIQUE INDEX [IX_GitProgressSchedules_ProjectId_RepositoryLinkId_Mode] ON [dbo].[GitProgressSchedules] ([ProjectId], [RepositoryLinkId], [Mode]) WHERE [Status] IN ('PENDING','DISPATCHING','QUEUED');

CREATE INDEX [IX_GitProgressSchedules_RepositoryLinkId] ON [dbo].[GitProgressSchedules] ([RepositoryLinkId]);

CREATE INDEX [IX_GitProgressSchedules_RequestedByUserId] ON [dbo].[GitProgressSchedules] ([RequestedByUserId]);

CREATE INDEX [IX_GitProgressSchedules_SourceRunId] ON [dbo].[GitProgressSchedules] ([SourceRunId]);

CREATE INDEX [IX_GitProgressSchedules_Status_ScheduledAt] ON [dbo].[GitProgressSchedules] ([Status], [ScheduledAt]);

CREATE INDEX [IX_GuidanceSessions_CreatedByUserId] ON [dbo].[GuidanceSessions] ([CreatedByUserId]);

CREATE INDEX [IX_GuidanceSessions_GitProgressRunId] ON [dbo].[GuidanceSessions] ([GitProgressRunId]);

CREATE INDEX [IX_GuidanceSessions_MilestoneId] ON [dbo].[GuidanceSessions] ([MilestoneId]);

CREATE INDEX [IX_GuidanceSessions_NextCriterionId] ON [dbo].[GuidanceSessions] ([NextCriterionId]);

CREATE INDEX [IX_GuidanceSessions_ProjectId_MeetingAt] ON [dbo].[GuidanceSessions] ([ProjectId], [MeetingAt]);

CREATE UNIQUE INDEX [IX_LecturerCapacities_LecturerUserId_RegistrationPeriodId] ON [dbo].[LecturerCapacities] ([LecturerUserId], [RegistrationPeriodId]);

CREATE INDEX [IX_LecturerCapacities_RegistrationPeriodId] ON [dbo].[LecturerCapacities] ([RegistrationPeriodId]);

CREATE INDEX [IX_LecturerRequests_LecturerUserId_RegistrationPeriodId_Status] ON [dbo].[LecturerRequests] ([LecturerUserId], [RegistrationPeriodId], [Status]);

CREATE INDEX [IX_LecturerRequests_RegistrationPeriodId] ON [dbo].[LecturerRequests] ([RegistrationPeriodId]);

CREATE INDEX [IX_LecturerRequests_StudentUserId_RegistrationPeriodId_Status] ON [dbo].[LecturerRequests] ([StudentUserId], [RegistrationPeriodId], [Status]);

CREATE INDEX [IX_LecturerRequests_TopicId] ON [dbo].[LecturerRequests] ([TopicId]);

CREATE UNIQUE INDEX [UX_LecturerRequests_OneAcceptedPerStudent] ON [dbo].[LecturerRequests] ([StudentUserId]) WHERE [Status] = 'ACCEPTED';

CREATE UNIQUE INDEX [UX_LecturerRequests_OnePendingPerStudentLecturerTopicPeriod] ON [dbo].[LecturerRequests] ([StudentUserId], [LecturerUserId], [TopicId], [RegistrationPeriodId]) WHERE [Status] = 'PENDING';

CREATE UNIQUE INDEX [IX_Lecturers_UserId] ON [dbo].[Lecturers] ([UserId]);

CREATE INDEX [IX_MilestoneCriteria_MilestoneId] ON [dbo].[MilestoneCriteria] ([MilestoneId]);

CREATE INDEX [IX_MilestoneCriterionAssessments_ActorUserId] ON [dbo].[MilestoneCriterionAssessments] ([ActorUserId]);

CREATE INDEX [IX_MilestoneCriterionAssessments_CriterionId_CreatedAt] ON [dbo].[MilestoneCriterionAssessments] ([CriterionId], [CreatedAt] DESC);

CREATE INDEX [IX_MilestoneCriterionAssessments_GitProgressRunId] ON [dbo].[MilestoneCriterionAssessments] ([GitProgressRunId]);

CREATE INDEX [IX_MilestoneCriterionComments_CriterionId_CreatedAt] ON [dbo].[MilestoneCriterionComments] ([CriterionId], [CreatedAt]);

CREATE INDEX [IX_Milestones_ProjectId_DeadlineAt] ON [dbo].[Milestones] ([ProjectId], [DeadlineAt]);

CREATE INDEX [IX_MilestoneSubmissions_MilestoneId_SubmittedAt] ON [dbo].[MilestoneSubmissions] ([MilestoneId], [SubmittedAt]);

CREATE INDEX [IX_MilestoneSubmissions_SubmittedByStudentUserId] ON [dbo].[MilestoneSubmissions] ([SubmittedByStudentUserId]);

CREATE INDEX [IX_Notifications_RecipientUserId_IsRead_CreatedAt] ON [dbo].[Notifications] ([RecipientUserId], [IsRead], [CreatedAt]);

CREATE UNIQUE INDEX [UX_V08_Notifications_EventKey] ON [dbo].[Notifications] ([RecipientUserId], [Type]) WHERE [Type] >= N'V08:' AND [Type] < N'V09:';

CREATE INDEX [IX_ProgressUpdates_MilestoneId_CreatedAt] ON [dbo].[ProgressUpdates] ([MilestoneId], [CreatedAt]);

CREATE INDEX [IX_ProgressUpdates_StudentUserId] ON [dbo].[ProgressUpdates] ([StudentUserId]);

CREATE INDEX [IX_ProjectEvaluations_LecturerUserId] ON [dbo].[ProjectEvaluations] ([LecturerUserId]);

CREATE INDEX [IX_ProjectEvaluations_MilestoneId] ON [dbo].[ProjectEvaluations] ([MilestoneId]);

CREATE INDEX [IX_ProjectEvaluations_ProjectId_CreatedAt] ON [dbo].[ProjectEvaluations] ([ProjectId], [CreatedAt]);

CREATE INDEX [IX_ProjectEvaluations_SubmissionId] ON [dbo].[ProjectEvaluations] ([SubmissionId]);

CREATE UNIQUE INDEX [IX_Projects_AcceptedLecturerRequestId] ON [dbo].[Projects] ([AcceptedLecturerRequestId]) WHERE [AcceptedLecturerRequestId] IS NOT NULL;

CREATE INDEX [IX_Projects_LecturerUserId] ON [dbo].[Projects] ([LecturerUserId]);

CREATE INDEX [IX_Projects_RegistrationPeriodId] ON [dbo].[Projects] ([RegistrationPeriodId]);

CREATE INDEX [IX_Projects_StudentUserId_RegistrationPeriodId] ON [dbo].[Projects] ([StudentUserId], [RegistrationPeriodId]);

CREATE UNIQUE INDEX [UX_Projects_OneActiveProjectPerStudent] ON [dbo].[Projects] ([StudentUserId]) WHERE [Status] <> 'CANCELLED';

CREATE UNIQUE INDEX [UX_Projects_OneActiveProjectPerTopic] ON [dbo].[Projects] ([TopicId]) WHERE [Status] <> 'CANCELLED';

CREATE INDEX [IX_Repositories_ProjectId] ON [dbo].[Repositories] ([ProjectId]);

CREATE UNIQUE INDEX [UX_Repositories_Project_Url] ON [dbo].[Repositories] ([ProjectId], [RepositoryUrl]);

CREATE UNIQUE INDEX [IX_Roles_Name] ON [dbo].[Roles] ([Name]);

CREATE UNIQUE INDEX [IX_Students_StudentCode] ON [dbo].[Students] ([StudentCode]);

CREATE UNIQUE INDEX [IX_Students_UserId] ON [dbo].[Students] ([UserId]);

CREATE INDEX [IX_AdminSystemErrors_CreatedAt] ON [dbo].[SystemErrors] ([CreatedAt] DESC);

CREATE UNIQUE INDEX [IX_SystemSettings_Key] ON [dbo].[SystemSettings] ([Key]);

CREATE INDEX [IX_TopicRegistrations_RegistrationPeriodId] ON [dbo].[TopicRegistrations] ([RegistrationPeriodId]);

CREATE INDEX [IX_TopicRegistrations_StudentUserId_RegistrationPeriodId_Status] ON [dbo].[TopicRegistrations] ([StudentUserId], [RegistrationPeriodId], [Status]);

CREATE UNIQUE INDEX [IX_TopicRegistrations_StudentUserId_TopicId] ON [dbo].[TopicRegistrations] ([StudentUserId], [TopicId]) WHERE [Status] IN ('PENDING','ACCEPTED');

CREATE INDEX [IX_TopicRegistrations_TopicId] ON [dbo].[TopicRegistrations] ([TopicId]);

CREATE INDEX [IX_Topics_ProposedByUserId] ON [dbo].[Topics] ([ProposedByUserId]);

CREATE INDEX [IX_Topics_Status_IsRegistrationOpen] ON [dbo].[Topics] ([Status], [IsRegistrationOpen]);

CREATE INDEX [IX_TopicStateHistories_ActorUserId] ON [dbo].[TopicStateHistories] ([ActorUserId]);

CREATE INDEX [IX_TopicStateHistories_TopicId_CreatedAt] ON [dbo].[TopicStateHistories] ([TopicId], [CreatedAt]);

CREATE UNIQUE INDEX [IX_Users_Email] ON [dbo].[Users] ([Email]);

CREATE INDEX [IX_Users_RoleId] ON [dbo].[Users] ([RoleId]);

CREATE INDEX [IX_WeeklyReports_ProjectId_CreatedAt] ON [dbo].[WeeklyReports] ([ProjectId], [CreatedAt]);

CREATE INDEX [IX_WeeklyReports_StudentUserId] ON [dbo].[WeeklyReports] ([StudentUserId]);

CREATE INDEX [IX_WordComparisonHistories_ActorUserId] ON [dbo].[WordComparisonHistories] ([ActorUserId]);

CREATE INDEX [IX_WordComparisonHistories_GitProgressRunId] ON [dbo].[WordComparisonHistories] ([GitProgressRunId]);

CREATE INDEX [IX_WordComparisonHistories_ProjectId_CompletedAt] ON [dbo].[WordComparisonHistories] ([ProjectId], [CompletedAt] DESC);

CREATE INDEX [IX_WordComparisonHistories_WeeklyReportId_CompletedAt] ON [dbo].[WordComparisonHistories] ([WeeklyReportId], [CompletedAt] DESC);

-- Required worker controls only. No fake runs, errors, reviews, users or projects.
INSERT INTO dbo.AdminAutomationJobs
    (Id, Enabled, NextCheckAt, LastOutcome, [Version], LeaseVersion)
SELECT v.Id, 1, TODATETIMEOFFSET(SYSUTCDATETIME(), '+00:00'), N'', NEWID(), NEWID()
FROM (VALUES (N'notifications'),(N'git-schedules'),(N'assessments')) AS v(Id);

-- Ensure all expected tables and required foundation rows exist before committing.
IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NULL THROW 51983, N'Missing table: __EFMigrationsHistory', 1;
IF OBJECT_ID(N'dbo.AdminAuditDetails', N'U') IS NULL THROW 51983, N'Missing table: AdminAuditDetails', 1;
IF OBJECT_ID(N'dbo.AdminAutomationJobs', N'U') IS NULL THROW 51983, N'Missing table: AdminAutomationJobs', 1;
IF OBJECT_ID(N'dbo.AdminAutomationRunDetails', N'U') IS NULL THROW 51983, N'Missing table: AdminAutomationRunDetails', 1;
IF OBJECT_ID(N'dbo.AdminErrorCases', N'U') IS NULL THROW 51983, N'Missing table: AdminErrorCases', 1;
IF OBJECT_ID(N'dbo.AdminSettingsHistory', N'U') IS NULL THROW 51983, N'Missing table: AdminSettingsHistory', 1;
IF OBJECT_ID(N'dbo.AuditEntries', N'U') IS NULL THROW 51983, N'Missing table: AuditEntries', 1;
IF OBJECT_ID(N'dbo.AutomationRuns', N'U') IS NULL THROW 51983, N'Missing table: AutomationRuns', 1;
IF OBJECT_ID(N'dbo.CodeAnalysisFindings', N'U') IS NULL THROW 51983, N'Missing table: CodeAnalysisFindings', 1;
IF OBJECT_ID(N'dbo.CodeAnalysisReports', N'U') IS NULL THROW 51983, N'Missing table: CodeAnalysisReports', 1;
IF OBJECT_ID(N'dbo.CodeAnalysisReviews', N'U') IS NULL THROW 51983, N'Missing table: CodeAnalysisReviews', 1;
IF OBJECT_ID(N'dbo.CodeAnalysisRuns', N'U') IS NULL THROW 51983, N'Missing table: CodeAnalysisRuns', 1;
IF OBJECT_ID(N'dbo.GitProgressRuns', N'U') IS NULL THROW 51983, N'Missing table: GitProgressRuns', 1;
IF OBJECT_ID(N'dbo.GitProgressSchedules', N'U') IS NULL THROW 51983, N'Missing table: GitProgressSchedules', 1;
IF OBJECT_ID(N'dbo.GuidanceSessions', N'U') IS NULL THROW 51983, N'Missing table: GuidanceSessions', 1;
IF OBJECT_ID(N'dbo.LecturerCapacities', N'U') IS NULL THROW 51983, N'Missing table: LecturerCapacities', 1;
IF OBJECT_ID(N'dbo.LecturerRequests', N'U') IS NULL THROW 51983, N'Missing table: LecturerRequests', 1;
IF OBJECT_ID(N'dbo.Lecturers', N'U') IS NULL THROW 51983, N'Missing table: Lecturers', 1;
IF OBJECT_ID(N'dbo.MilestoneCriteria', N'U') IS NULL THROW 51983, N'Missing table: MilestoneCriteria', 1;
IF OBJECT_ID(N'dbo.MilestoneCriterionAssessments', N'U') IS NULL THROW 51983, N'Missing table: MilestoneCriterionAssessments', 1;
IF OBJECT_ID(N'dbo.MilestoneCriterionComments', N'U') IS NULL THROW 51983, N'Missing table: MilestoneCriterionComments', 1;
IF OBJECT_ID(N'dbo.Milestones', N'U') IS NULL THROW 51983, N'Missing table: Milestones', 1;
IF OBJECT_ID(N'dbo.MilestoneSubmissions', N'U') IS NULL THROW 51983, N'Missing table: MilestoneSubmissions', 1;
IF OBJECT_ID(N'dbo.Notifications', N'U') IS NULL THROW 51983, N'Missing table: Notifications', 1;
IF OBJECT_ID(N'dbo.ProgressUpdates', N'U') IS NULL THROW 51983, N'Missing table: ProgressUpdates', 1;
IF OBJECT_ID(N'dbo.ProjectEvaluations', N'U') IS NULL THROW 51983, N'Missing table: ProjectEvaluations', 1;
IF OBJECT_ID(N'dbo.Projects', N'U') IS NULL THROW 51983, N'Missing table: Projects', 1;
IF OBJECT_ID(N'dbo.RegistrationPeriods', N'U') IS NULL THROW 51983, N'Missing table: RegistrationPeriods', 1;
IF OBJECT_ID(N'dbo.Repositories', N'U') IS NULL THROW 51983, N'Missing table: Repositories', 1;
IF OBJECT_ID(N'dbo.Roles', N'U') IS NULL THROW 51983, N'Missing table: Roles', 1;
IF OBJECT_ID(N'dbo.Students', N'U') IS NULL THROW 51983, N'Missing table: Students', 1;
IF OBJECT_ID(N'dbo.SystemErrors', N'U') IS NULL THROW 51983, N'Missing table: SystemErrors', 1;
IF OBJECT_ID(N'dbo.SystemSettings', N'U') IS NULL THROW 51983, N'Missing table: SystemSettings', 1;
IF OBJECT_ID(N'dbo.TopicRegistrations', N'U') IS NULL THROW 51983, N'Missing table: TopicRegistrations', 1;
IF OBJECT_ID(N'dbo.Topics', N'U') IS NULL THROW 51983, N'Missing table: Topics', 1;
IF OBJECT_ID(N'dbo.TopicStateHistories', N'U') IS NULL THROW 51983, N'Missing table: TopicStateHistories', 1;
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL THROW 51983, N'Missing table: Users', 1;
IF OBJECT_ID(N'dbo.WeeklyReports', N'U') IS NULL THROW 51983, N'Missing table: WeeklyReports', 1;
IF OBJECT_ID(N'dbo.WordComparisonAnnotations', N'U') IS NULL THROW 51983, N'Missing table: WordComparisonAnnotations', 1;
IF OBJECT_ID(N'dbo.WordComparisonHistories', N'U') IS NULL THROW 51983, N'Missing table: WordComparisonHistories', 1;
IF (SELECT COUNT(*) FROM dbo.Roles WHERE Name IN (N'Admin',N'Lecturer',N'Student')) <> 3
    THROW 51984, N'The three required roles were not installed.', 1;
IF (SELECT COUNT(*) FROM dbo.AdminAutomationJobs) <> 3
    THROW 51985, N'The three worker controls were not installed.', 1;
-- Verify this same transaction before committing the fresh schema.
DECLARE @Problems TABLE(Category nvarchar(40), ObjectName nvarchar(500), Detail nvarchar(2000));
DECLARE @Columns TABLE(TableName sysname,ColumnName sysname,TypeName sysname,MaxLength int NULL,[Precision] tinyint NULL,Scale tinyint NULL,IsNullable bit);
INSERT @Columns VALUES
(N'__EFMigrationsHistory',N'MigrationId',N'nvarchar',300,NULL,NULL,0),
(N'__EFMigrationsHistory',N'ProductVersion',N'nvarchar',64,NULL,NULL,0),
(N'AdminAuditDetails',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminAuditDetails',N'ActorName',N'nvarchar',400,NULL,NULL,0),
(N'AdminAuditDetails',N'AfterJson',N'nvarchar',-1,NULL,NULL,0),
(N'AdminAuditDetails',N'BeforeJson',N'nvarchar',-1,NULL,NULL,0),
(N'AdminAuditDetails',N'EntityLabel',N'nvarchar',600,NULL,NULL,0),
(N'AdminAutomationJobs',N'Id',N'nvarchar',80,NULL,NULL,0),
(N'AdminAutomationJobs',N'Enabled',N'bit',NULL,NULL,NULL,0),
(N'AdminAutomationJobs',N'LastCheckedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'AdminAutomationJobs',N'LastFinishedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'AdminAutomationJobs',N'LastOutcome',N'nvarchar',80,NULL,NULL,0),
(N'AdminAutomationJobs',N'LastStartedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'AdminAutomationJobs',N'LeaseOwner',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'AdminAutomationJobs',N'LeaseUntil',N'datetimeoffset',NULL,NULL,7,1),
(N'AdminAutomationJobs',N'LeaseVersion',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminAutomationJobs',N'NextCheckAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AdminAutomationJobs',N'Version',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminAutomationRunDetails',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminAutomationRunDetails',N'JobId',N'nvarchar',80,NULL,NULL,0),
(N'AdminAutomationRunDetails',N'LeaseOwner',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminAutomationRunDetails',N'Outcome',N'nvarchar',80,NULL,NULL,0),
(N'AdminAutomationRunDetails',N'Summary',N'nvarchar',2000,NULL,NULL,0),
(N'AdminErrorCases',N'Id',N'nvarchar',128,NULL,NULL,0),
(N'AdminErrorCases',N'ActorId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'AdminErrorCases',N'Note',N'nvarchar',4000,NULL,NULL,0),
(N'AdminErrorCases',N'Status',N'nvarchar',40,NULL,NULL,0),
(N'AdminErrorCases',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AdminErrorCases',N'Version',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminSettingsHistory',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminSettingsHistory',N'ActorId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AdminSettingsHistory',N'ActorName',N'nvarchar',400,NULL,NULL,0),
(N'AdminSettingsHistory',N'AfterJson',N'nvarchar',8000,NULL,NULL,0),
(N'AdminSettingsHistory',N'BeforeJson',N'nvarchar',8000,NULL,NULL,0),
(N'AdminSettingsHistory',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AdminSettingsHistory',N'Section',N'nvarchar',200,NULL,NULL,0),
(N'AdminSettingsHistory',N'Version',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AuditEntries',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AuditEntries',N'Action',N'nvarchar',400,NULL,NULL,0),
(N'AuditEntries',N'ActorUserId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'AuditEntries',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AuditEntries',N'EntityId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'AuditEntries',N'EntityName',N'nvarchar',400,NULL,NULL,0),
(N'AuditEntries',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AutomationRuns',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'AutomationRuns',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AutomationRuns',N'ErrorMessage',N'nvarchar',8000,NULL,NULL,1),
(N'AutomationRuns',N'FinishedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'AutomationRuns',N'JobName',N'nvarchar',400,NULL,NULL,0),
(N'AutomationRuns',N'StartedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'AutomationRuns',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'AutomationRuns',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'CodeAnalysisFindings',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisFindings',N'Category',N'nvarchar',80,NULL,NULL,0),
(N'CodeAnalysisFindings',N'Evidence',N'nvarchar',800,NULL,NULL,0),
(N'CodeAnalysisFindings',N'Explanation',N'nvarchar',6000,NULL,NULL,0),
(N'CodeAnalysisFindings',N'FilePath',N'nvarchar',2000,NULL,NULL,0),
(N'CodeAnalysisFindings',N'Fingerprint',N'nvarchar',128,NULL,NULL,0),
(N'CodeAnalysisFindings',N'LineNumber',N'int',NULL,NULL,NULL,0),
(N'CodeAnalysisFindings',N'Recommendation',N'nvarchar',6000,NULL,NULL,0),
(N'CodeAnalysisFindings',N'RunId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisFindings',N'Severity',N'nvarchar',32,NULL,NULL,0),
(N'CodeAnalysisReports',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisReports',N'CodeQuality',N'nvarchar',4000,NULL,NULL,1),
(N'CodeAnalysisReports',N'Complexity',N'nvarchar',4000,NULL,NULL,1),
(N'CodeAnalysisReports',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'CodeAnalysisReports',N'Maintainability',N'nvarchar',4000,NULL,NULL,1),
(N'CodeAnalysisReports',N'PotentialIssuesJson',N'nvarchar',-1,NULL,NULL,1),
(N'CodeAnalysisReports',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisReports',N'RecommendationsJson',N'nvarchar',-1,NULL,NULL,1),
(N'CodeAnalysisReports',N'RepositoryLinkId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisReports',N'SecurityIssuesJson',N'nvarchar',-1,NULL,NULL,1),
(N'CodeAnalysisReports',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'CodeAnalysisReports',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'CodeAnalysisReviews',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisReviews',N'Comment',N'nvarchar',4000,NULL,NULL,0),
(N'CodeAnalysisReviews',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'CodeAnalysisReviews',N'LecturerUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisReviews',N'RunId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisRuns',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisRuns',N'AnalyzedPathsJson',N'nvarchar',-1,NULL,NULL,0),
(N'CodeAnalysisRuns',N'Branch',N'nvarchar',400,NULL,NULL,0),
(N'CodeAnalysisRuns',N'CommitSha',N'nvarchar',80,NULL,NULL,0),
(N'CodeAnalysisRuns',N'CompletedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'CodeAnalysisRuns',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'CodeAnalysisRuns',N'DevelopmentWork',N'nvarchar',8000,NULL,NULL,0),
(N'CodeAnalysisRuns',N'ErrorMessage',N'nvarchar',2000,NULL,NULL,1),
(N'CodeAnalysisRuns',N'ModelName',N'nvarchar',200,NULL,NULL,0),
(N'CodeAnalysisRuns',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisRuns',N'RepositoryLinkId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisRuns',N'RequestedByUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'CodeAnalysisRuns',N'Scope',N'nvarchar',60,NULL,NULL,0),
(N'CodeAnalysisRuns',N'SkippedFiles',N'int',NULL,NULL,NULL,0),
(N'CodeAnalysisRuns',N'StartedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'CodeAnalysisRuns',N'Status',N'nvarchar',48,NULL,NULL,0),
(N'CodeAnalysisRuns',N'Summary',N'nvarchar',8000,NULL,NULL,0),
(N'GitProgressRuns',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'Additions',N'int',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'BaseSha',N'nvarchar',80,NULL,NULL,0),
(N'GitProgressRuns',N'CompletedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'GitProgressRuns',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'GitProgressRuns',N'Deletions',N'int',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'ErrorMessage',N'nvarchar',2000,NULL,NULL,1),
(N'GitProgressRuns',N'EvidenceJson',N'nvarchar',-1,NULL,NULL,0),
(N'GitProgressRuns',N'FilesJson',N'nvarchar',-1,NULL,NULL,0),
(N'GitProgressRuns',N'HeadSha',N'nvarchar',80,NULL,NULL,0),
(N'GitProgressRuns',N'ModelName',N'nvarchar',200,NULL,NULL,0),
(N'GitProgressRuns',N'PartialCoverage',N'bit',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'RepositoryLinkId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'RequestedByUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'SentFiles',N'int',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'StartedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'GitProgressRuns',N'Status',N'nvarchar',48,NULL,NULL,0),
(N'GitProgressRuns',N'Summary',N'nvarchar',8000,NULL,NULL,0),
(N'GitProgressRuns',N'TotalCommits',N'int',NULL,NULL,NULL,0),
(N'GitProgressRuns',N'TotalFiles',N'int',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'BaseSha',N'nvarchar',80,NULL,NULL,0),
(N'GitProgressSchedules',N'Branch',N'nvarchar',400,NULL,NULL,0),
(N'GitProgressSchedules',N'ConcurrencyStamp',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'GitProgressSchedules',N'FinishedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'GitProgressSchedules',N'GitProgressRunId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'GitProgressSchedules',N'HeadSha',N'nvarchar',80,NULL,NULL,0),
(N'GitProgressSchedules',N'IntervalMinutes',N'int',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'LastCheckedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'GitProgressSchedules',N'LastOutcome',N'nvarchar',48,NULL,NULL,0),
(N'GitProgressSchedules',N'LeaseUntil',N'datetimeoffset',NULL,NULL,7,1),
(N'GitProgressSchedules',N'Message',N'nvarchar',2000,NULL,NULL,0),
(N'GitProgressSchedules',N'Mode',N'nvarchar',16,NULL,NULL,0),
(N'GitProgressSchedules',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'RepositoryLinkId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'RequestedByUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GitProgressSchedules',N'ScheduledAt',N'datetimeoffset',NULL,NULL,7,0),
(N'GitProgressSchedules',N'SourceRunId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'GitProgressSchedules',N'Status',N'nvarchar',48,NULL,NULL,0),
(N'GuidanceSessions',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GuidanceSessions',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'GuidanceSessions',N'CreatedByUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GuidanceSessions',N'Feedback',N'nvarchar',8000,NULL,NULL,0),
(N'GuidanceSessions',N'GitProgressRunId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'GuidanceSessions',N'LecturerConfirmedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'GuidanceSessions',N'MeetingAt',N'datetimeoffset',NULL,NULL,7,0),
(N'GuidanceSessions',N'MilestoneId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'GuidanceSessions',N'NextActionDeadlineAt',N'datetimeoffset',NULL,NULL,7,1),
(N'GuidanceSessions',N'NextActions',N'nvarchar',8000,NULL,NULL,0),
(N'GuidanceSessions',N'NextCriterionId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'GuidanceSessions',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'GuidanceSessions',N'Questions',N'nvarchar',8000,NULL,NULL,0),
(N'GuidanceSessions',N'ReviewStatus',N'nvarchar',48,NULL,NULL,0),
(N'GuidanceSessions',N'Summary',N'nvarchar',8000,NULL,NULL,0),
(N'GuidanceSessions',N'Title',N'nvarchar',400,NULL,NULL,0),
(N'GuidanceSessions',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'GuidanceSessions',N'WeeklyReportId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'LecturerCapacities',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerCapacities',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'LecturerCapacities',N'CurrentStudents',N'int',NULL,NULL,NULL,0),
(N'LecturerCapacities',N'LecturerUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerCapacities',N'MaxStudents',N'int',NULL,NULL,NULL,0),
(N'LecturerCapacities',N'RegistrationPeriodId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerCapacities',N'RowVersion',N'timestamp',8,NULL,NULL,0),
(N'LecturerCapacities',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'LecturerRequests',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerRequests',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'LecturerRequests',N'DraftDescription',N'nvarchar',8000,NULL,NULL,1),
(N'LecturerRequests',N'DraftExpectedContent',N'nvarchar',4000,NULL,NULL,1),
(N'LecturerRequests',N'DraftObjective',N'nvarchar',4000,NULL,NULL,1),
(N'LecturerRequests',N'DraftProposedTechnology',N'nvarchar',2000,NULL,NULL,1),
(N'LecturerRequests',N'DraftTitle',N'nvarchar',600,NULL,NULL,1),
(N'LecturerRequests',N'IsCombined',N'bit',NULL,NULL,NULL,0),
(N'LecturerRequests',N'LecturerUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerRequests',N'RegistrationPeriodId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerRequests',N'RejectionReason',N'nvarchar',4000,NULL,NULL,1),
(N'LecturerRequests',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'LecturerRequests',N'StudentUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerRequests',N'TopicId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'LecturerRequests',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Lecturers',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Lecturers',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Lecturers',N'Specialty',N'nvarchar',600,NULL,NULL,1),
(N'Lecturers',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Lecturers',N'UserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriteria',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriteria',N'AcceptanceCriteria',N'nvarchar',500,NULL,NULL,0),
(N'MilestoneCriteria',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneCriteria',N'DeadlineAt',N'datetimeoffset',NULL,NULL,7,1),
(N'MilestoneCriteria',N'DefinitionChangedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'MilestoneCriteria',N'IsDeleted',N'bit',NULL,NULL,NULL,0),
(N'MilestoneCriteria',N'MilestoneId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriteria',N'Points',N'int',NULL,NULL,NULL,0),
(N'MilestoneCriteria',N'Title',N'nvarchar',400,NULL,NULL,0),
(N'MilestoneCriteria',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneCriterionAssessments',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriterionAssessments',N'ActorUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriterionAssessments',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneCriterionAssessments',N'CriterionId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriterionAssessments',N'EvidenceJson',N'nvarchar',-1,NULL,NULL,0),
(N'MilestoneCriterionAssessments',N'GitProgressRunId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'MilestoneCriterionAssessments',N'Note',N'nvarchar',2000,NULL,NULL,1),
(N'MilestoneCriterionAssessments',N'Outcome',N'nvarchar',16,NULL,NULL,0),
(N'MilestoneCriterionAssessments',N'Source',N'nvarchar',16,NULL,NULL,0),
(N'MilestoneCriterionAssessments',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneCriterionComments',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriterionComments',N'ActorName',N'nvarchar',400,NULL,NULL,0),
(N'MilestoneCriterionComments',N'ActorUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriterionComments',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneCriterionComments',N'CriterionId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneCriterionComments',N'Text',N'nvarchar',2000,NULL,NULL,0),
(N'MilestoneCriterionComments',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Milestones',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Milestones',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Milestones',N'DeadlineAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Milestones',N'Description',N'nvarchar',8000,NULL,NULL,1),
(N'Milestones',N'ExpectedResult',N'nvarchar',4000,NULL,NULL,1),
(N'Milestones',N'PercentComplete',N'int',NULL,NULL,NULL,0),
(N'Milestones',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Milestones',N'ProposalFeedback',N'nvarchar',4000,NULL,NULL,1),
(N'Milestones',N'ProposalStatus',N'nvarchar',64,NULL,NULL,0),
(N'Milestones',N'ProposedByStudent',N'bit',NULL,NULL,NULL,0),
(N'Milestones',N'StartAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Milestones',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'Milestones',N'Title',N'nvarchar',600,NULL,NULL,0),
(N'Milestones',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneSubmissions',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneSubmissions',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneSubmissions',N'DocumentReference',N'nvarchar',2000,NULL,NULL,1),
(N'MilestoneSubmissions',N'MilestoneId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneSubmissions',N'ResultSummary',N'nvarchar',8000,NULL,NULL,0),
(N'MilestoneSubmissions',N'SubmittedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'MilestoneSubmissions',N'SubmittedByStudentUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'MilestoneSubmissions',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Notifications',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Notifications',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Notifications',N'IsRead',N'bit',NULL,NULL,NULL,0),
(N'Notifications',N'Message',N'nvarchar',8000,NULL,NULL,0),
(N'Notifications',N'RecipientUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Notifications',N'Type',N'nvarchar',200,NULL,NULL,0),
(N'Notifications',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'ProgressUpdates',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'ProgressUpdates',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'ProgressUpdates',N'MilestoneId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'ProgressUpdates',N'Note',N'nvarchar',4000,NULL,NULL,1),
(N'ProgressUpdates',N'PercentComplete',N'int',NULL,NULL,NULL,0),
(N'ProgressUpdates',N'StudentUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'ProgressUpdates',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'ProgressUpdates',N'WorkDone',N'nvarchar',8000,NULL,NULL,0),
(N'ProjectEvaluations',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'ProjectEvaluations',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'ProjectEvaluations',N'Feedback',N'nvarchar',8000,NULL,NULL,1),
(N'ProjectEvaluations',N'IsApproved',N'bit',NULL,NULL,NULL,0),
(N'ProjectEvaluations',N'LecturerUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'ProjectEvaluations',N'MilestoneId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'ProjectEvaluations',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'ProjectEvaluations',N'SubmissionId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'ProjectEvaluations',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Projects',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Projects',N'AcceptedLecturerRequestId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'Projects',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Projects',N'DeadlineAt',N'datetimeoffset',NULL,NULL,7,1),
(N'Projects',N'Description',N'nvarchar',8000,NULL,NULL,1),
(N'Projects',N'LecturerUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Projects',N'RegistrationPeriodId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Projects',N'StartAt',N'datetimeoffset',NULL,NULL,7,1),
(N'Projects',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'Projects',N'StudentUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Projects',N'TopicId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Projects',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'RegistrationPeriods',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'RegistrationPeriods',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'RegistrationPeriods',N'EndsAt',N'datetimeoffset',NULL,NULL,7,0),
(N'RegistrationPeriods',N'IsOpen',N'bit',NULL,NULL,NULL,0),
(N'RegistrationPeriods',N'Name',N'nvarchar',400,NULL,NULL,0),
(N'RegistrationPeriods',N'StartsAt',N'datetimeoffset',NULL,NULL,7,0),
(N'RegistrationPeriods',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Repositories',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Repositories',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Repositories',N'DefaultBranch',N'nvarchar',400,NULL,NULL,1),
(N'Repositories',N'LastCommitAt',N'datetimeoffset',NULL,NULL,7,1),
(N'Repositories',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Repositories',N'RepositoryUrl',N'nvarchar',2000,NULL,NULL,0),
(N'Repositories',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Roles',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Roles',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Roles',N'Name',N'nvarchar',64,NULL,NULL,0),
(N'Roles',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Students',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Students',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Students',N'Faculty',N'nvarchar',400,NULL,NULL,1),
(N'Students',N'StudentCode',N'nvarchar',80,NULL,NULL,0),
(N'Students',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Students',N'UserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'SystemErrors',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'SystemErrors',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'SystemErrors',N'Message',N'nvarchar',8000,NULL,NULL,0),
(N'SystemErrors',N'Origin',N'nvarchar',400,NULL,NULL,0),
(N'SystemErrors',N'Severity',N'nvarchar',80,NULL,NULL,0),
(N'SystemErrors',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'SystemSettings',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'SystemSettings',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'SystemSettings',N'Key',N'nvarchar',400,NULL,NULL,0),
(N'SystemSettings',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'SystemSettings',N'Value',N'nvarchar',8000,NULL,NULL,0),
(N'TopicRegistrations',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicRegistrations',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'TopicRegistrations',N'RegistrationPeriodId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicRegistrations',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'TopicRegistrations',N'StudentUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicRegistrations',N'TopicId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicRegistrations',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Topics',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Topics',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Topics',N'Description',N'nvarchar',8000,NULL,NULL,0),
(N'Topics',N'ExpectedContent',N'nvarchar',4000,NULL,NULL,1),
(N'Topics',N'IsRegistrationOpen',N'bit',NULL,NULL,NULL,0),
(N'Topics',N'Objective',N'nvarchar',4000,NULL,NULL,1),
(N'Topics',N'ProposedByUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Topics',N'ProposedTechnology',N'nvarchar',2000,NULL,NULL,1),
(N'Topics',N'Status',N'nvarchar',64,NULL,NULL,0),
(N'Topics',N'Title',N'nvarchar',600,NULL,NULL,0),
(N'Topics',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'TopicStateHistories',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicStateHistories',N'ActorUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicStateHistories',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'TopicStateHistories',N'FromStatus',N'nvarchar',64,NULL,NULL,0),
(N'TopicStateHistories',N'Reason',N'nvarchar',4000,NULL,NULL,1),
(N'TopicStateHistories',N'ToStatus',N'nvarchar',64,NULL,NULL,0),
(N'TopicStateHistories',N'TopicId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'TopicStateHistories',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Users',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Users',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'Users',N'Email',N'nvarchar',512,NULL,NULL,0),
(N'Users',N'FullName',N'nvarchar',400,NULL,NULL,0),
(N'Users',N'IsActive',N'bit',NULL,NULL,NULL,0),
(N'Users',N'PasswordHash',N'nvarchar',1024,NULL,NULL,0),
(N'Users',N'RoleId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'Users',N'TokenVersion',N'int',NULL,NULL,NULL,0),
(N'Users',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'WeeklyReports',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WeeklyReports',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'WeeklyReports',N'FileContent',N'varbinary',-1,NULL,NULL,0),
(N'WeeklyReports',N'FileName',N'nvarchar',360,NULL,NULL,0),
(N'WeeklyReports',N'FileSize',N'int',NULL,NULL,NULL,0),
(N'WeeklyReports',N'GitProgressRunId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'WeeklyReports',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WeeklyReports',N'StudentUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WeeklyReports',N'Summary',N'nvarchar',8000,NULL,NULL,0),
(N'WeeklyReports',N'Title',N'nvarchar',400,NULL,NULL,0),
(N'WeeklyReports',N'WeekEnd',N'date',NULL,NULL,NULL,0),
(N'WeeklyReports',N'WeekStart',N'date',NULL,NULL,NULL,0),
(N'WordComparisonAnnotations',N'ComparisonId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WordComparisonAnnotations',N'ActorName',N'nvarchar',400,NULL,NULL,0),
(N'WordComparisonAnnotations',N'ActorUserId',N'uniqueidentifier',NULL,NULL,NULL,1),
(N'WordComparisonAnnotations',N'SourceKind',N'nvarchar',32,NULL,NULL,0),
(N'WordComparisonAnnotations',N'Text',N'nvarchar',8000,NULL,NULL,0),
(N'WordComparisonAnnotations',N'UpdatedAt',N'datetimeoffset',NULL,NULL,7,1),
(N'WordComparisonAnnotations',N'Version',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'Id',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'ActorName',N'nvarchar',400,NULL,NULL,0),
(N'WordComparisonHistories',N'ActorUserId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'BaseSha',N'nvarchar',128,NULL,NULL,0),
(N'WordComparisonHistories',N'CompletedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'WordComparisonHistories',N'CreatedAt',N'datetimeoffset',NULL,NULL,7,0),
(N'WordComparisonHistories',N'FileHash',N'nvarchar',128,NULL,NULL,0),
(N'WordComparisonHistories',N'FileName',N'nvarchar',360,NULL,NULL,0),
(N'WordComparisonHistories',N'Full',N'int',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'GitProgressRunId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'HeadSha',N'nvarchar',128,NULL,NULL,0),
(N'WordComparisonHistories',N'Missing',N'int',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'ModelName',N'nvarchar',400,NULL,NULL,0),
(N'WordComparisonHistories',N'Partial',N'int',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'ProjectId',N'uniqueidentifier',NULL,NULL,NULL,0),
(N'WordComparisonHistories',N'ResultJson',N'nvarchar',-1,NULL,NULL,0),
(N'WordComparisonHistories',N'RuleVersion',N'nvarchar',200,NULL,NULL,0),
(N'WordComparisonHistories',N'Score',N'decimal',NULL,5,2,0),
(N'WordComparisonHistories',N'SelectionJson',N'nvarchar',-1,NULL,NULL,0),
(N'WordComparisonHistories',N'Title',N'nvarchar',400,NULL,NULL,0),
(N'WordComparisonHistories',N'WeeklyReportId',N'uniqueidentifier',NULL,NULL,NULL,1);
INSERT @Problems
SELECT N'COLUMN',e.TableName+N'.'+e.ColumnName,N'Missing column or different type/length/precision/nullability'
FROM @Columns e
LEFT JOIN sys.tables t ON t.name=e.TableName AND t.schema_id=SCHEMA_ID(N'dbo')
LEFT JOIN sys.columns c ON c.object_id=t.object_id AND c.name=e.ColumnName
LEFT JOIN sys.types ty ON ty.user_type_id=c.user_type_id
WHERE c.column_id IS NULL OR ty.name<>e.TypeName OR c.is_nullable<>e.IsNullable
 OR (e.MaxLength IS NOT NULL AND c.max_length<>e.MaxLength)
 OR (e.[Precision] IS NOT NULL AND c.precision<>e.[Precision])
 OR (e.Scale IS NOT NULL AND c.scale<>e.Scale);
DECLARE @Keys TABLE(TableName sysname,Name sysname);
INSERT @Keys VALUES
(N'__EFMigrationsHistory',N'PK___EFMigrationsHistory'),
(N'AdminAuditDetails',N'PK_AdminAuditDetails'),
(N'AdminAutomationJobs',N'PK_AdminAutomationJobs'),
(N'AdminAutomationRunDetails',N'PK_AdminAutomationRunDetails'),
(N'AdminErrorCases',N'PK_AdminErrorCases'),
(N'AdminSettingsHistory',N'PK_AdminSettingsHistory'),
(N'AuditEntries',N'PK_AuditEntries'),
(N'AutomationRuns',N'PK_AutomationRuns'),
(N'CodeAnalysisFindings',N'PK_CodeAnalysisFindings'),
(N'CodeAnalysisReports',N'PK_CodeAnalysisReports'),
(N'CodeAnalysisReviews',N'PK_CodeAnalysisReviews'),
(N'CodeAnalysisRuns',N'PK_CodeAnalysisRuns'),
(N'GitProgressRuns',N'PK_GitProgressRuns'),
(N'GitProgressSchedules',N'PK_GitProgressSchedules'),
(N'GuidanceSessions',N'PK_GuidanceSessions'),
(N'LecturerCapacities',N'PK_LecturerCapacities'),
(N'LecturerRequests',N'PK_LecturerRequests'),
(N'Lecturers',N'PK_Lecturers'),
(N'MilestoneCriteria',N'PK_MilestoneCriteria'),
(N'MilestoneCriterionAssessments',N'PK_MilestoneCriterionAssessments'),
(N'MilestoneCriterionComments',N'PK_MilestoneCriterionComments'),
(N'Milestones',N'PK_Milestones'),
(N'MilestoneSubmissions',N'PK_MilestoneSubmissions'),
(N'Notifications',N'PK_Notifications'),
(N'ProgressUpdates',N'PK_ProgressUpdates'),
(N'ProjectEvaluations',N'PK_ProjectEvaluations'),
(N'Projects',N'PK_Projects'),
(N'RegistrationPeriods',N'PK_RegistrationPeriods'),
(N'Repositories',N'PK_Repositories'),
(N'Roles',N'PK_Roles'),
(N'Students',N'PK_Students'),
(N'SystemErrors',N'PK_SystemErrors'),
(N'SystemSettings',N'PK_SystemSettings'),
(N'TopicRegistrations',N'PK_TopicRegistrations'),
(N'Topics',N'PK_Topics'),
(N'TopicStateHistories',N'PK_TopicStateHistories'),
(N'Users',N'PK_Users'),
(N'WeeklyReports',N'PK_WeeklyReports'),
(N'WordComparisonAnnotations',N'PK_WordComparisonAnnotations'),
(N'WordComparisonHistories',N'PK_WordComparisonHistories');
INSERT @Problems SELECT N'PRIMARY_KEY',e.TableName+N'.'+e.Name,N'Missing primary key'
FROM @Keys e WHERE NOT EXISTS(SELECT 1 FROM sys.key_constraints k WHERE k.parent_object_id=OBJECT_ID(N'dbo.'+QUOTENAME(e.TableName)) AND k.name=e.Name AND k.type='PK');
DECLARE @Indexes TABLE(TableName sysname,Name sysname,IsUnique bit,FilterDefinition nvarchar(4000) NULL);
INSERT @Indexes VALUES
(N'AdminSettingsHistory',N'IX_AdminSettingsHistory_CreatedAt',0,NULL),
(N'AuditEntries',N'IX_AuditEntries_ActorUserId',0,NULL),
(N'AuditEntries',N'IX_AuditEntries_EntityName_EntityId_CreatedAt',0,NULL),
(N'AutomationRuns',N'IX_AdminAutomationRuns_StartedAt',0,NULL),
(N'AutomationRuns',N'IX_AutomationRuns_JobName_StartedAt',0,NULL),
(N'CodeAnalysisFindings',N'IX_CodeAnalysisFindings_RunId_Fingerprint',0,NULL),
(N'CodeAnalysisReports',N'IX_CodeAnalysisReports_ProjectId_CreatedAt',0,NULL),
(N'CodeAnalysisReports',N'IX_CodeAnalysisReports_RepositoryLinkId',0,NULL),
(N'CodeAnalysisReviews',N'IX_CodeAnalysisReviews_LecturerUserId',0,NULL),
(N'CodeAnalysisReviews',N'IX_CodeAnalysisReviews_RunId_CreatedAt',0,NULL),
(N'CodeAnalysisRuns',N'IX_CodeAnalysisRuns_ProjectId_CreatedAt',0,NULL),
(N'CodeAnalysisRuns',N'IX_CodeAnalysisRuns_RepositoryLinkId_CommitSha_Scope_ModelName',1,NULL),
(N'CodeAnalysisRuns',N'IX_CodeAnalysisRuns_RequestedByUserId',0,NULL),
(N'GitProgressRuns',N'IX_GitProgressRuns_ProjectId_CreatedAt',0,NULL),
(N'GitProgressRuns',N'IX_GitProgressRuns_RepositoryLinkId_BaseSha_HeadSha_ModelName',1,NULL),
(N'GitProgressRuns',N'IX_GitProgressRuns_RequestedByUserId',0,NULL),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_GitProgressRunId',0,NULL),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_ProjectId_CreatedAt',0,NULL),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_ProjectId_RepositoryLinkId_Mode',1,N'[Status] IN (''PENDING'',''DISPATCHING'',''QUEUED'')'),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_RepositoryLinkId',0,NULL),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_RequestedByUserId',0,NULL),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_SourceRunId',0,NULL),
(N'GitProgressSchedules',N'IX_GitProgressSchedules_Status_ScheduledAt',0,NULL),
(N'GuidanceSessions',N'IX_GuidanceSessions_CreatedByUserId',0,NULL),
(N'GuidanceSessions',N'IX_GuidanceSessions_GitProgressRunId',0,NULL),
(N'GuidanceSessions',N'IX_GuidanceSessions_MilestoneId',0,NULL),
(N'GuidanceSessions',N'IX_GuidanceSessions_NextCriterionId',0,NULL),
(N'GuidanceSessions',N'IX_GuidanceSessions_ProjectId_MeetingAt',0,NULL),
(N'LecturerCapacities',N'IX_LecturerCapacities_LecturerUserId_RegistrationPeriodId',1,NULL),
(N'LecturerCapacities',N'IX_LecturerCapacities_RegistrationPeriodId',0,NULL),
(N'LecturerRequests',N'IX_LecturerRequests_LecturerUserId_RegistrationPeriodId_Status',0,NULL),
(N'LecturerRequests',N'IX_LecturerRequests_RegistrationPeriodId',0,NULL),
(N'LecturerRequests',N'IX_LecturerRequests_StudentUserId_RegistrationPeriodId_Status',0,NULL),
(N'LecturerRequests',N'IX_LecturerRequests_TopicId',0,NULL),
(N'LecturerRequests',N'UX_LecturerRequests_OneAcceptedPerStudent',1,N'[Status] = ''ACCEPTED'''),
(N'LecturerRequests',N'UX_LecturerRequests_OnePendingPerStudentLecturerTopicPeriod',1,N'[Status] = ''PENDING'''),
(N'Lecturers',N'IX_Lecturers_UserId',1,NULL),
(N'MilestoneCriteria',N'IX_MilestoneCriteria_MilestoneId',0,NULL),
(N'MilestoneCriterionAssessments',N'IX_MilestoneCriterionAssessments_ActorUserId',0,NULL),
(N'MilestoneCriterionAssessments',N'IX_MilestoneCriterionAssessments_CriterionId_CreatedAt',0,NULL),
(N'MilestoneCriterionAssessments',N'IX_MilestoneCriterionAssessments_GitProgressRunId',0,NULL),
(N'MilestoneCriterionComments',N'IX_MilestoneCriterionComments_CriterionId_CreatedAt',0,NULL),
(N'Milestones',N'IX_Milestones_ProjectId_DeadlineAt',0,NULL),
(N'MilestoneSubmissions',N'IX_MilestoneSubmissions_MilestoneId_SubmittedAt',0,NULL),
(N'MilestoneSubmissions',N'IX_MilestoneSubmissions_SubmittedByStudentUserId',0,NULL),
(N'Notifications',N'IX_Notifications_RecipientUserId_IsRead_CreatedAt',0,NULL),
(N'Notifications',N'UX_V08_Notifications_EventKey',1,N'[Type] >= N''V08:'' AND [Type] < N''V09:'''),
(N'ProgressUpdates',N'IX_ProgressUpdates_MilestoneId_CreatedAt',0,NULL),
(N'ProgressUpdates',N'IX_ProgressUpdates_StudentUserId',0,NULL),
(N'ProjectEvaluations',N'IX_ProjectEvaluations_LecturerUserId',0,NULL),
(N'ProjectEvaluations',N'IX_ProjectEvaluations_MilestoneId',0,NULL),
(N'ProjectEvaluations',N'IX_ProjectEvaluations_ProjectId_CreatedAt',0,NULL),
(N'ProjectEvaluations',N'IX_ProjectEvaluations_SubmissionId',0,NULL),
(N'Projects',N'IX_Projects_AcceptedLecturerRequestId',1,N'[AcceptedLecturerRequestId] IS NOT NULL'),
(N'Projects',N'IX_Projects_LecturerUserId',0,NULL),
(N'Projects',N'IX_Projects_RegistrationPeriodId',0,NULL),
(N'Projects',N'IX_Projects_StudentUserId_RegistrationPeriodId',0,NULL),
(N'Projects',N'UX_Projects_OneActiveProjectPerStudent',1,N'[Status] <> ''CANCELLED'''),
(N'Projects',N'UX_Projects_OneActiveProjectPerTopic',1,N'[Status] <> ''CANCELLED'''),
(N'Repositories',N'IX_Repositories_ProjectId',0,NULL),
(N'Repositories',N'UX_Repositories_Project_Url',1,NULL),
(N'Roles',N'IX_Roles_Name',1,NULL),
(N'Students',N'IX_Students_StudentCode',1,NULL),
(N'Students',N'IX_Students_UserId',1,NULL),
(N'SystemErrors',N'IX_AdminSystemErrors_CreatedAt',0,NULL),
(N'SystemSettings',N'IX_SystemSettings_Key',1,NULL),
(N'TopicRegistrations',N'IX_TopicRegistrations_RegistrationPeriodId',0,NULL),
(N'TopicRegistrations',N'IX_TopicRegistrations_StudentUserId_RegistrationPeriodId_Status',0,NULL),
(N'TopicRegistrations',N'IX_TopicRegistrations_StudentUserId_TopicId',1,N'[Status] IN (''PENDING'',''ACCEPTED'')'),
(N'TopicRegistrations',N'IX_TopicRegistrations_TopicId',0,NULL),
(N'Topics',N'IX_Topics_ProposedByUserId',0,NULL),
(N'Topics',N'IX_Topics_Status_IsRegistrationOpen',0,NULL),
(N'TopicStateHistories',N'IX_TopicStateHistories_ActorUserId',0,NULL),
(N'TopicStateHistories',N'IX_TopicStateHistories_TopicId_CreatedAt',0,NULL),
(N'Users',N'IX_Users_Email',1,NULL),
(N'Users',N'IX_Users_RoleId',0,NULL),
(N'WeeklyReports',N'IX_WeeklyReports_ProjectId_CreatedAt',0,NULL),
(N'WeeklyReports',N'IX_WeeklyReports_StudentUserId',0,NULL),
(N'WordComparisonHistories',N'IX_WordComparisonHistories_ActorUserId',0,NULL),
(N'WordComparisonHistories',N'IX_WordComparisonHistories_GitProgressRunId',0,NULL),
(N'WordComparisonHistories',N'IX_WordComparisonHistories_ProjectId_CompletedAt',0,NULL),
(N'WordComparisonHistories',N'IX_WordComparisonHistories_WeeklyReportId_CompletedAt',0,NULL);
INSERT @Problems SELECT N'INDEX',e.TableName+N'.'+e.Name,N'Missing/disabled index or different uniqueness/filter presence'
FROM @Indexes e LEFT JOIN sys.indexes i ON i.object_id=OBJECT_ID(N'dbo.'+QUOTENAME(e.TableName)) AND i.name=e.Name
WHERE i.index_id IS NULL OR i.is_disabled=1 OR i.is_unique<>e.IsUnique
 OR (e.FilterDefinition IS NULL AND i.filter_definition IS NOT NULL)
 OR (e.FilterDefinition IS NOT NULL AND i.filter_definition IS NULL);
-- Predicates may be normalized by SQL Server; the inventory records their intended text.
DECLARE @FK TABLE(TableName sysname,Name sysname,ParentName sysname,DeleteAction nvarchar(20));
INSERT @FK VALUES
(N'AdminAuditDetails',N'FK_AdminAuditDetails_AuditEntries_Id',N'AuditEntries',N'NO_ACTION'),
(N'AdminAutomationRunDetails',N'FK_AdminAutomationRunDetails_AutomationRuns_Id',N'AutomationRuns',N'NO_ACTION'),
(N'AuditEntries',N'FK_AuditEntries_Users_ActorUserId',N'Users',N'NO_ACTION'),
(N'CodeAnalysisFindings',N'FK_CodeAnalysisFindings_CodeAnalysisRuns_RunId',N'CodeAnalysisRuns',N'CASCADE'),
(N'CodeAnalysisReports',N'FK_CodeAnalysisReports_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'CodeAnalysisReports',N'FK_CodeAnalysisReports_Repositories_RepositoryLinkId',N'Repositories',N'NO_ACTION'),
(N'CodeAnalysisReviews',N'FK_CodeAnalysisReviews_CodeAnalysisRuns_RunId',N'CodeAnalysisRuns',N'CASCADE'),
(N'CodeAnalysisReviews',N'FK_CodeAnalysisReviews_Users_LecturerUserId',N'Users',N'NO_ACTION'),
(N'CodeAnalysisRuns',N'FK_CodeAnalysisRuns_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'CodeAnalysisRuns',N'FK_CodeAnalysisRuns_Repositories_RepositoryLinkId',N'Repositories',N'NO_ACTION'),
(N'CodeAnalysisRuns',N'FK_CodeAnalysisRuns_Users_RequestedByUserId',N'Users',N'NO_ACTION'),
(N'GitProgressRuns',N'FK_GitProgressRuns_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'GitProgressRuns',N'FK_GitProgressRuns_Repositories_RepositoryLinkId',N'Repositories',N'NO_ACTION'),
(N'GitProgressRuns',N'FK_GitProgressRuns_Users_RequestedByUserId',N'Users',N'NO_ACTION'),
(N'GitProgressSchedules',N'FK_GitProgressSchedules_GitProgressRuns_GitProgressRunId',N'GitProgressRuns',N'NO_ACTION'),
(N'GitProgressSchedules',N'FK_GitProgressSchedules_GitProgressRuns_SourceRunId',N'GitProgressRuns',N'NO_ACTION'),
(N'GitProgressSchedules',N'FK_GitProgressSchedules_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'GitProgressSchedules',N'FK_GitProgressSchedules_Repositories_RepositoryLinkId',N'Repositories',N'NO_ACTION'),
(N'GitProgressSchedules',N'FK_GitProgressSchedules_Users_RequestedByUserId',N'Users',N'NO_ACTION'),
(N'GuidanceSessions',N'FK_GuidanceSessions_GitProgressRuns_GitProgressRunId',N'GitProgressRuns',N'NO_ACTION'),
(N'GuidanceSessions',N'FK_GuidanceSessions_MilestoneCriteria_NextCriterionId',N'MilestoneCriteria',N'NO_ACTION'),
(N'GuidanceSessions',N'FK_GuidanceSessions_Milestones_MilestoneId',N'Milestones',N'NO_ACTION'),
(N'GuidanceSessions',N'FK_GuidanceSessions_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'GuidanceSessions',N'FK_GuidanceSessions_Users_CreatedByUserId',N'Users',N'NO_ACTION'),
(N'LecturerCapacities',N'FK_LecturerCapacities_RegistrationPeriods_RegistrationPeriodId',N'RegistrationPeriods',N'NO_ACTION'),
(N'LecturerCapacities',N'FK_LecturerCapacities_Users_LecturerUserId',N'Users',N'NO_ACTION'),
(N'LecturerRequests',N'FK_LecturerRequests_RegistrationPeriods_RegistrationPeriodId',N'RegistrationPeriods',N'NO_ACTION'),
(N'LecturerRequests',N'FK_LecturerRequests_Topics_TopicId',N'Topics',N'NO_ACTION'),
(N'LecturerRequests',N'FK_LecturerRequests_Users_LecturerUserId',N'Users',N'NO_ACTION'),
(N'LecturerRequests',N'FK_LecturerRequests_Users_StudentUserId',N'Users',N'NO_ACTION'),
(N'Lecturers',N'FK_Lecturers_Users_UserId',N'Users',N'NO_ACTION'),
(N'MilestoneCriteria',N'FK_MilestoneCriteria_Milestones_MilestoneId',N'Milestones',N'NO_ACTION'),
(N'MilestoneCriterionAssessments',N'FK_MilestoneCriterionAssessments_GitProgressRuns_GitProgressRunId',N'GitProgressRuns',N'NO_ACTION'),
(N'MilestoneCriterionAssessments',N'FK_MilestoneCriterionAssessments_MilestoneCriteria_CriterionId',N'MilestoneCriteria',N'NO_ACTION'),
(N'MilestoneCriterionAssessments',N'FK_MilestoneCriterionAssessments_Users_ActorUserId',N'Users',N'NO_ACTION'),
(N'MilestoneCriterionComments',N'FK_MilestoneCriterionComments_MilestoneCriteria_CriterionId',N'MilestoneCriteria',N'NO_ACTION'),
(N'Milestones',N'FK_Milestones_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'MilestoneSubmissions',N'FK_MilestoneSubmissions_Milestones_MilestoneId',N'Milestones',N'NO_ACTION'),
(N'MilestoneSubmissions',N'FK_MilestoneSubmissions_Users_SubmittedByStudentUserId',N'Users',N'NO_ACTION'),
(N'Notifications',N'FK_Notifications_Users_RecipientUserId',N'Users',N'NO_ACTION'),
(N'ProgressUpdates',N'FK_ProgressUpdates_Milestones_MilestoneId',N'Milestones',N'NO_ACTION'),
(N'ProgressUpdates',N'FK_ProgressUpdates_Users_StudentUserId',N'Users',N'NO_ACTION'),
(N'ProjectEvaluations',N'FK_ProjectEvaluations_MilestoneSubmissions_SubmissionId',N'MilestoneSubmissions',N'NO_ACTION'),
(N'ProjectEvaluations',N'FK_ProjectEvaluations_Milestones_MilestoneId',N'Milestones',N'NO_ACTION'),
(N'ProjectEvaluations',N'FK_ProjectEvaluations_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'ProjectEvaluations',N'FK_ProjectEvaluations_Users_LecturerUserId',N'Users',N'NO_ACTION'),
(N'Projects',N'FK_Projects_LecturerRequests_AcceptedLecturerRequestId',N'LecturerRequests',N'NO_ACTION'),
(N'Projects',N'FK_Projects_RegistrationPeriods_RegistrationPeriodId',N'RegistrationPeriods',N'NO_ACTION'),
(N'Projects',N'FK_Projects_Topics_TopicId',N'Topics',N'NO_ACTION'),
(N'Projects',N'FK_Projects_Users_LecturerUserId',N'Users',N'NO_ACTION'),
(N'Projects',N'FK_Projects_Users_StudentUserId',N'Users',N'NO_ACTION'),
(N'Repositories',N'FK_Repositories_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'Students',N'FK_Students_Users_UserId',N'Users',N'NO_ACTION'),
(N'TopicRegistrations',N'FK_TopicRegistrations_RegistrationPeriods_RegistrationPeriodId',N'RegistrationPeriods',N'NO_ACTION'),
(N'TopicRegistrations',N'FK_TopicRegistrations_Topics_TopicId',N'Topics',N'NO_ACTION'),
(N'TopicRegistrations',N'FK_TopicRegistrations_Users_StudentUserId',N'Users',N'NO_ACTION'),
(N'Topics',N'FK_Topics_Users_ProposedByUserId',N'Users',N'NO_ACTION'),
(N'TopicStateHistories',N'FK_TopicStateHistories_Topics_TopicId',N'Topics',N'NO_ACTION'),
(N'TopicStateHistories',N'FK_TopicStateHistories_Users_ActorUserId',N'Users',N'NO_ACTION'),
(N'Users',N'FK_Users_Roles_RoleId',N'Roles',N'NO_ACTION'),
(N'WeeklyReports',N'FK_WeeklyReports_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'WeeklyReports',N'FK_WeeklyReports_Users_StudentUserId',N'Users',N'NO_ACTION'),
(N'WordComparisonAnnotations',N'FK_WordComparisonAnnotations_WordComparisonHistories_ComparisonId',N'WordComparisonHistories',N'CASCADE'),
(N'WordComparisonHistories',N'FK_WordComparisonHistories_GitProgressRuns_GitProgressRunId',N'GitProgressRuns',N'NO_ACTION'),
(N'WordComparisonHistories',N'FK_WordComparisonHistories_Projects_ProjectId',N'Projects',N'NO_ACTION'),
(N'WordComparisonHistories',N'FK_WordComparisonHistories_Users_ActorUserId',N'Users',N'NO_ACTION'),
(N'WordComparisonHistories',N'FK_WordComparisonHistories_WeeklyReports_WeeklyReportId',N'WeeklyReports',N'NO_ACTION');
INSERT @Problems SELECT N'FOREIGN_KEY',e.TableName+N'.'+e.Name,N'Missing/untrusted/disabled foreign key or different target/delete action'
FROM @FK e LEFT JOIN sys.foreign_keys f ON f.parent_object_id=OBJECT_ID(N'dbo.'+QUOTENAME(e.TableName)) AND f.name=e.Name
WHERE f.object_id IS NULL OR f.referenced_object_id<>OBJECT_ID(N'dbo.'+QUOTENAME(e.ParentName)) OR f.is_disabled=1 OR f.is_not_trusted=1 OR f.delete_referential_action_desc COLLATE DATABASE_DEFAULT<>e.DeleteAction COLLATE DATABASE_DEFAULT;
DECLARE @Checks TABLE(TableName sysname,Name sysname);
INSERT @Checks VALUES
(N'GitProgressSchedules',N'CK_GitProgressSchedules_Interval'),
(N'GitProgressSchedules',N'CK_GitProgressSchedules_Mode'),
(N'GitProgressSchedules',N'CK_GitProgressSchedules_Status'),
(N'GuidanceSessions',N'CK_GuidanceSessions_ReviewStatus'),
(N'LecturerCapacities',N'CK_LecturerCapacity_Bounds'),
(N'LecturerRequests',N'CK_LecturerRequests_Status'),
(N'MilestoneCriteria',N'CK_MilestoneCriteria_Points'),
(N'MilestoneCriterionAssessments',N'CK_MilestoneCriterionAssessments_Outcome'),
(N'MilestoneCriterionAssessments',N'CK_MilestoneCriterionAssessments_Source'),
(N'Milestones',N'CK_Milestone_Dates'),
(N'Milestones',N'CK_Milestone_Percent'),
(N'Milestones',N'CK_Milestones_ProposalStatus'),
(N'ProgressUpdates',N'CK_ProgressUpdate_Percent'),
(N'Projects',N'CK_Projects_Status'),
(N'RegistrationPeriods',N'CK_RegistrationPeriod_Dates'),
(N'Users',N'CK_Users_TokenVersion'),
(N'WeeklyReports',N'CK_WeeklyReports_Dates'),
(N'WeeklyReports',N'CK_WeeklyReports_FileSize'),
(N'WordComparisonHistories',N'CK_WordComparisonHistories_Full'),
(N'WordComparisonHistories',N'CK_WordComparisonHistories_Missing'),
(N'WordComparisonHistories',N'CK_WordComparisonHistories_Partial'),
(N'WordComparisonHistories',N'CK_WordComparisonHistories_Score');
INSERT @Problems SELECT N'CHECK',e.TableName+N'.'+e.Name,N'Missing/untrusted/disabled check constraint'
FROM @Checks e LEFT JOIN sys.check_constraints c ON c.parent_object_id=OBJECT_ID(N'dbo.'+QUOTENAME(e.TableName)) AND c.name=e.Name
WHERE c.object_id IS NULL OR c.is_disabled=1 OR c.is_not_trusted=1;
SELECT DB_NAME() AS DatabaseName, 40 AS ExpectedTables,
 (SELECT COUNT(DISTINCT TableName) FROM @Columns e WHERE OBJECT_ID(N'dbo.'+QUOTENAME(TableName),N'U') IS NOT NULL) AS FoundExpectedTables,
 (SELECT COUNT(*) FROM @Problems) AS ProblemCount;
SELECT Category,ObjectName,Detail FROM @Problems ORDER BY Category,ObjectName;
IF EXISTS(SELECT 1 FROM @Problems)
 THROW 51990,N'Schema verification found differences. Inspect the preceding result; no data was modified.',1;
SELECT N'PASS: tables, columns, primary keys, indexes, foreign keys and check constraints are present' AS Result;
    COMMIT TRANSACTION;
    SELECT DB_NAME() AS DatabaseName, N'Complete schema created' AS Result,
        (SELECT COUNT(*) FROM sys.tables WHERE is_ms_shipped=0) AS TableCount;
    PRINT N'Next: point ConnectionStrings:Default at StudentProjectsFull and restart the application.';
    PRINT N'Admin login uses the application AuthBootstrap settings; no password is embedded here.';
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
GO
