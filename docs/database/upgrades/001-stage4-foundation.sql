/* Stage 4 technical storage. Safe to rerun after a successful commit. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
SET XACT_ABORT ON;

BEGIN TRY
    BEGIN TRANSACTION;

    IF OBJECT_ID(N'dbo.SchemaVersion', N'U') IS NULL
        CREATE TABLE dbo.SchemaVersion
        (
            VersionNumber INT NOT NULL CONSTRAINT PK_SchemaVersion PRIMARY KEY,
            AppliedAt DATETIME2(3) NOT NULL,
            Description NVARCHAR(200) NOT NULL
        );

    IF NOT EXISTS (SELECT 1 FROM dbo.SchemaVersion WITH (UPDLOCK, HOLDLOCK) WHERE VersionNumber = 1)
    BEGIN
        IF OBJECT_ID(N'dbo.Role', N'U') IS NULL OR OBJECT_ID(N'dbo.Alert', N'U') IS NULL
            THROW 51001, 'Stage 3 schema is required before stage 4 upgrade.', 1;

        IF OBJECT_ID(N'dbo.ApiRequestRecord', N'U') IS NOT NULL
            OR OBJECT_ID(N'dbo.SwapItemPlan', N'U') IS NOT NULL
            OR OBJECT_ID(N'dbo.ResourceReservation', N'U') IS NOT NULL
            OR OBJECT_ID(N'dbo.StationCredential', N'U') IS NOT NULL
            OR OBJECT_ID(N'dbo.CommandDelivery', N'U') IS NOT NULL
            OR OBJECT_ID(N'dbo.OperationAudit', N'U') IS NOT NULL
            OR COL_LENGTH(N'dbo.Alert', N'EpisodeKey') IS NOT NULL
            THROW 51002, 'Stage 4 objects exist without schema version; inspect the database before upgrading.', 1;

        CREATE TABLE dbo.ApiRequestRecord
        (
            ApiRequestRecordId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ApiRequestRecord PRIMARY KEY,
            ActorScope NVARCHAR(100) NOT NULL,
            OperationCode VARCHAR(50) NOT NULL,
            IdempotencyKey VARCHAR(100) NOT NULL,
            RequestHash CHAR(64) NOT NULL,
            ResourceType VARCHAR(50) NULL,
            ResourceId BIGINT NULL,
            ResponseStatus SMALLINT NULL,
            ResponseJson NVARCHAR(MAX) NULL,
            CreatedAt DATETIME2(3) NOT NULL,
            ExpiresAt DATETIME2(3) NOT NULL,
            CONSTRAINT UQ_ApiRequestRecord_Scope_Operation_Key UNIQUE (ActorScope, OperationCode, IdempotencyKey),
            CONSTRAINT CK_ApiRequestRecord_Expiry CHECK (ExpiresAt > CreatedAt),
            CONSTRAINT CK_ApiRequestRecord_ResponseStatus CHECK (ResponseStatus IS NULL OR ResponseStatus BETWEEN 200 AND 599)
        );
        CREATE INDEX IX_ApiRequestRecord_ExpiresAt ON dbo.ApiRequestRecord(ExpiresAt);

        CREATE TABLE dbo.SwapItemPlan
        (
            SwapItemId BIGINT NOT NULL CONSTRAINT PK_SwapItemPlan PRIMARY KEY,
            ExpectedReturnedBatteryId BIGINT NOT NULL,
            PlannedIssuedBatteryId BIGINT NOT NULL,
            PlannedReturnSlotId BIGINT NOT NULL,
            PlannedIssueSlotId BIGINT NOT NULL,
            CreatedAt DATETIME2(3) NOT NULL,
            CONSTRAINT FK_SwapItemPlan_Item FOREIGN KEY (SwapItemId) REFERENCES dbo.SwapItem(SwapItemId),
            CONSTRAINT FK_SwapItemPlan_ReturnBattery FOREIGN KEY (ExpectedReturnedBatteryId) REFERENCES dbo.Battery(BatteryId),
            CONSTRAINT FK_SwapItemPlan_IssueBattery FOREIGN KEY (PlannedIssuedBatteryId) REFERENCES dbo.Battery(BatteryId),
            CONSTRAINT FK_SwapItemPlan_ReturnSlot FOREIGN KEY (PlannedReturnSlotId) REFERENCES dbo.Slot(SlotId),
            CONSTRAINT FK_SwapItemPlan_IssueSlot FOREIGN KEY (PlannedIssueSlotId) REFERENCES dbo.Slot(SlotId),
            CONSTRAINT CK_SwapItemPlan_DifferentBattery CHECK (ExpectedReturnedBatteryId <> PlannedIssuedBatteryId),
            CONSTRAINT CK_SwapItemPlan_DifferentSlot CHECK (PlannedReturnSlotId <> PlannedIssueSlotId)
        );

        CREATE TABLE dbo.ResourceReservation
        (
            ReservationId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_ResourceReservation PRIMARY KEY,
            ResourceType VARCHAR(20) NOT NULL,
            ResourceId BIGINT NOT NULL,
            BatteryId BIGINT NULL,
            SlotId BIGINT NULL,
            VehicleId BIGINT NULL,
            StationId BIGINT NULL,
            OwnerType VARCHAR(30) NOT NULL,
            OwnerId BIGINT NOT NULL,
            CreatedAt DATETIME2(3) NOT NULL,
            ReleasedAt DATETIME2(3) NULL,
            ReleaseReason NVARCHAR(255) NULL,
            CONSTRAINT CK_ResourceReservation_ResourceType CHECK (ResourceType IN ('BATTERY', 'SLOT', 'VEHICLE', 'STATION')),
            CONSTRAINT CK_ResourceReservation_OwnerType CHECK (OwnerType IN ('SWAP', 'CHARGING')),
            CONSTRAINT FK_ResourceReservation_Battery FOREIGN KEY (BatteryId) REFERENCES dbo.Battery(BatteryId),
            CONSTRAINT FK_ResourceReservation_Slot FOREIGN KEY (SlotId) REFERENCES dbo.Slot(SlotId),
            CONSTRAINT FK_ResourceReservation_Vehicle FOREIGN KEY (VehicleId) REFERENCES dbo.Vehicle(VehicleId),
            CONSTRAINT FK_ResourceReservation_Station FOREIGN KEY (StationId) REFERENCES dbo.Station(StationId),
            CONSTRAINT CK_ResourceReservation_Target CHECK
            (
                (ResourceType = 'BATTERY' AND BatteryId = ResourceId AND SlotId IS NULL AND VehicleId IS NULL AND StationId IS NULL)
                OR (ResourceType = 'SLOT' AND SlotId = ResourceId AND BatteryId IS NULL AND VehicleId IS NULL AND StationId IS NULL)
                OR (ResourceType = 'VEHICLE' AND VehicleId = ResourceId AND BatteryId IS NULL AND SlotId IS NULL AND StationId IS NULL)
                OR (ResourceType = 'STATION' AND StationId = ResourceId AND BatteryId IS NULL AND SlotId IS NULL AND VehicleId IS NULL)
            ),
            CONSTRAINT CK_ResourceReservation_Time CHECK (ReleasedAt IS NULL OR ReleasedAt >= CreatedAt),
            CONSTRAINT CK_ResourceReservation_ReleaseReason CHECK ((ReleasedAt IS NULL AND ReleaseReason IS NULL) OR ReleasedAt IS NOT NULL)
        );
        CREATE UNIQUE INDEX UX_ResourceReservation_ActiveResource
            ON dbo.ResourceReservation(ResourceType, ResourceId) WHERE ReleasedAt IS NULL;
        CREATE INDEX IX_ResourceReservation_Owner ON dbo.ResourceReservation(OwnerType, OwnerId);

        CREATE TABLE dbo.StationCredential
        (
            CredentialId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_StationCredential PRIMARY KEY,
            StationId BIGINT NOT NULL,
            KeyIdentifier VARCHAR(100) NOT NULL,
            SecretHash VARBINARY(32) NOT NULL,
            CreatedAt DATETIME2(3) NOT NULL,
            RevokedAt DATETIME2(3) NULL,
            CONSTRAINT UQ_StationCredential_KeyIdentifier UNIQUE (KeyIdentifier),
            CONSTRAINT FK_StationCredential_Station FOREIGN KEY (StationId) REFERENCES dbo.Station(StationId),
            CONSTRAINT CK_StationCredential_Time CHECK (RevokedAt IS NULL OR RevokedAt >= CreatedAt)
        );
        CREATE INDEX IX_StationCredential_StationId ON dbo.StationCredential(StationId);

        CREATE TABLE dbo.CommandDelivery
        (
            CommandId BIGINT NOT NULL CONSTRAINT PK_CommandDelivery PRIMARY KEY,
            ClaimToken UNIQUEIDENTIFIER NULL,
            LeaseUntil DATETIME2(3) NULL,
            AttemptCount TINYINT NOT NULL CONSTRAINT DF_CommandDelivery_AttemptCount DEFAULT (0),
            DeadlineAt DATETIME2(3) NOT NULL,
            LastClaimedAt DATETIME2(3) NULL,
            CONSTRAINT FK_CommandDelivery_Command FOREIGN KEY (CommandId) REFERENCES dbo.StationCommand(CommandId),
            CONSTRAINT CK_CommandDelivery_Attempts CHECK (AttemptCount BETWEEN 0 AND 3),
            CONSTRAINT CK_CommandDelivery_Lease CHECK ((ClaimToken IS NULL AND LeaseUntil IS NULL) OR (ClaimToken IS NOT NULL AND LeaseUntil IS NOT NULL))
        );
        CREATE INDEX IX_CommandDelivery_LeaseUntil ON dbo.CommandDelivery(LeaseUntil);

        CREATE TABLE dbo.OperationAudit
        (
            AuditId BIGINT IDENTITY(1,1) NOT NULL CONSTRAINT PK_OperationAudit PRIMARY KEY,
            ActorUserId BIGINT NULL,
            ActorStationId BIGINT NULL,
            OperationCode VARCHAR(50) NOT NULL,
            EntityType VARCHAR(50) NOT NULL,
            EntityId BIGINT NOT NULL,
            Reason NVARCHAR(255) NULL,
            CorrelationId VARCHAR(100) NULL,
            OccurredAt DATETIME2(3) NOT NULL,
            CONSTRAINT FK_OperationAudit_User FOREIGN KEY (ActorUserId) REFERENCES dbo.Users(UserId),
            CONSTRAINT FK_OperationAudit_Station FOREIGN KEY (ActorStationId) REFERENCES dbo.Station(StationId),
            CONSTRAINT CK_OperationAudit_Actor CHECK ((CASE WHEN ActorUserId IS NULL THEN 0 ELSE 1 END) + (CASE WHEN ActorStationId IS NULL THEN 0 ELSE 1 END) = 1)
        );
        CREATE INDEX IX_OperationAudit_Entity ON dbo.OperationAudit(EntityType, EntityId, OccurredAt DESC);

        ALTER TABLE dbo.Alert ADD EpisodeKey VARCHAR(150) NULL;
        ALTER TABLE dbo.Alert ADD RowVersion ROWVERSION NOT NULL;
        EXEC(N'CREATE UNIQUE INDEX UX_Alert_OpenEpisode ON dbo.Alert(StationId, EpisodeKey)
            WHERE EpisodeKey IS NOT NULL AND Status <> ''RESOLVED''');
        CREATE UNIQUE INDEX UX_SwapSession_OneOpenPerStation ON dbo.SwapSession(StationId)
            WHERE EndedAt IS NULL;

        INSERT dbo.SchemaVersion(VersionNumber, AppliedAt, Description)
        VALUES (1, SYSUTCDATETIME(), N'Stage 4 technical foundation');
    END;

    COMMIT TRANSACTION;
END TRY
BEGIN CATCH
    IF @@TRANCOUNT > 0 ROLLBACK TRANSACTION;
    THROW;
END CATCH;
