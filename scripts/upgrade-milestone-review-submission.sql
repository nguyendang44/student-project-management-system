-- Change this database name if the application's connection string uses another database.
USE [StudentProjectsDev];
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF @@TRANCOUNT <> 0 THROW 51920, N'Run in a new query window without an existing transaction.', 1;
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb') OR OBJECT_ID(N'dbo.ProjectEvaluations',N'U') IS NULL OR OBJECT_ID(N'dbo.MilestoneSubmissions',N'U') IS NULL
    THROW 51921, N'Select the application database containing ProjectEvaluations and MilestoneSubmissions.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    IF COL_LENGTH(N'dbo.ProjectEvaluations',N'SubmissionId') IS NULL
        ALTER TABLE dbo.ProjectEvaluations ADD SubmissionId uniqueidentifier NULL;
    IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_ProjectEvaluations_MilestoneSubmissions_SubmissionId')
        EXEC(N'ALTER TABLE dbo.ProjectEvaluations WITH CHECK ADD CONSTRAINT FK_ProjectEvaluations_MilestoneSubmissions_SubmissionId FOREIGN KEY (SubmissionId) REFERENCES dbo.MilestoneSubmissions(Id);');
    IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ProjectEvaluations') AND name = N'IX_ProjectEvaluations_SubmissionId')
        EXEC(N'CREATE INDEX IX_ProjectEvaluations_SubmissionId ON dbo.ProjectEvaluations(SubmissionId);');
    -- Legacy reviews stay NULL: timestamps do not prove which submission was reviewed.
    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
SELECT DB_NAME() AS DatabaseName, N'Milestone review submission link ready' AS Result;
