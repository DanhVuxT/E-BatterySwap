SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
BEGIN TRY
BEGIN TRANSACTION;
IF NOT EXISTS(SELECT 1 FROM dbo.SchemaVersion WITH (UPDLOCK,HOLDLOCK) WHERE VersionNumber=2)
BEGIN
CREATE TABLE dbo.AccountChallenge(
 Id uniqueidentifier NOT NULL PRIMARY KEY, UserId bigint NOT NULL REFERENCES dbo.Users(UserId),
 Purpose nvarchar(16) NOT NULL CHECK(Purpose IN ('VERIFY','RESET')), Digest nvarchar(64) NOT NULL,
 CreatedAt datetime2 NOT NULL, ExpiresAt datetime2 NOT NULL, ConsumedAt datetime2 NULL, SucceededAt datetime2 NULL,
 Attempts int NOT NULL CHECK(Attempts BETWEEN 0 AND 5));
CREATE INDEX IX_AccountChallenge_UserId_Purpose_CreatedAt ON dbo.AccountChallenge(UserId,Purpose,CreatedAt);
CREATE TABLE dbo.AccountMail(
 Id uniqueidentifier NOT NULL PRIMARY KEY, ChallengeId uniqueidentifier NOT NULL REFERENCES dbo.AccountChallenge(Id),
 Recipient nvarchar(254) NOT NULL, ProtectedBody nvarchar(max) NOT NULL, CreatedAt datetime2 NOT NULL,
 NextAttemptAt datetime2 NOT NULL, SentAt datetime2 NULL, Attempts int NOT NULL CHECK(Attempts BETWEEN 0 AND 5));
CREATE INDEX IX_AccountMail_Delivery ON dbo.AccountMail(SentAt,NextAttemptAt);
CREATE TABLE dbo.RevokedSession(Id nvarchar(64) NOT NULL PRIMARY KEY, ExpiresAt datetime2 NOT NULL);
INSERT dbo.SchemaVersion VALUES(2,SYSUTCDATETIME(),N'Stage 6 account challenges, mail outbox and session revocation');
END
COMMIT;
END TRY
BEGIN CATCH
IF @@TRANCOUNT>0 ROLLBACK;
THROW;
END CATCH;
