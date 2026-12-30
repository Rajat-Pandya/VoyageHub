# VoyageHub — Complete Project Handbook (Single-File Reference)

> **Purpose:** This single file gives any AI agent or developer a complete, self-contained understanding of **VoyageHub** — its architecture, database, domain rules, APIs, frontend routes, security invariants, test commands, and deployment setup.

---

## 1. What VoyageHub Is

**VoyageHub** is an enterprise **Corporate Travel & Expense Management System** that coordinates business travel requests, policy compliance checks, sequential 2-tier approvals, itemized expense reimbursements with hardened receipt proof storage, employee directory onboarding, support ticketing, spend analytics, and immutable audit logging.

- **Cloud Hosting Status:** Previous free-trial Azure demo (`lemon-water-0afa0230f.3.azurestaticapps.net` / `voyagehub-api-f7dzcjbgdmb5e6gv.centralindia-01.azurewebsites.net`) is offline (free Azure trial ended); Azure deployment configs & CI/CD remain intact for redeployment.
- **Local Frontend:** `http://localhost:4200` | **Local API:** `http://localhost:5062` (Swagger at `/swagger` in Development)

---

## 2. Tech Stack & Repository Layout

- **Backend:** .NET 10 (`net10.0`), C# 13, ASP.NET Core 10 Web API, EF Core 10 (`10.0.11`), BCrypt.Net-Next (`4.2.0`), JWT Bearer (`HMAC-SHA256`), `Azure.Storage.Blobs` + `Azure.Identity`, MailKit (SMTP), xUnit + Moq.
- **Frontend:** Angular 21 (`^21.2.0`), TypeScript (`~5.9.2`), Angular Signals (`signal`, `computed`), RxJS, Angular SSR + Express 5 (local/SSR) & static CSR build (`npm run build:static` for Azure SWA), Vitest + V8 coverage.
- **Database:** SQL Server 2022 / Azure SQL Database (`AngularAuthDb`).

```text
Project.NET/
├── VoyageHub-Backend/
│   ├── VoyageHub.Api/          # Controllers (9), Program.cs, CurrentUserService, appsettings
│   ├── VoyageHub.Business/     # Services, DTOs, IFileStorage, IEmailSender, PolicyEvaluator
│   ├── VoyageHub.Data/         # AppDbContext, Entities (10 tables), Repositories
│   └── VoyageHub.Tests/        # 137 xUnit tests (including SchemaScriptMatchesModelTests)
├── VoyageHub-Frontend/
│   ├── src/app/                # Standalone Angular components, guards, interceptors, services
│   ├── src/styles/             # Design tokens (_tokens.css, _layout.css, _components.css)
│   └── src/environments/       # environment.ts (local) & environment.prod.ts (Azure)
├── database/
│   ├── VoyageHub_Schema.sql        # Local SQL Server schema + demo seed data
│   ├── VoyageHub_Schema.azure.sql  # Azure SQL schema (disabled placeholder passwords)
│   ├── run_migration.ps1           # Local sqlcmd runner
│   └── patches/
│       ├── 001_user_credentials_email.sql   # Onboarding & temp password columns
│       ├── 002_user_profile_fields.sql      # EmployeeCode, PhoneNumber, HomeCity
│       └── 003_presentation_demo_data.sql   # Rolling 6-month analytics & workflow demo data
├── tools/HashPassword/         # CLI utility to generate BCrypt hashes for prod seeds
└── docs/                       # Detailed specs (API, ARCHITECTURE, DATABASE, SECURITY, TESTING, DEMO)
```

---

## 3. Personas & Access Control (RBAC)

Four roles exist (`Employee`, `Manager`, `Finance`, `Admin`). Identity (`UserId`, `Role`, `DepartmentId`) is **always** read from verified JWT claims via `ICurrentUserService` — never from client parameters.

