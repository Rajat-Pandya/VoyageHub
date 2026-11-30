-- =====================================================================
-- VoyageHub Presentation Demo Data Patch (Idempotent & Safe for Prod)
-- =====================================================================
-- Purpose:
--   Seeds rich, time-relative (last 6 months) travel requests, approvals,
--   itinerary segments, hotel stays, expenses, support tickets, and audit
--   logs so all role dashboards and Admin Analytics populate logically.
--
-- Safety:
--   - No DROP/TRUNCATE; no USE [DbName] (Azure SQL compatible).
--   - Never overwrites existing user PasswordHash values.
--   - Checks RequestCode / TicketCode before inserting (idempotent).
--   - Uses SYSUTCDATETIME() relative offsets so the 6-month Analytics
--     window is always populated regardless of when the script runs.
-- =====================================================================

SET NOCOUNT ON;
SET XACT_ABORT ON;

BEGIN TRANSACTION;

-- 1. Resolve or ensure Departments
DECLARE @DeptSales UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.DEPARTMENTS WHERE Name = 'Sales');
DECLARE @DeptEng   UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.DEPARTMENTS WHERE Name = 'Engineering');
DECLARE @DeptHR    UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.DEPARTMENTS WHERE Name = 'HR');
DECLARE @DeptExec  UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.DEPARTMENTS WHERE Name = 'Executive');

IF @DeptSales IS NULL BEGIN SET @DeptSales = NEWID(); INSERT INTO dbo.DEPARTMENTS (Id, Name) VALUES (@DeptSales, 'Sales'); END
IF @DeptEng   IS NULL BEGIN SET @DeptEng   = NEWID(); INSERT INTO dbo.DEPARTMENTS (Id, Name) VALUES (@DeptEng,   'Engineering'); END
IF @DeptHR    IS NULL BEGIN SET @DeptHR    = NEWID(); INSERT INTO dbo.DEPARTMENTS (Id, Name) VALUES (@DeptHR,    'HR'); END
IF @DeptExec  IS NULL BEGIN SET @DeptExec  = NEWID(); INSERT INTO dbo.DEPARTMENTS (Id, Name) VALUES (@DeptExec,  'Executive'); END

-- 2. Resolve existing Users (and backfill EmployeeCode / PhoneNumber / HomeCity only if NULL)
DECLARE @UserAdmin  UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.USERS WHERE Email = 'admin@voyagehub.in');
DECLARE @UserMgr    UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.USERS WHERE Email = 'priya.nair@voyagehub.in');
DECLARE @UserFin    UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.USERS WHERE Email = 'vikram.malhotra@voyagehub.in');
DECLARE @UserRohan  UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.USERS WHERE Email = 'rohan.sharma@voyagehub.in');
DECLARE @UserSarah  UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.USERS WHERE Email = 'sarah@voyagehub.io');
DECLARE @UserLisa   UNIQUEIDENTIFIER = (SELECT TOP 1 Id FROM dbo.USERS WHERE Email = 'lisa@voyagehub.io');

-- Fallback to any user of matching role if specific demo emails were renamed in prod
IF @UserAdmin IS NULL SET @UserAdmin = (SELECT TOP 1 Id FROM dbo.USERS WHERE Role = 'Admin');
IF @UserMgr   IS NULL SET @UserMgr   = (SELECT TOP 1 Id FROM dbo.USERS WHERE Role = 'Manager');
IF @UserFin   IS NULL SET @UserFin   = (SELECT TOP 1 Id FROM dbo.USERS WHERE Role = 'Finance');
IF @UserRohan IS NULL SET @UserRohan = (SELECT TOP 1 Id FROM dbo.USERS WHERE Role = 'Employee');
IF @UserSarah IS NULL SET @UserSarah = COALESCE((SELECT TOP 1 Id FROM dbo.USERS WHERE Role = 'Employee' AND Id <> @UserRohan), @UserRohan);
IF @UserLisa  IS NULL SET @UserLisa  = COALESCE((SELECT TOP 1 Id FROM dbo.USERS WHERE Role = 'Employee' AND Id NOT IN (@UserRohan, @UserSarah)), @UserRohan);

