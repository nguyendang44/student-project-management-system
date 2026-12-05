-- Apply to the existing application database; change USE only if your configured database has a different name.
USE [StudentProjectsDev];
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb') OR OBJECT_ID(N'dbo.Projects',N'U') IS NULL
 OR OBJECT_ID(N'dbo.Repositories',N'U') IS NULL OR OBJECT_ID(N'dbo.GitProgressRuns',N'U') IS NULL
 OR OBJECT_ID(N'dbo.Users',N'U') IS NULL
 THROW 51870, 'Select the existing project database and apply the Git progress schema first.', 1;
IF OBJECT_ID(N'dbo.GitProgressSchedules',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.GitProgressSchedules (
  Id uniqueidentifier NOT NULL CONSTRAINT PK_GitProgressSchedules PRIMARY KEY,
  ProjectId uniqueidentifier NOT NULL REFERENCES dbo.Projects(Id),
  RepositoryLinkId uniqueidentifier NOT NULL REFERENCES dbo.Repositories(Id),
  RequestedByUserId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
  Mode nvarchar(8) NOT NULL CHECK (Mode='ONCE'),
  IntervalMinutes int NOT NULL,
  ScheduledAt datetimeoffset NOT NULL, CreatedAt datetimeoffset NOT NULL,
  Status nvarchar(24) NOT NULL CHECK (Status IN ('PENDING','DISPATCHING','QUEUED','COMPLETED','NO_CHANGES','FAILED','CANCELLED')),
  SourceRunId uniqueidentifier NULL REFERENCES dbo.GitProgressRuns(Id),
  GitProgressRunId uniqueidentifier NULL REFERENCES dbo.GitProgressRuns(Id),
  BaseSha nvarchar(40) NOT NULL, HeadSha nvarchar(40) NOT NULL, Branch nvarchar(200) NOT NULL,
  Message nvarchar(1000) NOT NULL, LastOutcome nvarchar(24) NOT NULL,
  LastCheckedAt datetimeoffset NULL, FinishedAt datetimeoffset NULL, LeaseUntil datetimeoffset NULL,
  ConcurrencyStamp uniqueidentifier NOT NULL,
  CONSTRAINT CK_GitProgressSchedules_Interval CHECK (IntervalMinutes=0)
 );
END;
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.GitProgressSchedules') AND name=N'IX_GitProgressSchedules_Status_ScheduledAt')
 CREATE INDEX IX_GitProgressSchedules_Status_ScheduledAt ON dbo.GitProgressSchedules(Status,ScheduledAt);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.GitProgressSchedules') AND name=N'IX_GitProgressSchedules_ProjectId_CreatedAt')
 CREATE INDEX IX_GitProgressSchedules_ProjectId_CreatedAt ON dbo.GitProgressSchedules(ProjectId,CreatedAt DESC);
IF NOT EXISTS(SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.GitProgressSchedules') AND name=N'IX_GitProgressSchedules_ProjectId_RepositoryLinkId_Mode')
 CREATE UNIQUE INDEX IX_GitProgressSchedules_ProjectId_RepositoryLinkId_Mode ON dbo.GitProgressSchedules(ProjectId,RepositoryLinkId,Mode)
 WHERE Status IN ('PENDING','DISPATCHING','QUEUED');
-- Stop legacy recurring jobs when upgrading an existing installation.
UPDATE dbo.GitProgressSchedules SET Status='CANCELLED', FinishedAt=SYSDATETIMEOFFSET(), LeaseUntil=NULL,
 ConcurrencyStamp=NEWID(), Message=N'Chế độ tự động đã được bỏ. Lịch cũ đã dừng; báo cáo đã gửi được giữ lại.'
 WHERE Mode='AUTO' AND Status IN ('PENDING','DISPATCHING','QUEUED');
COMMIT TRANSACTION;
