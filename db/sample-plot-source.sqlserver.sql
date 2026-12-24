-- RUN THIS ON SQL SERVER. It does not work on Oracle.
-- DEVELOPMENT ONLY. Invented plots and people, so that the portal runs without the organisation's database.
-- This table is simpler than the real MEM_PLOT. Only the VIEW's column names matter to the portal.
IF OBJECT_ID('dbo.MEM_PLOT') IS NULL
CREATE TABLE dbo.MEM_PLOT (
    PLOT_ID int NOT NULL PRIMARY KEY, PROJECT_ID nvarchar(50) NOT NULL, PROJECT_NAME nvarchar(200) NOT NULL,
    PLOT_NO nvarchar(50) NOT NULL, BLOCK nvarchar(50) NOT NULL, PLOT_SIZE nvarchar(50) NOT NULL,
    AREA_SQFT decimal(18,2) NOT NULL, CATEGORY nvarchar(50) NULL, MEMBER_NAME nvarchar(200) NOT NULL,
    CNIC nvarchar(20) NOT NULL, MOBILE_NO nvarchar(30) NULL);
GO
IF NOT EXISTS (SELECT 1 FROM dbo.MEM_PLOT)
INSERT INTO dbo.MEM_PLOT VALUES
 (1, N'P1', N'Union Green 1', N'101', N'A', N'5 Marla', 1125, N'Residential', N'Sample Customer One',   N'00000-0000001-1', N'03000000001'),
 (2, N'P1', N'Union Green 1', N'102', N'A', N'10 Marla', 2250, N'Residential', N'Sample Customer Two',   N'00000-0000002-2', N'03000000002'),
 (3, N'P1', N'Union Green 1', N'12-B', N'C', N'1 Kanal', 4500, N'Corner', N'Sample Customer Three', N'00000-0000003-3', N'03000000003'),
 (4, N'P2', N'Union Town', N'101', N'A', N'5 Marla', 1125, N'Residential', N'Sample Customer Four',  N'00000-0000004-4', N'03000000004'),
 (5, N'P2', N'Union Town', N'7',   N'Commercial', N'4 Marla', 900, N'Commercial', N'Sample Customer Five', N'00000-0000005-5', NULL);
GO
CREATE OR ALTER VIEW dbo.VW_ARCH_PLOT_INFO AS
SELECT CAST(PLOT_ID AS nvarchar(50)) AS PLOT_REF, PROJECT_ID, PROJECT_NAME, PLOT_NO, BLOCK, PLOT_SIZE,
       AREA_SQFT AS PLOT_AREA_SQFT, CATEGORY AS PLOT_CATEGORY, MEMBER_NAME AS CUSTOMER_NAME, CNIC, MOBILE_NO AS CONTACT_NO
FROM dbo.MEM_PLOT;
GO