IF @UserAdmin IS NULL OR @UserMgr IS NULL OR @UserFin IS NULL OR @UserRohan IS NULL
BEGIN
    RAISERROR('Required baseline users (Admin, Manager, Finance, Employee) do not exist in dbo.USERS. Run base schema first.', 16, 1);
END

-- Enrich profile directory fields only when NULL
UPDATE dbo.USERS SET
    EmployeeCode = COALESCE(EmployeeCode, 'VH-EXEC-0001'),
    PhoneNumber  = COALESCE(PhoneNumber,  '+91 98201 10001'),
    HomeCity     = COALESCE(HomeCity,     'Mumbai (BOM)')
WHERE Id = @UserAdmin;

UPDATE dbo.USERS SET
    EmployeeCode = COALESCE(EmployeeCode, 'VH-MGR-0102'),
    PhoneNumber  = COALESCE(PhoneNumber,  '+91 98201 10102'),
    HomeCity     = COALESCE(HomeCity,     'Bengaluru (BLR)')
WHERE Id = @UserMgr;

UPDATE dbo.USERS SET
    EmployeeCode = COALESCE(EmployeeCode, 'VH-FIN-0201'),
    PhoneNumber  = COALESCE(PhoneNumber,  '+91 98201 10201'),
    HomeCity     = COALESCE(HomeCity,     'Mumbai (BOM)')
WHERE Id = @UserFin;

UPDATE dbo.USERS SET
    EmployeeCode = COALESCE(EmployeeCode, 'VH-EMP-1042'),
    PhoneNumber  = COALESCE(PhoneNumber,  '+91 98201 44521'),
    HomeCity     = COALESCE(HomeCity,     'Delhi (DEL)')
WHERE Id = @UserRohan;

IF @UserSarah <> @UserRohan
UPDATE dbo.USERS SET
    EmployeeCode = COALESCE(EmployeeCode, 'VH-EMP-1088'),
    PhoneNumber  = COALESCE(PhoneNumber,  '+91 98450 22190'),
    HomeCity     = COALESCE(HomeCity,     'Bengaluru (BLR)')
WHERE Id = @UserSarah;

IF @UserLisa <> @UserRohan AND @UserLisa <> @UserSarah
UPDATE dbo.USERS SET
    EmployeeCode = COALESCE(EmployeeCode, 'VH-EMP-1095'),
    PhoneNumber  = COALESCE(PhoneNumber,  '+91 98111 77340'),
    HomeCity     = COALESCE(HomeCity,     'Hyderabad (HYD)')
WHERE Id = @UserLisa;

-- Time anchors (UTC) across the last 6 months
DECLARE @Now DATETIME2 = SYSUTCDATETIME();
DECLARE @M0  DATETIME2 = DATEADD(DAY, -3,  @Now); -- Current month
DECLARE @M1  DATETIME2 = DATEADD(MONTH, -1, @Now);
DECLARE @M2  DATETIME2 = DATEADD(MONTH, -2, @Now);
DECLARE @M3  DATETIME2 = DATEADD(MONTH, -3, @Now);
DECLARE @M4  DATETIME2 = DATEADD(MONTH, -4, @Now);
DECLARE @M5  DATETIME2 = DATEADD(MONTH, -5, @Now);

-- =====================================================================
-- 3. Seed Travel Requests, Approvals, Segments, Stays, Expenses & Logs
-- =====================================================================

