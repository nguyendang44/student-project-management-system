-- Run in the application's SQL Server database. Additive and safe to run again.
USE [StudentProjectsDev];
GO
SET XACT_ABORT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.WordComparisonHistories', N'U') IS NULL
    THROW 51000, N'Apply upgrade-word-comparison-history.sql first.', 1;
IF OBJECT_ID(N'dbo.WordComparisonAnnotations', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WordComparisonAnnotations (
        ComparisonId uniqueidentifier NOT NULL PRIMARY KEY,
        SourceKind nvarchar(16) NOT NULL DEFAULT N'unknown',
        [Text] nvarchar(4000) NOT NULL DEFAULT N'',
        ActorUserId uniqueidentifier NULL,
        ActorName nvarchar(200) NOT NULL DEFAULT N'',
        UpdatedAt datetimeoffset NULL,
        [Version] uniqueidentifier NOT NULL DEFAULT NEWID(),
        CONSTRAINT FK_WordComparisonAnnotations_History FOREIGN KEY (ComparisonId)
            REFERENCES dbo.WordComparisonHistories(Id) ON DELETE CASCADE
    );
END;
-- A current submission link proves submitted origin. Detached legacy snapshots
-- cannot be classified reliably and remain unknown rather than being guessed.
INSERT INTO dbo.WordComparisonAnnotations (ComparisonId, SourceKind)
SELECT h.Id, N'submitted' FROM dbo.WordComparisonHistories h
WHERE h.WeeklyReportId IS NOT NULL AND NOT EXISTS
    (SELECT 1 FROM dbo.WordComparisonAnnotations a WHERE a.ComparisonId = h.Id);
COMMIT;
