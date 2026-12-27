/* Read-only preflight: run in the target database before deploying Backend Core.
   Investigate any returned rows; never auto-delete/merge user or vehicle history. */
SET NOCOUNT ON;

SELECT UPPER(LTRIM(RTRIM(Email))) AS NormalizedEmail, COUNT_BIG(*) AS DuplicateCount
FROM dbo.Users
GROUP BY UPPER(LTRIM(RTRIM(Email)))
HAVING COUNT_BIG(*) > 1;

SELECT UPPER(LTRIM(RTRIM(LicensePlate))) AS NormalizedPlate, COUNT_BIG(*) AS DuplicateCount
FROM dbo.Vehicle
GROUP BY UPPER(LTRIM(RTRIM(LicensePlate)))
HAVING COUNT_BIG(*) > 1;

IF EXISTS (SELECT 1 FROM dbo.Users GROUP BY UPPER(LTRIM(RTRIM(Email))) HAVING COUNT_BIG(*) > 1)
    OR EXISTS (SELECT 1 FROM dbo.Vehicle GROUP BY UPPER(LTRIM(RTRIM(LicensePlate))) HAVING COUNT_BIG(*) > 1)
    THROW 51000, 'Resolve duplicate normalized email/license plate identifiers before deploying Backend Core.', 1;
