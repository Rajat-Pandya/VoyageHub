# VoyageHub Configuration Matrix

This document defines the configuration parameters for VoyageHub, their environment variable representations for cloud hosting, local sources, production sources, requirements, and safe example values.

## Configuration Settings Reference

| Setting Key | Environment Variable Form | Local Source | Production Source (Azure) | Required? | Safe Example Value | Description |
| :--- | :--- | :--- | :--- | :--- | :--- | :--- |
| `ConnectionStrings:DefaultConnection` | `ConnectionStrings__DefaultConnection` | `appsettings.Development.json` | Azure App Service App Settings (`ConnectionStrings__DefaultConnection`) or Connection Strings (`DefaultConnection`) | **Yes** (Startup fail-fast in Production) | `Server=tcp:sql-voyagehub-free.database.windows.net,1433;Database=voyagehub-db;Authentication=Active Directory Default;TrustServerCertificate=False;` | Database connection string for SQL Server / Azure SQL. Not set in `appsettings.json`. |
| `Jwt:Key` | `Jwt__Key` | .NET User-Secrets (`dotnet user-secrets set "Jwt:Key" "..."`) | Azure App Service App Settings (`Jwt__Key`) | **Yes** (Startup fail-fast: must be >= 32 characters in Production) | `YourStrongRandom32PlusCharacterSecretKeyGoesHere!` | HMAC-SHA256 symmetric signing key for JWT authentication tokens. |
| `Jwt:Issuer` | `Jwt__Issuer` | `appsettings.json` (`VoyageHub.Api`) | Azure App Service App Settings (`Jwt__Issuer`) | Optional (Defaults to `VoyageHub.Api`) | `https://api-voyagehub.azurewebsites.net` | Token issuer validated during JWT token verification. |
| `Jwt:Audience` | `Jwt__Audience` | `appsettings.json` (`VoyageHub.Client`) | Azure App Service App Settings (`Jwt__Audience`) | Optional (Defaults to `VoyageHub.Client`) | `https://lemon-island-012345678.azurestaticapps.net` | Token audience validated during JWT token verification. |
| `Jwt:ExpiryMinutes` | `Jwt__ExpiryMinutes` | `appsettings.json` (`1440`) | Azure App Service App Settings (`Jwt__ExpiryMinutes`) | Optional (Defaults to `1440` minutes / 24 hours) | `1440` | Lifetime duration in minutes for issued JWT authentication tokens. |
| `Cors:AllowedOrigins` | `Cors__AllowedOrigins__0`, `Cors__AllowedOrigins__1` | `appsettings.json` (`["http://localhost:4200", "http://127.0.0.1:4200", "https://localhost:4200"]`) | Azure App Service App Settings (`Cors__AllowedOrigins__0`) | **Yes** in Production | `https://lemon-island-012345678.azurestaticapps.net` | List of allowed CORS origins. In Production, default localhost origins are excluded unless explicitly specified. |
| `Swagger:Enabled` | `Swagger__Enabled` | `appsettings.Development.json` (`true`) | Azure App Service App Settings (`Swagger__Enabled`, defaults to `false`) | Optional (Defaults to `false` in Production) | `false` | Controls whether Swagger OpenAPI documentation and Swagger UI are enabled at `/swagger` and root `/` redirects. |
| `FrontendUrl` | `FrontendUrl` | N/A (Defaults to `http://localhost:4200`) | Azure App Service App Settings (`FrontendUrl`) | Recommended in Production | `https://lemon-island-012345678.azurestaticapps.net` | Base URL of the Angular frontend used to build password-reset and credential-login links. |
| `Auth:TempPasswordHours` | `Auth__TempPasswordHours` | `72` | Azure App Service App Settings (`Auth__TempPasswordHours`) | Optional (Defaults to `72`) | `72` | Expiration window in hours for generated temporary passwords. |
| `Features:ShowTempPasswordToAdmin` | `Features__ShowTempPasswordToAdmin` | `true` in Development | Azure App Service App Settings (`Features__ShowTempPasswordToAdmin`) | Optional (Defaults to `false` outside Development) | `false` | When `true`, create/resend API responses include the temporary password once with `Cache-Control: no-store`. |
| `Email:Provider` | `Email__Provider` | `Smtp` (`appsettings.Development.json`) | Azure App Service App Settings (`Email__Provider`) | Optional (Defaults to `None` outside Development) | `AzureCommunication` | Email transport provider: `Smtp`, `AzureCommunication`, or `None`. |
| `Email:Host` | `Email__Host` | `localhost` (`appsettings.Development.json`) | Azure App Service App Settings (`Email__Host`) | Required when `Email:Provider=Smtp` | `smtp.sendgrid.net` | SMTP relay hostname (e.g. `localhost` for Mailpit). |
| `Email:Port` | `Email__Port` | `1025` (`appsettings.Development.json`) | Azure App Service App Settings (`Email__Port`) | Optional (Defaults to `1025`) | `587` | SMTP server port. |
| `Email:From` | `Email__From` | `no-reply@voyagehub.local` | Azure App Service App Settings (`Email__From`) | Required when `Email:Provider` is `Smtp` or `AzureCommunication` | `no-reply@yourdomain.com` | Sender email address for credential emails. |
| `Email:UseStartTls` | `Email__UseStartTls` | `false` | Azure App Service App Settings (`Email__UseStartTls`) | Optional (Defaults to `false`) | `true` | Enables STARTTLS for SMTP connections. |
| `Email:User` | `Email__User` | N/A | Azure App Service App Settings (`Email__User`) | Optional | `apikey` | SMTP authentication username (leave empty for Mailpit). |
| `Email:Password` | `Email__Password` | N/A (User-Secrets if needed) | Azure App Service App Settings (`Email__Password`) | Optional (**Secret**) | `<smtp-password-or-api-key>` | SMTP authentication password or relay API key. |
| `Email:AcsConnectionString` | `Email__AcsConnectionString` | N/A | Azure App Service App Settings (`Email__AcsConnectionString`) | Required when `Email:Provider=AzureCommunication` (**Secret**) | `endpoint=https://<name>.communication.azure.com/;accesskey=<key>` | Azure Communication Services connection string. |
| `Email:DelayBetweenSendsMs` | `Email__DelayBetweenSendsMs` | `0` | Azure App Service App Settings (`Email__DelayBetweenSendsMs`) | Optional (Defaults to `0`) | `500` | Delay in milliseconds between sequential CSV batch credential emails. |
| `Email:MaxBatchSize` | `Email__MaxBatchSize` | `50` | Azure App Service App Settings (`Email__MaxBatchSize`) | Optional (Defaults to `50`) | `50` | Maximum number of rows allowed in a single CSV employee import. |
| `Storage:Provider` | `Storage__Provider` | `Local` (default) | Azure App Service App Settings (`Storage__Provider`) | Optional in Dev (Defaults to `Local`); set `AzureBlob` in Production | `AzureBlob` | Receipt storage provider: `Local` or `AzureBlob`. |
| `Storage:AccountUrl` | `Storage__AccountUrl` | N/A | Azure App Service App Settings (`Storage__AccountUrl`) | Required when `Storage:Provider=AzureBlob` and `Storage:ConnectionString` is unset | `https://stvoyagehubreceipts.blob.core.windows.net` | Azure Storage blob endpoint used with `DefaultAzureCredential` (Managed Identity). |
| `Storage:ConnectionString` | `Storage__ConnectionString` | `UseDevelopmentStorage=true` (Azurite) | Optional fallback (**Secret**) | Required for Azurite/connection-string auth when `Storage:AccountUrl` is unset | `UseDevelopmentStorage=true` | Azure Storage connection string (use Managed Identity + `Storage:AccountUrl` in Production). |
| `Storage:ContainerName` | `Storage__ContainerName` | `receipts` (default) | Azure App Service App Settings (`Storage__ContainerName`) | Optional (Defaults to `receipts`) | `receipts` | Private Azure Blob container name for expense receipts. |
| `Storage:MaxFileSizeMb` | `Storage__MaxFileSizeMb` | `5` (default) | Azure App Service App Settings (`Storage__MaxFileSizeMb`) | Optional (Defaults to `5` MB) | `5` | Maximum allowed receipt proof upload size in megabytes (also enforced at the request body limit). |
| `Storage:ReceiptsPath` | `Storage__ReceiptsPath` | `<ContentRoot>/App_Data/Receipts` | N/A (Local provider only) | Optional (Must be an absolute path if set) | `C:\VoyageHub\Receipts` | Optional absolute local directory override when `Storage:Provider=Local`. |
| `environment.apiUrl` (Frontend) | N/A (Build-time Angular token) | `src/environments/environment.ts` (`http://localhost:5062/api`) | `src/environments/environment.prod.ts` wired through `angular.json` `fileReplacements` | **Yes** for production static build | `https://api-voyagehub.azurewebsites.net/api` | Base API URL used by Angular HTTP services. Replaced at build time. |

---

## Notes on Configuration Resolution

1. **Hierarchy & Precedence**:
   In ASP.NET Core, configuration sources are resolved in the following priority order:
   1. Environment Variables (e.g. `ConnectionStrings__DefaultConnection`, `Jwt__Key`, `Cors__AllowedOrigins__0`)
   2. User Secrets (Development environment only)
   3. `appsettings.{Environment}.json`
   4. `appsettings.json`

2. **CORS Isolation in Production**:
   When `ASPNETCORE_ENVIRONMENT != Development`, the API explicitly checks if any `Cors__AllowedOrigins*` environment variables are defined. If present, only the specified origins are allowed. Default localhost origins are excluded in Production unless explicitly listed.

3. **Startup Validation**:
   In non-Development environments, VoyageHub performs startup validation checks before the application starts accepting requests:
   - Database connection string must not be null or whitespace.
   - JWT key must not be null or whitespace and must contain at least 32 characters (256 bits for HMAC-SHA256).
   - `Cors:AllowedOrigins` must contain at least one non-localhost origin.
   - If any check fails, the application terminates immediately with a clear error message without logging sensitive values.