-- [1] Completed International Trip (5 months ago) - Rohan (Sales)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3101')
BEGIN
    DECLARE @R3101 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3101, '#TR-3101', @UserRohan, 'Singapore', 1, 'APAC Enterprise Partner Summit', CAST(DATEADD(DAY, -10, @M5) AS DATE), CAST(DATEADD(DAY, -6, @M5) AS DATE), 1850.00, 'Economy (Standard)', 'Keynote partner demos and APAC renewal meetings.', 'Completed', 'Standard', @M5, @M5);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3101, @UserMgr, 'Manager', 'Approved', 'Approved for APAC summit.', DATEADD(DAY, 1, @M5)),
    (NEWID(), @R3101, @UserFin, 'Finance', 'Approved', 'Within international cap.', DATEADD(DAY, 2, @M5));

    INSERT INTO dbo.ITINERARY_SEGMENTS (Id, RequestId, Mode, Carrier, Origin, Destination, DepartureTime, ArrivalTime, ConfirmationNumber, Cost) VALUES
    (NEWID(), @R3101, 'Flight', 'Singapore Airlines SQ403', 'Delhi (DEL)', 'Singapore (SIN)', DATEADD(DAY, -10, @M5), DATEADD(HOUR, 6, DATEADD(DAY, -10, @M5)), 'SQ-88412A', 780.00);

    INSERT INTO dbo.STAYS (Id, RequestId, HotelName, CheckIn, CheckOut, Nights, ConfirmationNumber, Cost) VALUES
    (NEWID(), @R3101, 'Marina Bay Business Hotel', CAST(DATEADD(DAY, -10, @M5) AS DATE), CAST(DATEADD(DAY, -6, @M5) AS DATE), 4, 'MBH-44109', 720.00);

    INSERT INTO dbo.EXPENSES (Id, RequestId, Category, Amount, Status, OriginalCurrency, OriginalAmount, ExchangeRate, SubmittedAt) VALUES
    (NEWID(), @R3101, 'Airfare',   780.00, 'Reimbursed', 'INR', 780.00, 1.0000, @M5),
    (NEWID(), @R3101, 'Hotel',     720.00, 'Reimbursed', 'INR', 720.00, 1.0000, @M5),
    (NEWID(), @R3101, 'Meals',     210.00, 'Reimbursed', 'INR', 210.00, 1.0000, @M5),
    (NEWID(), @R3101, 'Transport',  95.00, 'Reimbursed', 'INR',  95.00, 1.0000, @M5);
END

-- [2] Completed Engineering Trip (4 months ago) - Sarah (Engineering)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3102')
BEGIN
    DECLARE @R3102 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3102, '#TR-3102', @UserSarah, 'London, UK', 1, 'Cloud Architecture & Security Workshop', CAST(DATEADD(DAY, -8, @M4) AS DATE), CAST(DATEADD(DAY, -4, @M4) AS DATE), 2400.00, 'Economy+ (Premium)', 'Multi-region Azure resilience architecture review.', 'Completed', 'Standard', @M4, @M4);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3102, @UserMgr, 'Manager', 'Approved', 'Essential architecture alignment.', DATEADD(DAY, 1, @M4)),
    (NEWID(), @R3102, @UserFin, 'Finance', 'Approved', 'Budget verified.', DATEADD(DAY, 2, @M4));

    INSERT INTO dbo.ITINERARY_SEGMENTS (Id, RequestId, Mode, Carrier, Origin, Destination, DepartureTime, ArrivalTime, ConfirmationNumber, Cost) VALUES
    (NEWID(), @R3102, 'Flight', 'British Airways BA118', 'Bengaluru (BLR)', 'London (LHR)', DATEADD(DAY, -8, @M4), DATEADD(HOUR, 10, DATEADD(DAY, -8, @M4)), 'BA-77210C', 1120.00),
    (NEWID(), @R3102, 'Train',  'Heathrow Express',      'London (LHR)',   'Paddington',   DATEADD(HOUR, 11, DATEADD(DAY, -8, @M4)), DATEADD(HOUR, 12, DATEADD(DAY, -8, @M4)), 'HEX-9910', 45.00);

    INSERT INTO dbo.STAYS (Id, RequestId, HotelName, CheckIn, CheckOut, Nights, ConfirmationNumber, Cost) VALUES
    (NEWID(), @R3102, 'Hilton London Paddington', CAST(DATEADD(DAY, -8, @M4) AS DATE), CAST(DATEADD(DAY, -4, @M4) AS DATE), 4, 'HLP-55320', 890.00);

    INSERT INTO dbo.EXPENSES (Id, RequestId, Category, Amount, Status, OriginalCurrency, OriginalAmount, ExchangeRate, SubmittedAt) VALUES
    (NEWID(), @R3102, 'Airfare', 1120.00, 'Reimbursed', 'INR', 1120.00, 1.0000, @M4),
    (NEWID(), @R3102, 'Hotel',    890.00, 'Reimbursed', 'INR',  890.00, 1.0000, @M4),
    (NEWID(), @R3102, 'Train',     45.00, 'Reimbursed', 'INR',   45.00, 1.0000, @M4),
    (NEWID(), @R3102, 'Meals',    260.00, 'Reimbursed', 'INR',  260.00, 1.0000, @M4);