| Role | Frontend Routes (`roleGuard`) | Key Responsibilities |
| :--- | :--- | :--- |
| **Employee** | `/dashboard`, `/requests`, `/requests/new`, `/requests/:id`, `/reimbursements`, `/settings`, `/support` | Create/submit travel requests, add itinerary segments & hotel stays, upload receipt proofs, submit expenses, file `#TICK-xxxx` support tickets. |
| **Manager** | Same as Employee + `/approvals`, `/analytics` | Tier-1 approval/rejection (with comments) for direct reports / department requests; view team analytics; update support ticket status. |
| **Finance** | `/dashboard`, `/requests/:id`, `/reimbursements`, `/approvals`, `/expenses`, `/analytics`, `/settings`, `/support` | Tier-2 financial approval of requests; inspect receipt proofs; approve/reject claims; execute single-transaction **batch payouts** & CSV export. |
| **Admin** | `/dashboard`, `/requests`, `/requests/:id`, `/reimbursements`, `/approvals`, `/expenses`, `/analytics`, `/policies`, `/audit`, `/employees`, `/admin/employees`, `/settings`, `/support` | Configure department `TRAVEL_POLICIES`, manage employee directory (CRUD + CSV batch import + credential emails), view `AUDIT_LOGS`, view/resolve **all users'** support tickets. |

**Auth Routes (Anonymous):** `/login`, `/forgot-password`, `/reset-password`. **Forced Password Change:** `/change-password` (`changePasswordGuard`, enforced server-side via `must_change_password` JWT claim returning `403` on other endpoints).

---

## 4. Database Schema (10 Core Tables)

EF Core entities in `VoyageHub.Data/Entities/` **must** stay synchronized with both `VoyageHub_Schema.sql` and `VoyageHub_Schema.azure.sql` — `SchemaScriptMatchesModelTests` fails the build if they drift.

1. `DEPARTMENTS` (`Id`, `Name` UK, `CreatedAt`)
2. `USERS` (`Id`, `Name`, `Email` UK, `PasswordHash`, `Role`, `DepartmentId` FK, `ManagerId` FK self-ref, `EmployeeCode`, `PhoneNumber`, `HomeCity`, `MustChangePassword`, `TempPasswordExpiresAt`, `CredentialsEmailStatus`, `CredentialsEmailSentAt`, `PasswordResetToken`, `PasswordResetTokenExpires`, `CreatedAt`)
3. `TRAVEL_POLICIES` (`Id`, `DepartmentId` FK/UK 1:1, `MaxBudget`, `IntlBudgetLimit`, `DomesticLimit`, `AllowedClass`, `HardEnforcement`, `CreatedAt`, `UpdatedAt`)
4. `TRAVEL_REQUESTS` (`Id`, `RequestCode` UK `#TR-xxxx`, `EmployeeId` FK, `Destination`, `IsInternational`, `Purpose`, `StartDate`, `EndDate`, `EstimatedBudget`, `TravelClass`, `Justification`, `Status`, `PolicyCompliance`, `CreatedAt`, `UpdatedAt`)
5. `APPROVAL_STEPS` (`Id`, `RequestId` FK, `ApproverId` FK, `Level` [`Manager`/`Finance`], `Status`, `Comment`, `DecidedAt`)
6. `ITINERARY_SEGMENTS` (`Id`, `RequestId` FK, `Mode`, `Carrier`, `Origin`, `Destination`, `DepartureTime`, `ArrivalTime`, `ConfirmationNumber`, `Cost`)
7. `STAYS` (`Id`, `RequestId` FK, `HotelName`, `CheckIn`, `CheckOut`, `Nights`, `ConfirmationNumber`, `Cost`)
8. `EXPENSES` (`Id`, `RequestId` FK, `Category`, `Amount`, `ProofPath`, `Status`, `RejectionReason`, `OriginalCurrency`, `OriginalAmount`, `ExchangeRate`, `SubmittedAt`)
9. `AUDIT_LOGS` (`Id`, `EntityType`, `EntityId`, `Action`, `ActorId` FK, `ActorName`, `ChangeDetail`, `Severity` [`LOW`/`MEDIUM`/`HIGH`], `Timestamp`)
10. `SUPPORT_TICKETS` (`Id`, `TicketCode` UK `#TICK-xxxx`, `Category`, `Priority`, `RequestCode`, `RequestId` FK, `Subject`, `Description`, `CallbackNumber`, `Status`, `AssignedAgent`, `ResolutionNotes`, `UserId` FK, `CreatedAt`, `UpdatedAt`)

