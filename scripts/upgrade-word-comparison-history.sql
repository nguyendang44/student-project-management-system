-- Apply to the existing application database. No database is created.
USE [StudentProjectsDev];
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb') OR OBJECT_ID(N'dbo.Projects',N'U') IS NULL
 OR OBJECT_ID(N'dbo.Users',N'U') IS NULL OR OBJECT_ID(N'dbo.GitProgressRuns',N'U') IS NULL
 OR OBJECT_ID(N'dbo.WeeklyReports',N'U') IS NULL
 THROW 51850, 'Select the application database and apply the weekly-report schema first.', 1;
IF OBJECT_ID(N'dbo.WordComparisonHistories',N'U') IS NULL
BEGIN
 CREATE TABLE dbo.WordComparisonHistories (
  Id uniqueidentifier NOT NULL CONSTRAINT PK_WordComparisonHistories PRIMARY KEY,
  ProjectId uniqueidentifier NOT NULL REFERENCES dbo.Projects(Id),
  WeeklyReportId uniqueidentifier NULL REFERENCES dbo.WeeklyReports(Id),
  GitProgressRunId uniqueidentifier NOT NULL REFERENCES dbo.GitProgressRuns(Id),
  ActorUserId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
  ActorName nvarchar(200) NOT NULL, FileName nvarchar(180) NOT NULL,
  FileHash nvarchar(64) NOT NULL, BaseSha nvarchar(64) NOT NULL, HeadSha nvarchar(64) NOT NULL,
  ModelName nvarchar(200) NOT NULL, RuleVersion nvarchar(100) NOT NULL,
  CreatedAt datetimeoffset NOT NULL, CompletedAt datetimeoffset NOT NULL,
  Score decimal(5,2) NOT NULL CHECK (Score BETWEEN 0 AND 100),
  [Full] int NOT NULL CHECK ([Full]>=0), Partial int NOT NULL CHECK (Partial>=0), Missing int NOT NULL CHECK (Missing>=0),
  SelectionJson nvarchar(max) NOT NULL, ResultJson nvarchar(max) NOT NULL
 );
END;
IF COL_LENGTH(N'dbo.WordComparisonHistories',N'ResultJson') IS NULL
 THROW 51851, 'Existing WordComparisonHistories schema is incompatible.', 1;
IF COL_LENGTH(N'dbo.WordComparisonHistories',N'Title') IS NULL
 ALTER TABLE dbo.WordComparisonHistories ADD Title nvarchar(200) NOT NULL
  CONSTRAINT DF_WordComparisonHistories_Title DEFAULT(N'') WITH VALUES;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.WordComparisonHistories') AND name=N'IX_WordComparisonHistories_ProjectId_CompletedAt')
 CREATE INDEX IX_WordComparisonHistories_ProjectId_CompletedAt ON dbo.WordComparisonHistories(ProjectId,CompletedAt DESC);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id=OBJECT_ID(N'dbo.WordComparisonHistories') AND name=N'IX_WordComparisonHistories_WeeklyReportId_CompletedAt')
 CREATE INDEX IX_WordComparisonHistories_WeeklyReportId_CompletedAt ON dbo.WordComparisonHistories(WeeklyReportId,CompletedAt DESC);
COMMIT TRANSACTION;