END

-- [3] Completed Domestic Trip (3 months ago) - Lisa (Sales)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3103')
BEGIN
    DECLARE @R3103 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3103, '#TR-3103', @UserLisa, 'Mumbai, India', 0, 'BFSI Enterprise Account Kickoff', CAST(DATEADD(DAY, -6, @M3) AS DATE), CAST(DATEADD(DAY, -3, @M3) AS DATE), 680.00, 'Economy (Standard)', 'Onsite contract finalization with banking client.', 'Completed', 'Standard', @M3, @M3);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3103, @UserMgr, 'Manager', 'Approved', 'Approved.', DATEADD(DAY, 1, @M3)),
    (NEWID(), @R3103, @UserFin, 'Finance', 'Approved', 'Cleared.', DATEADD(DAY, 2, @M3));

    INSERT INTO dbo.EXPENSES (Id, RequestId, Category, Amount, Status, OriginalCurrency, OriginalAmount, ExchangeRate, SubmittedAt) VALUES
    (NEWID(), @R3103, 'Airfare',   290.00, 'Reimbursed', 'INR', 290.00, 1.0000, @M3),
    (NEWID(), @R3103, 'Hotel',     240.00, 'Reimbursed', 'INR', 240.00, 1.0000, @M3),
    (NEWID(), @R3103, 'Transport',  85.00, 'Reimbursed', 'INR',  85.00, 1.0000, @M3),
    (NEWID(), @R3103, 'Other',      40.00, 'Reimbursed', 'INR',  40.00, 1.0000, @M3);
END

-- [4] Completed Executive Summit (2 months ago) - Admin (Executive)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3104')
BEGIN
    DECLARE @R3104 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3104, '#TR-3104', @UserAdmin, 'Dubai, UAE', 1, 'MENA Board & Investor Briefing', CAST(DATEADD(DAY, -7, @M2) AS DATE), CAST(DATEADD(DAY, -4, @M2) AS DATE), 3100.00, 'Business Class', 'Executive board presentation and strategic MOU signing.', 'Completed', 'Standard', @M2, @M2);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3104, @UserMgr, 'Manager', 'Approved', 'Executive travel cleared.', DATEADD(DAY, 1, @M2)),
    (NEWID(), @R3104, @UserFin, 'Finance', 'Approved', 'Approved under Executive policy.', DATEADD(DAY, 1, @M2));

    INSERT INTO dbo.EXPENSES (Id, RequestId, Category, Amount, Status, OriginalCurrency, OriginalAmount, ExchangeRate, SubmittedAt) VALUES
    (NEWID(), @R3104, 'Airfare', 1650.00, 'Reimbursed', 'INR', 1650.00, 1.0000, @M2),
    (NEWID(), @R3104, 'Hotel',    980.00, 'Reimbursed', 'INR',  980.00, 1.0000, @M2),
    (NEWID(), @R3104, 'Meals',    320.00, 'Reimbursed', 'INR',  320.00, 1.0000, @M2);