---

## 5. Core Workflows & Business Rules

1. **Travel Request State Machine:** `Draft` → `Manager Review` → `Finance Review` → `Approved` → `Completed` (or `Rejected` / `Cancelled`).
   - Submitting runs `PolicyEvaluator` against the employee's department `TRAVEL_POLICIES`, setting `PolicyCompliance` (`Standard`/`Compliant` vs. `Flagged`) and creating sequential `Manager` (`Pending`) + `Finance` (`Waiting`) `APPROVAL_STEPS`.
   - Rejecting at any tier cancels downstream steps and logs an audit entry.
   - **Dynamic Travel Class:** In `NewRequest`, the Travel Class dropdown lives inside the Primary Transport Segment and adapts options to the selected Transport Mode (`Flight`, `Train`, `Cab`, `Bus`).
   - **Backdated Trip `SelfPaid` Lock:** Requests with a start date in the past automatically lock to `SelfPaid` and cannot be switched to company-paid.
2. **Expenses & Hardened Receipt Vault (`IFileStorage`):**
   - Accepts `.pdf`, `.png`, `.jpg`, `.jpeg` up to `Storage:MaxFileSizeMb` (default `5` MB), verified by magic-byte file signature (`ProofFileValidator`) and stored under `{Guid:N}{ext}`.
   - Providers: `Local` (`App_Data/Receipts` with path-traversal protection) in Development; `AzureBlob` (`DefaultAzureCredential` Managed Identity) in Production.
   - Downloads stream through `GET /api/Expenses/proof/{fileName}` with ownership checks + `X-Content-Type-Options: nosniff` + `Cache-Control: private, no-store`; Angular previews blobs via `ProofPreviewController` (`HttpClient` `blob` + `URL.createObjectURL`).
   - Finance executes atomic `POST /api/Expenses/batch-payout` to mark multiple approved claims `Reimbursed` in one transaction.
3. **Employee Onboarding, Directory Profiles & Password Lifecycle:**
   - Admin creates/edits employees via modal (including `EmployeeCode`, `PhoneNumber`, `HomeCity` synced to **Settings → Personal Profile**) or CSV batch upload.
   - `TempPasswordGenerator` creates 14-char cryptographic temp passwords (72h expiry) dispatched via `IEmailSender` (`Smtp` / `AzureCommunication` / `None`).
   - Forgot Password sends reset links via `IEmailSender`; password changes/resets clear `sessionStorage` and force re-login at `/login`. (Okta SSO was removed from the login page.)
4. **Analytics & Support:**
   - `AnalyticsService` computes 6-month rolling **Monthly Spend** (relative to `DateTime.UtcNow`), **Department Spend**, **Category Breakdown**, and **Employee Spend Reports**.
   - `SupportController` lets `Admin` view all users' tickets; non-Admin roles see their own.
5. **Audit Trail:** Every state-changing action appends a record to `AUDIT_LOGS` via `IAuditService.LogAsync()`. Admin sees `Timestamp`, `EntityType`, `Action`, `ActorName`, `ChangeDetail`, and `Severity` (50 most recent, paginated 15/page, CSV export).

---

## 6. Backend API Surface (51 Endpoints / 9 Controllers)

