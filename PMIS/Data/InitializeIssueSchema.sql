SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @LockResult int;
EXEC @LockResult = sp_getapplock @Resource = N'PMIS.IssueSchema', @LockMode = N'Exclusive', @LockOwner = N'Transaction';
IF @LockResult < 0 THROW 50000, 'Could not acquire the PMIS issue schema lock.', 1;

IF OBJECT_ID(N'dbo.ProjectIssues', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProjectIssues (
        Id int IDENTITY PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID),
        Title nvarchar(200) NOT NULL,
        Description nvarchar(4000) NOT NULL,
        Impact nvarchar(2000) NULL,
        ActionPlan nvarchar(4000) NULL,
        Owner nvarchar(100) NOT NULL,
        DueDate datetime2 NOT NULL,
        ReportedAt datetime2 NOT NULL,
        Severity int NOT NULL,
        Status int NOT NULL,
        RiskUpdateId int NULL,
        Version uniqueidentifier NOT NULL
    );
    CREATE INDEX IX_ProjectIssues_ProjectId ON dbo.ProjectIssues(ProjectId);
END;

IF OBJECT_ID(N'dbo.IssueUpdates', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.IssueUpdates (
        Id int IDENTITY PRIMARY KEY,
        ProjectIssueId int NOT NULL REFERENCES dbo.ProjectIssues(Id) ON DELETE CASCADE,
        PostedAt datetime2 NOT NULL,
        Author nvarchar(256) NOT NULL,
        Note nvarchar(2300) NOT NULL
    );
    CREATE INDEX IX_IssueUpdates_ProjectIssueId ON dbo.IssueUpdates(ProjectIssueId);
END;

IF COL_LENGTH(N'dbo.ProjectIssues', N'ReportedById') IS NULL
BEGIN
    ALTER TABLE dbo.ProjectIssues ADD ReportedById int NULL;
    EXEC(N'
        UPDATE issue SET ReportedById = account.Id
        FROM dbo.ProjectIssues issue
        CROSS APPLY (
            SELECT TOP (1) updateEntry.Author, updateEntry.Note
            FROM dbo.IssueUpdates updateEntry WHERE updateEntry.ProjectIssueId = issue.Id
            ORDER BY updateEntry.Id
        ) firstEntry
        JOIN dbo.AspNetUsers account ON account.NormalizedUserName = UPPER(firstEntry.Author)
        WHERE firstEntry.Note LIKE N''Issue reported%'';
        CREATE INDEX IX_ProjectIssues_ReportedById ON dbo.ProjectIssues(ReportedById);');
END;

IF COL_LENGTH(N'dbo.Updates', N'SubmittedById') IS NULL
    ALTER TABLE dbo.Updates ADD SubmittedById int NULL;

IF COL_LENGTH(N'dbo.ProjectIssues', N'DeletedAt') IS NULL
    ALTER TABLE dbo.ProjectIssues ADD DeletedAt datetime2 NULL;

IF COL_LENGTH(N'dbo.ProjectIssues', N'DeletedById') IS NULL
    ALTER TABLE dbo.ProjectIssues ADD DeletedById int NULL;

IF COL_LENGTH(N'dbo.ProjectIssues', N'SourceTaskId') IS NULL
    ALTER TABLE dbo.ProjectIssues ADD SourceTaskId int NULL;

IF COL_LENGTH(N'dbo.ProjectIssues', N'SourceMilestoneId') IS NULL
    ALTER TABLE dbo.ProjectIssues ADD SourceMilestoneId int NULL;

COMMIT TRANSACTION;