END

-- [5] Approved Trip with Mix of Approved & Pending Expenses (1 month ago) - Sarah (Engineering)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3105')
BEGIN
    DECLARE @R3105 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3105, '#TR-3105', @UserSarah, 'Hyderabad, India', 0, 'Platform Migration Readiness Onsite', CAST(DATEADD(DAY, -5, @M1) AS DATE), CAST(DATEADD(DAY, -2, @M1) AS DATE), 920.00, 'Economy (Standard)', 'Database cutover & SRE war-room.', 'Approved', 'Standard', @M1, @M1);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3105, @UserMgr, 'Manager', 'Approved', 'Approved.', DATEADD(DAY, 1, @M1)),
    (NEWID(), @R3105, @UserFin, 'Finance', 'Approved', 'Within Engineering domestic limit.', DATEADD(DAY, 2, @M1));

    INSERT INTO dbo.EXPENSES (Id, RequestId, Category, Amount, Status, RejectionReason, OriginalCurrency, OriginalAmount, ExchangeRate, SubmittedAt) VALUES
    (NEWID(), @R3105, 'Airfare',   340.00, 'Approved',   NULL, 'INR', 340.00, 1.0000, @M1),
    (NEWID(), @R3105, 'Hotel',     410.00, 'Reimbursed', NULL, 'INR', 410.00, 1.0000, @M1),
    (NEWID(), @R3105, 'Meals',     125.00, 'Pending',    NULL, 'INR', 125.00, 1.0000, @M1),
    (NEWID(), @R3105, 'Other',      95.00, 'Rejected',   'Missing itemized tax invoice.', 'INR', 95.00, 1.0000, @M1);
END

-- [6] Approved Active Trip (Current Month) - Rohan (Sales)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3106')
BEGIN
    DECLARE @R3106 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3106, '#TR-3106', @UserRohan, 'Bengaluru, India', 0, 'Q4 SaaS Renewal Negotiations', CAST(DATEADD(DAY, 2, @Now) AS DATE), CAST(DATEADD(DAY, 5, @Now) AS DATE), 760.00, 'Economy (Standard)', 'Closing three enterprise annual renewals.', 'Approved', 'Standard', @M0, @M0);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3106, @UserMgr, 'Manager', 'Approved', 'Priority renewal trip approved.', DATEADD(DAY, 1, @M0)),
    (NEWID(), @R3106, @UserFin, 'Finance', 'Approved', 'Budget cleared.', DATEADD(DAY, 1, @M0));

    INSERT INTO dbo.ITINERARY_SEGMENTS (Id, RequestId, Mode, Carrier, Origin, Destination, DepartureTime, ArrivalTime, ConfirmationNumber, Cost) VALUES
    (NEWID(), @R3106, 'Flight', 'IndiGo 6E-2142', 'Delhi (DEL)', 'Bengaluru (BLR)', DATEADD(DAY, 2, @Now), DATEADD(HOUR, 3, DATEADD(DAY, 2, @Now)), '6E-9012K', 310.00);

    INSERT INTO dbo.STAYS (Id, RequestId, HotelName, CheckIn, CheckOut, Nights, ConfirmationNumber, Cost) VALUES
    (NEWID(), @R3106, 'Taj MG Road Bengaluru', CAST(DATEADD(DAY, 2, @Now) AS DATE), CAST(DATEADD(DAY, 5, @Now) AS DATE), 3, 'TMG-7721', 360.00);

    INSERT INTO dbo.EXPENSES (Id, RequestId, Category, Amount, Status, OriginalCurrency, OriginalAmount, ExchangeRate, SubmittedAt) VALUES
    (NEWID(), @R3106, 'Airfare',   310.00, 'Approved', 'INR', 310.00, 1.0000, @M0),
    (NEWID(), @R3106, 'Hotel',     360.00, 'Pending',  'INR', 360.00, 1.0000, @M0),
    (NEWID(), @R3106, 'Transport',  55.00, 'Pending',  'INR',  55.00, 1.0000, @M0);
