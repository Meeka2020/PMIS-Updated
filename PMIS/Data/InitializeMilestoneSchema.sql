SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @LockResult int;
EXEC @LockResult = sp_getapplock @Resource = N'PMIS.MilestoneSchema',
    @LockMode = N'Exclusive', @LockOwner = N'Transaction';
IF @LockResult < 0 THROW 50000, 'Could not acquire the PMIS milestone schema lock.', 1;

IF OBJECT_ID(N'dbo.Milestones', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Milestones (
        Id int IDENTITY NOT NULL CONSTRAINT PK_Milestones PRIMARY KEY,
        ProjectId int NOT NULL,
        Title nvarchar(200) NOT NULL,
        TargetDate date NOT NULL,
        Completed bit NOT NULL,
        Version uniqueidentifier NOT NULL,
        CONSTRAINT FK_Milestones_Projects_ProjectId FOREIGN KEY (ProjectId)
            REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE
    );
    CREATE INDEX IX_Milestones_ProjectId ON dbo.Milestones (ProjectId);
END;

IF COL_LENGTH(N'dbo.Tasks', N'MilestoneId') IS NULL
BEGIN
    ALTER TABLE dbo.Tasks ADD MilestoneId int NULL;
    EXEC(N'ALTER TABLE dbo.Tasks ADD CONSTRAINT FK_Tasks_Milestones_MilestoneId
        FOREIGN KEY (MilestoneId) REFERENCES dbo.Milestones(Id);
        CREATE INDEX IX_Tasks_MilestoneId ON dbo.Tasks (MilestoneId);');
END;

IF COL_LENGTH(N'dbo.Milestones', N'Phase') IS NULL
    ALTER TABLE dbo.Milestones ADD Phase int NULL
        CONSTRAINT CK_Milestones_Phase CHECK (Phase BETWEEN 1 AND 8);

IF COL_LENGTH(N'dbo.Milestones', N'OwnerId') IS NULL
    ALTER TABLE dbo.Milestones ADD OwnerId int NULL
        CONSTRAINT FK_Milestones_AspNetUsers_OwnerId REFERENCES dbo.AspNetUsers(Id);

IF COL_LENGTH(N'dbo.Projects', N'TaskAssigneeLimit') IS NULL
    ALTER TABLE dbo.Projects ADD TaskAssigneeLimit int NOT NULL
        CONSTRAINT DF_Projects_TaskAssigneeLimit DEFAULT (5)
        CONSTRAINT CK_Projects_TaskAssigneeLimit CHECK (TaskAssigneeLimit >= 1);

IF COLUMNPROPERTY(OBJECT_ID(N'dbo.Tasks'), N'AssigneeId', 'AllowsNull') = 0
    ALTER TABLE dbo.Tasks ALTER COLUMN AssigneeId int NULL;

IF COL_LENGTH(N'dbo.Projects', N'BoardPhaseMask') IS NULL
    ALTER TABLE dbo.Projects ADD BoardPhaseMask int NOT NULL
        CONSTRAINT DF_Projects_BoardPhaseMask DEFAULT (0);

IF COL_LENGTH(N'dbo.Tasks', N'BoardPhase') IS NULL
    ALTER TABLE dbo.Tasks ADD BoardPhase int NULL
        CONSTRAINT CK_Tasks_BoardPhase CHECK (BoardPhase BETWEEN 1 AND 8);

IF COL_LENGTH(N'dbo.Projects', N'BoardPhaseNames') IS NULL
    ALTER TABLE dbo.Projects ADD BoardPhaseNames nvarchar(max) NULL;

IF COL_LENGTH(N'dbo.Projects', N'BoardPhaseLayout') IS NULL
    ALTER TABLE dbo.Projects ADD BoardPhaseLayout nvarchar(max) NULL;

IF OBJECT_ID(N'dbo.TaskAssignees', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaskAssignees (
        TaskId int NOT NULL,
        UserId int NOT NULL,
        CONSTRAINT PK_TaskAssignees PRIMARY KEY (TaskId, UserId),
        CONSTRAINT FK_TaskAssignees_Tasks FOREIGN KEY (TaskId) REFERENCES dbo.Tasks(Id) ON DELETE CASCADE,
        CONSTRAINT FK_TaskAssignees_Users FOREIGN KEY (UserId) REFERENCES dbo.AspNetUsers(Id)
    );
    CREATE INDEX IX_TaskAssignees_UserId ON dbo.TaskAssignees(UserId);
END;

IF COL_LENGTH(N'dbo.Tasks', N'Priority') IS NULL
    ALTER TABLE dbo.Tasks ADD Priority nvarchar(16) NOT NULL CONSTRAINT DF_Tasks_Priority DEFAULT (N'Normal');

IF COL_LENGTH(N'dbo.Tasks', N'ShowChecklistOnBoard') IS NULL
    ALTER TABLE dbo.Tasks ADD ShowChecklistOnBoard bit NOT NULL CONSTRAINT DF_Tasks_ShowChecklistOnBoard DEFAULT (0);

IF OBJECT_ID(N'dbo.TaskChecklistItems', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaskChecklistItems (
        Id int IDENTITY NOT NULL CONSTRAINT PK_TaskChecklistItems PRIMARY KEY,
        TaskId int NOT NULL,
        [Text] nvarchar(200) NOT NULL,
        Completed bit NOT NULL,
        CONSTRAINT FK_TaskChecklistItems_Tasks FOREIGN KEY (TaskId) REFERENCES dbo.Tasks(Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_TaskChecklistItems_TaskId ON dbo.TaskChecklistItems(TaskId);
END;

IF COL_LENGTH(N'dbo.TaskChecklistItems', N'Position') IS NULL
    ALTER TABLE dbo.TaskChecklistItems ADD Position int NOT NULL CONSTRAINT DF_TaskChecklistItems_Position DEFAULT (0);

IF OBJECT_ID(N'dbo.TaskComments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaskComments (
        Id int IDENTITY NOT NULL CONSTRAINT PK_TaskComments PRIMARY KEY,
        TaskId int NOT NULL,
        AuthorId int NOT NULL,
        CreatedAt datetime2 NOT NULL,
        [Text] nvarchar(2000) NOT NULL,
        CONSTRAINT FK_TaskComments_Tasks FOREIGN KEY (TaskId) REFERENCES dbo.Tasks(Id) ON DELETE CASCADE
    );
    CREATE INDEX IX_TaskComments_TaskId ON dbo.TaskComments(TaskId);
END;

IF COL_LENGTH(N'dbo.TaskComments', N'IsDeliverable') IS NULL
    ALTER TABLE dbo.TaskComments ADD IsDeliverable bit NOT NULL CONSTRAINT DF_TaskComments_IsDeliverable DEFAULT (0);

IF COL_LENGTH(N'dbo.TaskComments', N'IsPrivateUpdate') IS NULL
    ALTER TABLE dbo.TaskComments ADD IsPrivateUpdate bit NOT NULL CONSTRAINT DF_TaskComments_IsPrivateUpdate DEFAULT (0);

IF COL_LENGTH(N'dbo.TaskComments', N'DeletedAt') IS NULL
    ALTER TABLE dbo.TaskComments ADD DeletedAt datetime2 NULL;

IF COL_LENGTH(N'dbo.TaskComments', N'DeletedById') IS NULL
    ALTER TABLE dbo.TaskComments ADD DeletedById int NULL;

UPDATE dbo.Tasks SET Status = N'On Hold', Version = NEWID() WHERE Status = N'Blocked';

IF OBJECT_ID(N'dbo.ProjectCharters', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ProjectCharters (
        ProjectId int NOT NULL CONSTRAINT PK_ProjectCharters PRIMARY KEY,
        SponsorId int NULL,
        Content nvarchar(4000) NULL,
        Status nvarchar(24) NOT NULL,
        SubmittedBy int NULL,
        SubmittedAt datetime2 NULL,
        DecidedAt datetime2 NULL,
        DecisionNote nvarchar(1000) NULL,
        Version uniqueidentifier NOT NULL,
        CONSTRAINT FK_ProjectCharters_Projects FOREIGN KEY (ProjectId) REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE
    );
END;

IF COL_LENGTH(N'dbo.ProjectCharters', N'ManagerJustification') IS NULL
    ALTER TABLE dbo.ProjectCharters ADD ManagerJustification nvarchar(2000) NULL;

IF OBJECT_ID(N'dbo.PhaseReviews', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PhaseReviews (
        Id int IDENTITY NOT NULL CONSTRAINT PK_PhaseReviews PRIMARY KEY,
        ProjectId int NOT NULL REFERENCES dbo.Projects(ProjectID) ON DELETE CASCADE,
        Phase int NOT NULL,
        Evidence nvarchar(4000) NOT NULL,
        CompletedWork nvarchar(max) NOT NULL,
        Status nvarchar(24) NOT NULL,
        SubmittedBy int NOT NULL,
        SubmittedAt datetime2 NOT NULL,
        DecidedBy int NULL,
        DecidedAt datetime2 NULL,
        DecisionNote nvarchar(1000) NULL,
        Version uniqueidentifier NOT NULL
    );
    CREATE UNIQUE INDEX IX_PhaseReviews_ProjectId_Phase ON dbo.PhaseReviews(ProjectId, Phase)
        WHERE Status <> N'Rejected';
END;

IF COL_LENGTH(N'dbo.PhaseReviews', N'Picture') IS NULL
    ALTER TABLE dbo.PhaseReviews ADD Picture varbinary(max) NULL, PictureType nvarchar(16) NULL;

IF COL_LENGTH(N'dbo.PhaseReviews', N'EvidenceDetailsJson') IS NULL
    ALTER TABLE dbo.PhaseReviews ADD EvidenceDetailsJson nvarchar(max) NULL;

IF OBJECT_ID(N'dbo.PhaseEvidenceDocuments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PhaseEvidenceDocuments (
        Id int IDENTITY NOT NULL CONSTRAINT PK_PhaseEvidenceDocuments PRIMARY KEY,
        PhaseReviewId int NOT NULL REFERENCES dbo.PhaseReviews(Id) ON DELETE CASCADE,
        FileName nvarchar(180) NOT NULL,
        ContentType nvarchar(32) NOT NULL,
        Content varbinary(max) NOT NULL
    );
    CREATE INDEX IX_PhaseEvidenceDocuments_PhaseReviewId ON dbo.PhaseEvidenceDocuments(PhaseReviewId);
END;

IF OBJECT_ID(N'dbo.TaskWorkUpdates', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.TaskWorkUpdates (
        Id int IDENTITY PRIMARY KEY,
        TaskId int NOT NULL REFERENCES dbo.Tasks(Id) ON DELETE CASCADE,
        AuthorId int NOT NULL,
        CreatedAt datetime2 NOT NULL,
        Changes nvarchar(500) NULL,
        Note nvarchar(4000) NULL
    );
    CREATE INDEX IX_TaskWorkUpdates_TaskId_CreatedAt_Id ON dbo.TaskWorkUpdates(TaskId, CreatedAt, Id);
END;

IF COL_LENGTH(N'dbo.TaskWorkUpdates', N'NoteAudience') IS NULL
    ALTER TABLE dbo.TaskWorkUpdates ADD NoteAudience int NULL;
IF COL_LENGTH(N'dbo.TaskWorkUpdates', N'AuthorRole') IS NULL
    ALTER TABLE dbo.TaskWorkUpdates ADD AuthorRole nvarchar(80) NULL;
IF COL_LENGTH(N'dbo.TaskWorkUpdates', N'SubmissionKey') IS NULL
    ALTER TABLE dbo.TaskWorkUpdates ADD SubmissionKey uniqueidentifier NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.TaskWorkUpdates')
               AND name = N'IX_TaskWorkUpdates_SubmissionKey')
    EXEC(N'CREATE UNIQUE INDEX IX_TaskWorkUpdates_SubmissionKey ON dbo.TaskWorkUpdates(SubmissionKey)
           WHERE SubmissionKey IS NOT NULL;');

IF COL_LENGTH(N'dbo.Projects', N'TeamLeadId') IS NULL
    ALTER TABLE dbo.Projects ADD TeamLeadId int NULL;
IF OBJECT_ID(N'dbo.FK_Projects_AspNetUsers_TeamLeadId', N'F') IS NULL
    EXEC(N'ALTER TABLE dbo.Projects ADD CONSTRAINT FK_Projects_AspNetUsers_TeamLeadId
        FOREIGN KEY (TeamLeadId) REFERENCES dbo.AspNetUsers(Id);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID(N'dbo.Projects') AND name = N'IX_Projects_TeamLeadId')
    EXEC(N'CREATE INDEX IX_Projects_TeamLeadId ON dbo.Projects(TeamLeadId);');

COMMIT TRANSACTION;
