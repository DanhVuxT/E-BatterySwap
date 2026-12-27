-- Additive role bootstrap for existing databases; never resets role/account state.
SET QUOTED_IDENTIFIER ON;
SET XACT_ABORT ON;
INSERT INTO dbo.Role (RoleCode, RoleName, IsActive)
SELECT v.RoleCode, v.RoleName, 1
FROM (VALUES ('ADMIN', N'Quản trị viên'), ('STAFF', N'Nhân viên'), ('CUSTOMER', N'Khách hàng')) v(RoleCode, RoleName)
WHERE NOT EXISTS (SELECT 1 FROM dbo.Role r WHERE r.RoleCode = v.RoleCode);
