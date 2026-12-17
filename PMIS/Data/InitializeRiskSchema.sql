SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @LockResult int;
EXEC @LockResult = sp_getapplock @Resource = N'PMIS.RiskSchema', @LockMode = N'Exclusive', @LockOwner = N'Transaction';
IF @LockResult < 0 THROW 50000, 'Could not acquire the PMIS risk schema lock.', 1;

IF OBJECT_ID(N'dbo.ProjectRisks', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProjectRisks (
        Id int IDENTITY PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID),
        Title nvarchar(200) NOT NULL,
        Description nvarchar(4000) NOT NULL,
        Impact nvarchar(2000) NULL,
        ActionPlan nvarchar(4000) NULL,
        Owner nvarchar(100) NOT NULL,
        DueDate datetime2 NOT NULL,
        ReportedAt datetime2 NOT NULL,
        Likelihood int NOT NULL CHECK (Likelihood BETWEEN 1 AND 5),
        ImpactScore int NOT NULL CHECK (ImpactScore BETWEEN 1 AND 5),
        Status int NOT NULL,
        LinkedIssueId int NULL REFERENCES dbo.ProjectIssues(Id),
        Version uniqueidentifier NOT NULL
    );
    CREATE INDEX IX_ProjectRisks_ProjectId ON dbo.ProjectRisks(ProjectId);
END;

IF COL_LENGTH(N'dbo.ProjectRisks', N'SourceTaskId') IS NULL
    ALTER TABLE dbo.ProjectRisks ADD SourceTaskId int NULL;

IF COL_LENGTH(N'dbo.ProjectRisks', N'SourceMilestoneId') IS NULL
    ALTER TABLE dbo.ProjectRisks ADD SourceMilestoneId int NULL;

IF EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ProjectRisks')
    AND name = N'IX_ProjectRisks_SourceTaskId')
    DROP INDEX IX_ProjectRisks_SourceTaskId ON dbo.ProjectRisks;

IF OBJECT_ID(N'dbo.RiskUpdates', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.RiskUpdates (
        Id int IDENTITY PRIMARY KEY,
        ProjectRiskId int NOT NULL REFERENCES dbo.ProjectRisks(Id) ON DELETE CASCADE,
        PostedAt datetime2 NOT NULL,
        Author nvarchar(256) NOT NULL,
        Note nvarchar(2300) NOT NULL
    );
    CREATE INDEX IX_RiskUpdates_ProjectRiskId ON dbo.RiskUpdates(ProjectRiskId);
END;

IF COL_LENGTH(N'dbo.Projects', N'LastRiskAssessmentAt') IS NULL
    ALTER TABLE dbo.Projects ADD LastRiskAssessmentAt datetime2 NULL;

IF COL_LENGTH(N'dbo.ProjectRisks', N'SignalKey') IS NULL
    ALTER TABLE dbo.ProjectRisks ADD Kind int NULL, SourceModule nvarchar(80) NULL, SourceRecordId int NULL,
        SignalKey nvarchar(40) NULL, OwnerId int NULL, SystemClosedAt datetime2 NULL,
        Disposition int NOT NULL CONSTRAINT DF_ProjectRisks_Disposition DEFAULT 0;

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.ProjectRisks')
    AND name = N'IX_ProjectRisks_ProjectId_SignalKey')
    EXEC(N'CREATE UNIQUE INDEX IX_ProjectRisks_ProjectId_SignalKey ON dbo.ProjectRisks(ProjectId, SignalKey)
        WHERE SignalKey IS NOT NULL;');

EXEC(N'
    DECLARE @archived TABLE (Id int);
    DECLARE @now datetime2 = SYSUTCDATETIME();
    UPDATE dbo.ProjectRisks
       SET Status = 3, SystemClosedAt = @now, Version = NEWID()
    OUTPUT inserted.Id INTO @archived
    WHERE SignalKey IS NOT NULL AND Status IN (0, 1);
    INSERT dbo.RiskUpdates (ProjectRiskId, PostedAt, Author, Note)
    SELECT Id, @now, N''PMIS'', N''Archived the system-generated risk. Assigned project users now report risks and issues.''
    FROM @archived;');

IF OBJECT_ID(N'dbo.RiskInputs', N'U') IS NULL
    CREATE TABLE dbo.RiskInputs (
        ProjectId int PRIMARY KEY REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE,
        ActualCost decimal(18,2) NULL,
        AllocatedHours decimal(10,2) NULL,
        AvailableHours decimal(10,2) NULL,
        Version uniqueidentifier NOT NULL
    );

IF OBJECT_ID(N'dbo.ProjectDependencies', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProjectDependencies (
        Id int IDENTITY PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE,
        Title nvarchar(180) NOT NULL,
        PlannedDelivery date NULL,
        Delivered bit NOT NULL,
        Version uniqueidentifier NOT NULL
    );
    CREATE INDEX IX_ProjectDependencies_ProjectId ON dbo.ProjectDependencies(ProjectId);
END;

COMMIT TRANSACTION;
