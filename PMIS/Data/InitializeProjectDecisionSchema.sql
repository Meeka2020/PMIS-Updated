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

IF COL_LENGTH(N'dbo.ProjectDecisions', N'TargetId') IS NULL
    ALTER TABLE dbo.ProjectDecisions ADD
        TargetId int NOT NULL CONSTRAINT DF_ProjectDecisions_TargetId DEFAULT 0,
        TargetName nvarchar(200) NULL,
        ManagerReview bit NOT NULL CONSTRAINT DF_ProjectDecisions_ManagerReview DEFAULT 0,
        TargetVersion uniqueidentifier NULL,
        PreviousStartDate date NULL, ProposedResumeDate date NULL, ReviewDate date NULL,
        ScheduleImpact nvarchar(1000) NULL, PreviousStatus nvarchar(32) NULL,
        WasOverdue bit NOT NULL CONSTRAINT DF_ProjectDecisions_WasOverdue DEFAULT 0,
        ResolvedAt datetime2 NULL, ResolvedById int NULL, Resolution nvarchar(24) NULL, ResolutionReason nvarchar(1000) NULL;

IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ProjectDecisions') AND name = N'IX_ProjectDecisions_ProjectId_Kind')
    DROP INDEX IX_ProjectDecisions_ProjectId_Kind ON dbo.ProjectDecisions;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ProjectDecisions') AND name = N'IX_ProjectDecisions_ProjectId_Kind_TargetId')
    EXEC(N'CREATE UNIQUE INDEX IX_ProjectDecisions_ProjectId_Kind_TargetId ON dbo.ProjectDecisions (ProjectId, Kind, TargetId)
        WHERE Status = N''Submitted'';');

IF COL_LENGTH(N'dbo.Milestones', N'WorkStatus') IS NULL
    ALTER TABLE dbo.Milestones ADD WorkStatus nvarchar(24) NULL;
IF COL_LENGTH(N'dbo.ProjectDecisions', N'RevisesDeferralId') IS NULL
    ALTER TABLE dbo.ProjectDecisions ADD RevisesDeferralId int NULL;

-- Route open task and milestone requests (ProjectDecisionKind 5 and 6) to their project manager.
EXEC(N'UPDATE dbo.ProjectDecisions SET ManagerReview = 1, Version = NEWID()
       WHERE Kind IN (5, 6) AND Status = N''Submitted'' AND ManagerReview = 0;');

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

IF OBJECT_ID(N'dbo.CharterDecisions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.CharterDecisions (
        Id int IDENTITY PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE,
        SponsorId int NOT NULL,
        SubmittedAt datetime2 NULL,
        DecidedAt datetime2 NOT NULL,
        Status nvarchar(24) NOT NULL,
        DecisionNote nvarchar(1000) NULL
    );
    CREATE INDEX IX_CharterDecisions_SponsorId_DecidedAt ON dbo.CharterDecisions (SponsorId, DecidedAt);
END;

-- Import recorded decisions from installations that predate the history table.
INSERT INTO dbo.CharterDecisions (ProjectId, SponsorId, SubmittedAt, DecidedAt, Status, DecisionNote)
SELECT c.ProjectId, c.SponsorId, c.SubmittedAt, c.DecidedAt, c.Status, c.DecisionNote
FROM dbo.ProjectCharters c
WHERE c.SponsorId IS NOT NULL AND c.DecidedAt IS NOT NULL AND c.Status IN (N'Approved', N'Rejected')
    AND NOT EXISTS (SELECT 1 FROM dbo.CharterDecisions h WHERE h.ProjectId = c.ProjectId AND h.DecidedAt = c.DecidedAt);

COMMIT TRANSACTION;