END

-- [7] Flagged Trip in Finance Review (Current Month) - Rohan (Sales)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3107')
BEGIN
    DECLARE @R3107 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3107, '#TR-3107', @UserRohan, 'Frankfurt, Germany', 1, 'DACH Partner Roadshow', CAST(DATEADD(DAY, 12, @Now) AS DATE), CAST(DATEADD(DAY, 17, @Now) AS DATE), 3450.00, 'Economy (Standard)', 'Expanded 5-city partner roadshow.', 'Finance Review', 'Flagged', @M0, @M0);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3107, @UserMgr, 'Manager', 'Approved', 'Exception justified by 4 partner workshops.', DATEADD(DAY, -1, @Now)),
    (NEWID(), @R3107, @UserFin, 'Finance', 'Pending',  NULL, NULL);
END

-- [8] Trip in Manager Review (Current Month) - Sarah (Engineering)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3108')
BEGIN
    DECLARE @R3108 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3108, '#TR-3108', @UserSarah, 'Pune, India', 0, 'QA Automation & Release Sync', CAST(DATEADD(DAY, 9, @Now) AS DATE), CAST(DATEADD(DAY, 11, @Now) AS DATE), 480.00, 'Economy (Standard)', 'Joint release readiness sprint with Pune QA.', 'Manager Review', 'Standard', @M0, @M0);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3108, @UserMgr, 'Manager', 'Pending', NULL, NULL),
    (NEWID(), @R3108, @UserFin, 'Finance', 'Pending', NULL, NULL);
END

-- [9] Rejected Trip (1 month ago) - Lisa (Sales)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3109')
BEGIN
    DECLARE @R3109 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3109, '#TR-3109', @UserLisa, 'Tokyo, Japan', 1, 'Exploratory Trade Expo', CAST(DATEADD(DAY, -12, @M1) AS DATE), CAST(DATEADD(DAY, -8, @M1) AS DATE), 4200.00, 'Business Class', 'Attending trade show.', 'Rejected', 'Flagged', @M1, @M1);

    INSERT INTO dbo.APPROVAL_STEPS (Id, RequestId, ApproverId, Level, Status, Comment, DecidedAt) VALUES
    (NEWID(), @R3109, @UserMgr, 'Manager', 'Rejected', 'Exceeds Sales international cap; defer to Q1 virtual briefing.', DATEADD(DAY, 1, @M1));
END

-- [10] Draft Trip (Current Month) - Rohan (Sales)
IF NOT EXISTS (SELECT 1 FROM dbo.TRAVEL_REQUESTS WHERE RequestCode = '#TR-3110')
BEGIN
    DECLARE @R3110 UNIQUEIDENTIFIER = NEWID();
    INSERT INTO dbo.TRAVEL_REQUESTS (Id, RequestCode, EmployeeId, Destination, IsInternational, Purpose, StartDate, EndDate, EstimatedBudget, TravelClass, Justification, Status, PolicyCompliance, CreatedAt, UpdatedAt)
    VALUES (@R3110, '#TR-3110', @UserRohan, 'Chennai, India', 0, 'Manufacturing Client QBR', CAST(DATEADD(DAY, 20, @Now) AS DATE), CAST(DATEADD(DAY, 22, @Now) AS DATE), 540.00, 'Economy (Standard)', 'Quarterly business review.', 'Draft', 'Standard', @Now, @Now);
END

