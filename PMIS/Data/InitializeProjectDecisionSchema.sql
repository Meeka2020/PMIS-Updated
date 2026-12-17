SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @LockResult int;
EXEC @LockResult = sp_getapplock @Resource = N'PMIS.ProjectDecisionSchema',
    @LockMode = N'Exclusive', @LockOwner = N'Transaction';
IF @LockResult < 0 THROW 50000, 'Could not acquire the PMIS project decision schema lock.', 1;

IF OBJECT_ID(N'dbo.ProjectDecisions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProjectDecisions (
        Id int IDENTITY PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE,
        Kind int NOT NULL,
        Evidence nvarchar(4000) NOT NULL,
        Status nvarchar(24) NOT NULL,
        SubmittedById int NOT NULL,
        SubmittedAt datetime2 NOT NULL,
        DecidedById int NULL,
        DecidedAt datetime2 NULL,
        DecisionReason nvarchar(1000) NULL,
        Version uniqueidentifier NOT NULL
    );
    CREATE UNIQUE INDEX IX_ProjectDecisions_ProjectId_Kind ON dbo.ProjectDecisions (ProjectId, Kind)
        WHERE Status = N'Submitted';
END;

IF COL_LENGTH(N'dbo.ProjectDecisions', N'PreviousEndDate') IS NULL
    ALTER TABLE dbo.ProjectDecisions ADD PreviousEndDate date NULL, ProposedEndDate date NULL;
IF COL_LENGTH(N'dbo.ProjectDecisions', N'ExtensionSponsorId') IS NULL
    ALTER TABLE dbo.ProjectDecisions ADD ExtensionSponsorId int NULL;

IF COL_LENGTH(N'dbo.Tasks', N'DeletedAt') IS NULL
    ALTER TABLE dbo.Tasks ADD DeletedAt datetime2 NULL, DeletedById int NULL;

IF OBJECT_ID(N'dbo.ProjectDateChanges', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProjectDateChanges (
        Id int IDENTITY PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE,
        PreviousStartDate date NOT NULL,
        PreviousEndDate date NOT NULL,
        StartDate date NOT NULL,
        EndDate date NOT NULL,
        ChangedAt datetime2 NOT NULL,
        ChangedById int NOT NULL,
        Reason nvarchar(1000) NOT NULL
    );
    CREATE INDEX IX_ProjectDateChanges_ProjectId ON dbo.ProjectDateChanges(ProjectId);
END;

IF OBJECT_ID(N'dbo.MilestoneDateRequests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.MilestoneDateRequests (
        Id int IDENTITY PRIMARY KEY,
        MilestoneId int NOT NULL REFERENCES dbo.Milestones(Id) ON DELETE CASCADE,
        RequestedById int NOT NULL,
        RequestedAt datetime2 NOT NULL,
        PreviousDate date NOT NULL,
        ProposedDate date NOT NULL,
        Reason nvarchar(1000) NOT NULL,
        Status nvarchar(24) NOT NULL,
        DecidedById int NULL,
        DecidedAt datetime2 NULL,
        DecisionReason nvarchar(1000) NULL,
        Version uniqueidentifier NOT NULL
    );
    CREATE UNIQUE INDEX IX_MilestoneDateRequests_Pending ON dbo.MilestoneDateRequests(MilestoneId)
        WHERE Status = N'Submitted';
END;

COMMIT TRANSACTION;
