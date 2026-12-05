-- In SSMS choose the project database (e.g. StudentProjectsDev) before running.
-- Additive, re-runnable. Does not remove journals or change any scores.
SET XACT_ABORT ON;
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb')
    THROW 51830, N'Chọn database StudentProjectsDev trước khi chạy script.', 1;
IF OBJECT_ID(N'dbo.GuidanceSessions',N'U') IS NULL
    THROW 51831, N'Thiếu bảng GuidanceSessions. Chạy scripts/upgrade-v080.sql trước.', 1;
BEGIN TRY
BEGIN TRANSACTION;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'Questions') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD Questions nvarchar(4000) NOT NULL CONSTRAINT DF_GuidanceSessions_Questions DEFAULT N'' WITH VALUES;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'ReviewStatus') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD ReviewStatus nvarchar(24) NOT NULL CONSTRAINT DF_GuidanceSessions_ReviewStatus DEFAULT N'PENDING' WITH VALUES;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'MilestoneId') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD MilestoneId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'GitProgressRunId') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD GitProgressRunId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'NextCriterionId') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD NextCriterionId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'Title') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD Title nvarchar(200) NOT NULL CONSTRAINT DF_GuidanceSessions_Title DEFAULT N'' WITH VALUES;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'WeeklyReportId') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD WeeklyReportId uniqueidentifier NULL;
IF COL_LENGTH(N'dbo.GuidanceSessions',N'NextActionDeadlineAt') IS NULL
    ALTER TABLE dbo.GuidanceSessions ADD NextActionDeadlineAt datetimeoffset(7) NULL;
-- WeeklyReportId is a soft reference: deleting a redundant Word upload remains possible.
-- Every read/write validates that the referenced report belongs to the same project.
COMMIT;
SELECT N'Nhật ký hướng dẫn đã sẵn sàng' AS Result, DB_NAME() AS DatabaseName;
END TRY
BEGIN CATCH
IF @@TRANCOUNT > 0 ROLLBACK;
THROW;
END CATCH;
