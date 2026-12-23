IF COL_LENGTH('dbo.Updates', 'TaskId') IS NULL
    ALTER TABLE dbo.Updates ADD TaskId int NULL;
IF COL_LENGTH('dbo.Updates', 'MilestoneId') IS NULL
    ALTER TABLE dbo.Updates ADD MilestoneId int NULL;

IF OBJECT_ID('dbo.FK_Updates_Tasks_TaskId', 'F') IS NULL
    EXEC(N'ALTER TABLE dbo.Updates ADD CONSTRAINT FK_Updates_Tasks_TaskId
        FOREIGN KEY (TaskId) REFERENCES dbo.Tasks(Id);');
IF OBJECT_ID('dbo.FK_Updates_Milestones_MilestoneId', 'F') IS NULL
    EXEC(N'ALTER TABLE dbo.Updates ADD CONSTRAINT FK_Updates_Milestones_MilestoneId
        FOREIGN KEY (MilestoneId) REFERENCES dbo.Milestones(Id);');

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Updates') AND name = 'IX_Updates_TaskId')
    EXEC(N'CREATE INDEX IX_Updates_TaskId ON dbo.Updates(TaskId);');
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE object_id = OBJECT_ID('dbo.Updates') AND name = 'IX_Updates_MilestoneId')
    EXEC(N'CREATE INDEX IX_Updates_MilestoneId ON dbo.Updates(MilestoneId);');
