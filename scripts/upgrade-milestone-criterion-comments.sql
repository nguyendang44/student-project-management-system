-- Default development database. Change this name if ConnectionStrings:Default uses another database.
USE [StudentProjectsDev];
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;
IF @@TRANCOUNT <> 0
    THROW 51910, N'Run this script in a new query window without an existing transaction.', 1;
IF DB_NAME() IN (N'master',N'model',N'msdb',N'tempdb') OR OBJECT_ID(N'dbo.MilestoneCriteria',N'U') IS NULL
    THROW 51911, N'Select the application database containing dbo.MilestoneCriteria.', 1;
BEGIN TRY
    BEGIN TRANSACTION;
    IF OBJECT_ID(N'dbo.MilestoneCriterionComments',N'U') IS NULL
    BEGIN
        CREATE TABLE dbo.MilestoneCriterionComments (
            Id uniqueidentifier NOT NULL CONSTRAINT PK_MilestoneCriterionComments PRIMARY KEY,
            CriterionId uniqueidentifier NOT NULL,
            ActorUserId uniqueidentifier NOT NULL,
            ActorName nvarchar(200) NOT NULL,
            [Text] nvarchar(1000) NOT NULL,
            CreatedAt datetimeoffset NOT NULL,
            UpdatedAt datetimeoffset NOT NULL,
            CONSTRAINT FK_MilestoneCriterionComments_Criterion FOREIGN KEY (CriterionId) REFERENCES dbo.MilestoneCriteria(Id)
        );
        CREATE INDEX IX_MilestoneCriterionComments_CriterionId_CreatedAt
            ON dbo.MilestoneCriterionComments(CriterionId,CreatedAt);
    END;
    COMMIT;
END TRY
BEGIN CATCH
    IF XACT_STATE() <> 0 ROLLBACK;
    THROW;
END CATCH;
SELECT DB_NAME() AS DatabaseName, N'Nhan xet dau viec da san sang' AS Result;
