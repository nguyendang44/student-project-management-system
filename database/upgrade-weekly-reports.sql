-- Run once on the application's SQL Server instance. Existing data is retained.
USE [StudentProjectsDev];
GO
SET XACT_ABORT ON;
SET NOCOUNT ON;
BEGIN TRANSACTION;
IF OBJECT_ID(N'dbo.Projects', N'U') IS NULL OR OBJECT_ID(N'dbo.Users', N'U') IS NULL
    THROW 51840, 'Select the application database containing Projects and Users.', 1;
IF OBJECT_ID(N'dbo.WeeklyReports', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.WeeklyReports (
        Id uniqueidentifier NOT NULL CONSTRAINT PK_WeeklyReports PRIMARY KEY,
        ProjectId uniqueidentifier NOT NULL REFERENCES dbo.Projects(Id),
        StudentUserId uniqueidentifier NOT NULL REFERENCES dbo.Users(Id),
        GitProgressRunId uniqueidentifier NULL,
        Title nvarchar(200) NOT NULL,
        WeekStart date NOT NULL,
        WeekEnd date NOT NULL,
        Summary nvarchar(4000) NOT NULL,
        FileName nvarchar(180) NOT NULL,
        FileSize int NOT NULL,
        FileContent varbinary(max) NOT NULL,
        CreatedAt datetimeoffset NOT NULL,
        CONSTRAINT CK_WeeklyReports_Dates CHECK (WeekEnd >= WeekStart AND DATEDIFF(day, WeekStart, WeekEnd) <= 6),
        CONSTRAINT CK_WeeklyReports_FileSize CHECK (FileSize > 0 AND FileSize <= 10485760 AND DATALENGTH(FileContent) = FileSize)
    );
    CREATE INDEX IX_WeeklyReports_ProjectId_CreatedAt ON dbo.WeeklyReports(ProjectId, CreatedAt);
END;
COMMIT TRANSACTION;
SELECT DB_NAME() AS DatabaseName, N'WeeklyReports ready' AS Result;
