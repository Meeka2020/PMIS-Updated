SET XACT_ABORT ON;
BEGIN TRANSACTION;

DECLARE @LockResult int;
EXEC @LockResult = sp_getapplock @Resource = N'PMIS.ResourceSchema', @LockMode = N'Exclusive', @LockOwner = N'Transaction';
IF @LockResult < 0 THROW 50000, 'Could not acquire the PMIS resource schema lock.', 1;

IF OBJECT_ID(N'dbo.InventoryResources', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.InventoryResources (
        Id int IDENTITY NOT NULL CONSTRAINT PK_InventoryResources PRIMARY KEY,
        Name nvarchar(120) NOT NULL,
        Category nvarchar(80) NOT NULL,
        Location nvarchar(100) NOT NULL,
        Department nvarchar(100) NOT NULL,
        Stock int NOT NULL,
        Allocated int NOT NULL,
        InUse int NOT NULL,
        CONSTRAINT CK_InventoryResources_Stock CHECK (Stock >= 0 AND Allocated >= 0 AND InUse >= 0 AND Allocated <= Stock - InUse)
    );
    CREATE UNIQUE INDEX IX_InventoryResources_Name_Location ON dbo.InventoryResources (Name, Location);
END;

IF OBJECT_ID(N'dbo.ResourceRequests', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ResourceRequests (
        Id int IDENTITY NOT NULL CONSTRAINT PK_ResourceRequests PRIMARY KEY,
        ResourceId int NOT NULL REFERENCES dbo.InventoryResources (Id),
        ProjectId int NOT NULL REFERENCES dbo.Projects (ProjectID),
        RequestedById int NOT NULL REFERENCES dbo.AspNetUsers (Id),
        Quantity int NOT NULL CONSTRAINT CK_ResourceRequests_Quantity CHECK (Quantity BETWEEN 1 AND 1000000),
        Purpose nvarchar(1000) NOT NULL,
        Status int NOT NULL,
        RequestedAt datetime2 NOT NULL,
        UpdatedAt datetime2 NOT NULL
    );
    CREATE INDEX IX_ResourceRequests_ResourceId ON dbo.ResourceRequests (ResourceId);
    CREATE INDEX IX_ResourceRequests_ProjectId ON dbo.ResourceRequests (ProjectId);
    CREATE INDEX IX_ResourceRequests_RequestedById ON dbo.ResourceRequests (RequestedById);
END;

IF OBJECT_ID(N'dbo.StockMovements', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.StockMovements (
        Id int IDENTITY NOT NULL CONSTRAINT PK_StockMovements PRIMARY KEY,
        ResourceId int NOT NULL REFERENCES dbo.InventoryResources (Id),
        RequestId int NULL REFERENCES dbo.ResourceRequests (Id),
        Type int NOT NULL,
        Quantity int NOT NULL CONSTRAINT CK_StockMovements_Quantity CHECK (Quantity BETWEEN 1 AND 1000000),
        RecordedAt datetime2 NOT NULL,
        Note nvarchar(300) NULL
    );
    CREATE INDEX IX_StockMovements_ResourceId ON dbo.StockMovements (ResourceId);
    CREATE INDEX IX_StockMovements_RequestId ON dbo.StockMovements (RequestId);
END;

IF COL_LENGTH(N'dbo.ResourceRequests', N'AllocationType') IS NULL
    ALTER TABLE dbo.ResourceRequests ADD AllocationType int NOT NULL
        CONSTRAINT DF_ResourceRequests_AllocationType DEFAULT (0);

IF COL_LENGTH(N'dbo.ResourceRequests', N'ReturnDueDate') IS NULL
    ALTER TABLE dbo.ResourceRequests ADD ReturnDueDate date NULL;

IF COL_LENGTH(N'dbo.ResourceRequests', N'ManagerName') IS NULL
    ALTER TABLE dbo.ResourceRequests ADD ManagerName nvarchar(150) NULL,
        ManagerPersonnelType int NULL, ManagerPersonnelNumber nvarchar(50) NULL;

IF COL_LENGTH(N'dbo.StockMovements', N'DeletedAt') IS NULL
    ALTER TABLE dbo.StockMovements ADD DeletedAt datetime2 NULL;

COMMIT TRANSACTION;