-- =====================================================================
-- 4. Seed Support Tickets (Open, In Progress, Resolved)
-- =====================================================================
IF NOT EXISTS (SELECT 1 FROM dbo.SUPPORT_TICKETS WHERE TicketCode = '#TICK-3101')
INSERT INTO dbo.SUPPORT_TICKETS (Id, TicketCode, Category, Priority, RequestCode, Subject, Description, CallbackNumber, Status, AssignedAgent, ResolutionNotes, UserId, CreatedAt, UpdatedAt)
VALUES (NEWID(), '#TICK-3101', 'Flight & Itinerary', 'High', '#TR-3106', 'Request early check-in for Bengaluru hotel', 'Flight lands at 07:30 IST; please coordinate early check-in at Taj MG Road.', '+91 98201 44521', 'Open', 'Meera Sen (Corporate Travel Desk)', NULL, @UserRohan, @M0, @M0);

IF NOT EXISTS (SELECT 1 FROM dbo.SUPPORT_TICKETS WHERE TicketCode = '#TICK-3102')
INSERT INTO dbo.SUPPORT_TICKETS (Id, TicketCode, Category, Priority, RequestCode, Subject, Description, CallbackNumber, Status, AssignedAgent, ResolutionNotes, UserId, CreatedAt, UpdatedAt)
VALUES (NEWID(), '#TICK-3102', 'Expense & Reimbursement', 'Medium', '#TR-3105', 'Clarification on rejected miscellaneous invoice', 'Need guidance on acceptable tax invoice format for resubmission.', '+91 98450 22190', 'In Progress', 'Meera Sen (Corporate Travel Desk)', 'Shared GST invoice checklist with employee.', @UserSarah, @M0, @M0);

IF NOT EXISTS (SELECT 1 FROM dbo.SUPPORT_TICKETS WHERE TicketCode = '#TICK-3103')
INSERT INTO dbo.SUPPORT_TICKETS (Id, TicketCode, Category, Priority, RequestCode, Subject, Description, CallbackNumber, Status, AssignedAgent, ResolutionNotes, UserId, CreatedAt, UpdatedAt)
VALUES (NEWID(), '#TICK-3103', 'Visa & Compliance', 'Low', '#TR-3101', 'Singapore arrival card confirmation', 'Confirmed SG Arrival Card and corporate invitation letter.', '+91 98201 44521', 'Resolved', 'Meera Sen (Corporate Travel Desk)', 'Documents verified and dispatched.', @UserRohan, @M5, @M5);

-- =====================================================================
-- 5. Seed Audit Logs (only if our presentation markers are absent)
-- =====================================================================
IF NOT EXISTS (SELECT 1 FROM dbo.AUDIT_LOGS WHERE ChangeDetail LIKE '%#TR-3107%')
INSERT INTO dbo.AUDIT_LOGS (Id, EntityType, EntityId, Action, ActorId, ActorName, ChangeDetail, Severity, Timestamp) VALUES
(NEWID(), 'REQUEST',  NULL, 'Policy Flagged',        @UserRohan, 'Rohan Sharma',     'Trip #TR-3107 (Frankfurt, Germany) flagged for exceeding Sales international limit ($3,450 vs $2,500).', 'HIGH',   @M0),
(NEWID(), 'APPROVAL', NULL, 'Manager Approved',      @UserMgr,   'Priya Nair',       'Approved #TR-3107 with policy exception note; routed to Finance Review.',                               'MEDIUM', @M0),
(NEWID(), 'EXPENSE',  NULL, 'Batch Payout Executed', @UserFin,   'Vikram Malhotra',  'Reimbursed approved expenses for #TR-3101, #TR-3102, #TR-3103, and #TR-3104.',                        'LOW',    @M1),
(NEWID(), 'ACCESS',   NULL, 'Directory Enriched',    @UserAdmin, 'Ananya Verma',     'Updated EmployeeCode, PhoneNumber, and HomeCity directory attributes for active personas.',          'LOW',    @Now);

COMMIT TRANSACTION;
PRINT 'VoyageHub presentation demo data applied successfully.';
GO
