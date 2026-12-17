SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @LockResult int;
EXEC @LockResult = sp_getapplock @Resource = N'PMIS.AdministrationSchema',
    @LockMode = N'Exclusive', @LockOwner = N'Transaction';
IF @LockResult < 0 THROW 50000, 'Could not acquire the PMIS administration schema lock.', 1;

IF OBJECT_ID(N'dbo.AccountActivities', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AccountActivities (
        Id bigint IDENTITY NOT NULL CONSTRAINT PK_AccountActivities PRIMARY KEY,
        Kind int NOT NULL,
        UserId int NULL,
        OccurredAt datetime2 NOT NULL
    );
    CREATE INDEX IX_AccountActivities_OccurredAt ON dbo.AccountActivities (OccurredAt);
END;

IF COL_LENGTH(N'dbo.AspNetUsers', N'PersonnelType') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD PersonnelType int NULL;

IF COL_LENGTH(N'dbo.AspNetUsers', N'Division') BETWEEN 1 AND 299
    ALTER TABLE dbo.AspNetUsers ALTER COLUMN Division nvarchar(150) NULL;

IF COL_LENGTH(N'dbo.Projects', N'Division') BETWEEN 1 AND 299
    ALTER TABLE dbo.Projects ALTER COLUMN Division nvarchar(150) NOT NULL;

IF COL_LENGTH(N'dbo.AspNetUsers', N'PersonnelNumber') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD PersonnelNumber nvarchar(50) NULL;

IF COL_LENGTH(N'dbo.AspNetUsers', N'PoliceRank') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD PoliceRank int NULL;

IF COL_LENGTH(N'dbo.AspNetUsers', N'IsDeactivated') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD IsDeactivated bit NOT NULL CONSTRAINT DF_AspNetUsers_IsDeactivated DEFAULT (0);

IF OBJECT_ID(N'dbo.WorkspaceSettings', N'U') IS NULL
    CREATE TABLE dbo.WorkspaceSettings (
        Id int NOT NULL PRIMARY KEY CHECK (Id = 1),
        DefaultTaskAssigneeLimit int NOT NULL CHECK (DefaultTaskAssigneeLimit BETWEEN 1 AND 50),
        TeamCanSubmitDeliverables bit NOT NULL,
        TeamCanLogTaskIssues bit NOT NULL,
        UpdatedAt datetime2 NULL,
        UpdatedById int NULL,
        Version uniqueidentifier NOT NULL
    );

IF NOT EXISTS (SELECT 1 FROM dbo.WorkspaceSettings WHERE Id = 1)
    INSERT dbo.WorkspaceSettings (Id, DefaultTaskAssigneeLimit, TeamCanSubmitDeliverables, TeamCanLogTaskIssues, Version)
    VALUES (1, 5, 1, 1, NEWID());

IF COL_LENGTH(N'dbo.AspNetUsers', N'FullName') IS NULL
    ALTER TABLE dbo.AspNetUsers ADD FullName nvarchar(150) NULL;

DECLARE @Ictd nvarchar(150) = N'(ICTD) INFORMATION AND COMMUNICATIONS TECHNOLOGY DIVISION (TECHNOLOGY BRANCH)';
UPDATE dbo.AspNetUsers SET Division = @Ictd WHERE LTRIM(RTRIM(Division)) = N'ICTD';
UPDATE dbo.Projects SET Division = @Ictd WHERE LTRIM(RTRIM(Division)) = N'ICTD';

COMMIT TRANSACTION;