- `AuthController` (`/api/Auth`, 7): `POST login` [Anon], `GET personas` [Anon], `PUT profile`, `POST change-password`, `POST forgot-password` [Anon], `POST verify-reset-token` [Anon], `POST reset-password` [Anon].
- `TravelRequestsController` (`/api/TravelRequests`, 9): `GET`, `GET stats`, `GET {id}`, `POST`, `DELETE {id}`, `POST {id}/submit`, `POST {id}/segments`, `POST {id}/stays`, `POST {id}/close`.
- `ApprovalsController` (`/api/Approvals`, 2): `GET queue`, `POST {stepId}/action`.
- `ExpensesController` (`/api/Expenses`, 11): `GET pending`, `GET my-expenses`, `GET my-reports`, `POST`, `POST {id}/action`, `POST {id}/resubmit`, `POST batch-payout`, `GET export-payout`, `POST upload-proof`, `POST {id}/proof`, `GET proof/{fileName}`.
- `PoliciesController` (`/api/Policies`, 6): `GET`, `GET my-policy`, `GET departments`, `POST`, `PUT {id}`, `DELETE {id}`.
- `EmployeesController` (`/api/Employees`, 8 — Admin): `GET`, `GET {id}`, `POST`, `PUT {id}`, `DELETE {id}`, `POST batch-upload`, `POST {id}/resend-credentials`, `GET csv-template`.
- `SupportController` (`/api/Support`, 4): `GET tickets`, `GET tickets/{id}`, `POST tickets`, `POST tickets/{id}/status`.
- `AnalyticsController` (`/api/Analytics`, 3 — Manager/Finance/Admin): `GET overview`, `GET employee-reports`, `GET cost-reports`.
- `AuditLogsController` (`/api/AuditLogs`, 1 — Admin): `GET`.
- Root `GET /`: Redirects to `/swagger` when `Swagger:Enabled=true`, otherwise returns `"VoyageHub API is running."`.

---

## 7. Security & Code Quality Rules (Non-Negotiable)

- **Zero Suppressions:** Never add `NOSONAR`, `#pragma warning disable`, `[SuppressMessage]`, `eslint-disable`, or `@ts-ignore`.
- **No Duplication:** Extract shared helpers rather than repeating logic (SonarQube Clean as You Code requires `<= 3.0%` duplication, `>= 80%` new-code coverage, `0` new violations).
- **Startup Fail-Fast (Non-Development):** `Program.cs` aborts startup if `ConnectionStrings:DefaultConnection` is missing, `Jwt:Key` < 32 chars, `Cors:AllowedOrigins` is missing, or `Storage:Provider=AzureBlob` lacks `AccountUrl`/`ConnectionString`.
- **No Secrets in Git:** Never commit real passwords, JWT keys, or storage connection strings. Local `VoyageHub_Schema.sql` uses demo password `VoyageDemo2026!`; `VoyageHub_Schema.azure.sql` uses `'DISABLED-SET-VIA-DEPLOYMENT-MD'`.

---

## 8. Commands: Local Setup, Demo Accounts & Verification

```powershell
# 1. Local DB Setup (SQL Server Express)
sqlcmd -S ".\SQLEXPRESS06" -d master -E -i "database\VoyageHub_Schema.sql"
# Optional presentation 6-month analytics data:
sqlcmd -S ".\SQLEXPRESS06" -d "AngularAuthDb" -E -i "database\patches\003_presentation_demo_data.sql"

# 2. Run Backend API & Frontend Dev Server
dotnet run --project VoyageHub-Backend\VoyageHub.Api
cd VoyageHub-Frontend && npm install && npm start

# 3. Verify Everything (Must Pass Before Committing)
dotnet test VoyageHub-Backend\VoyageHub.slnx -c Release   # 137 xUnit tests
cd VoyageHub-Frontend && npm test                         # 114 Vitest tests (21 files)
cd VoyageHub-Frontend && npm run build:static             # Production static build
```

**Local Demo Accounts (Password: `VoyageDemo2026!`):**
- **Admin:** `admin@voyagehub.in` | **Manager:** `priya.nair@voyagehub.in` | **Finance:** `vikram.malhotra@voyagehub.in` | **Employee:** `rohan.sharma@voyagehub.in`
