using System.Text;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using VoyageHub.Api.Services;
using VoyageHub.Business.Services;
using VoyageHub.Data;
using VoyageHub.Data.Repositories;

var builder = WebApplication.CreateBuilder(args);

// Configuration validation & fail-fast startup checks (never log values)
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
var jwtKey = builder.Configuration["Jwt:Key"];
var jwtIssuer = builder.Configuration["Jwt:Issuer"] ?? "VoyageHub.Api";
var jwtAudience = builder.Configuration["Jwt:Audience"] ?? "VoyageHub.Client";
var corsOrigins = builder.Configuration.GetSection("Cors:AllowedOrigins").Get<string[]>() ?? Array.Empty<string>();

if (!builder.Environment.IsDevelopment())
{
    var envOrigins = Environment.GetEnvironmentVariables().Keys
        .Cast<string>()
        .Where(k => k.StartsWith("Cors__AllowedOrigins", StringComparison.OrdinalIgnoreCase) ||
                    k.StartsWith("Cors:AllowedOrigins", StringComparison.OrdinalIgnoreCase))
        .Select(k => Environment.GetEnvironmentVariable(k))
        .Where(v => !string.IsNullOrWhiteSpace(v))
        .Select(v => v!)
        .ToArray();

    if (envOrigins.Length > 0)
    {
        corsOrigins = envOrigins;
    }
    else
    {
        corsOrigins = corsOrigins.Where(o => !o.Contains("localhost", StringComparison.OrdinalIgnoreCase) && !o.Contains("127.0.0.1")).ToArray();
    }

    if (string.IsNullOrWhiteSpace(connectionString))
    {
        throw new InvalidOperationException("Startup failed: Database connection string 'ConnectionStrings:DefaultConnection' is missing or not configured.");
    }

    if (string.IsNullOrWhiteSpace(jwtKey))
    {
        throw new InvalidOperationException("Startup failed: JWT signing key ('Jwt:Key') is missing or not configured.");
    }

    if (jwtKey.Length < 32)
    {
        throw new InvalidOperationException($"Startup failed: JWT signing key ('Jwt:Key') must be at least 32 characters long (found {jwtKey.Length}).");
    }

    if (corsOrigins.Length == 0)
    {
        throw new InvalidOperationException("Startup failed: CORS allowed origins ('Cors:AllowedOrigins') are missing or not configured.");
    }
}
else
{
    if (string.IsNullOrWhiteSpace(jwtKey) || jwtKey.Length < 32)
    {
        throw new InvalidOperationException("Startup failed: JWT signing key ('Jwt:Key') must be configured via user-secrets or environment variables (minimum 32 characters).");
    }

    // Fallback for local development when not yet in user-secrets or appsettings
    connectionString ??= "Server=(localdb)\\MSSQLLocalDB;Database=AngularAuthDb;Trusted_Connection=True;TrustServerCertificate=True;";
}

var storageProvider = builder.Configuration["Storage:Provider"]?.Trim();
if (!builder.Environment.IsDevelopment())
{
    if (string.Equals(storageProvider, "AzureBlob", StringComparison.OrdinalIgnoreCase))
    {
        var hasStorageConn = !string.IsNullOrWhiteSpace(builder.Configuration["Storage:ConnectionString"]);
        var hasStorageUrl = !string.IsNullOrWhiteSpace(builder.Configuration["Storage:AccountUrl"]);
        if (!hasStorageConn && !hasStorageUrl)
        {
            throw new InvalidOperationException(
                "Startup failed: AzureBlob storage requires either 'Storage:AccountUrl' or 'Storage:ConnectionString' to be configured.");
        }
    }
    else if (!string.IsNullOrWhiteSpace(storageProvider) &&
             !string.Equals(storageProvider, "Local", StringComparison.OrdinalIgnoreCase))
    {
        throw new InvalidOperationException("Startup failed: Storage:Provider must be 'Local' or 'AzureBlob'.");
    }
}

var maxProofBytes = ProofFileValidator.GetMaxFileSizeBytes(builder.Configuration);
builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(options =>
{
    options.MultipartBodyLengthLimit = maxProofBytes + 65536;
});

// 1. Add DbContext with SQL Server Connection & Transient Error Resiliency
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlServer(
        connectionString,
        sqlServerOptions => sqlServerOptions.EnableRetryOnFailure(
            maxRetryCount: 5,
            maxRetryDelay: TimeSpan.FromSeconds(30),
            errorNumbersToAdd: null
        )
    ));

// HttpContext accessor for extracting user identity in scoped services
builder.Services.AddHttpContextAccessor();
builder.Services.AddScoped<ICurrentUserService, CurrentUserService>();
builder.Services.AddScoped<IJwtTokenService, JwtTokenService>();
builder.Services.AddSingleton<ITempPasswordGenerator, TempPasswordGenerator>();

var emailProvider = builder.Configuration["Email:Provider"]?.Trim();
if (string.Equals(emailProvider, "Smtp", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
}
else if (string.Equals(emailProvider, "AzureCommunication", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddScoped<IEmailSender, AzureCommunicationEmailSender>();
}
else
{
    builder.Services.AddScoped<IEmailSender, NoneEmailSender>();
}

if (string.Equals(storageProvider, "AzureBlob", StringComparison.OrdinalIgnoreCase))
{
    builder.Services.AddSingleton<IFileStorage>(_ =>
        new AzureBlobFileStorage(builder.Configuration, builder.Environment.IsDevelopment()));
}
else
{
    builder.Services.AddSingleton<IFileStorage>(_ =>
        new LocalFileStorage(builder.Environment.ContentRootPath, builder.Configuration));
}

// Services & Repositories (All Scoped to share one AppDbContext per request)
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<IAuditLogRepository, AuditLogRepository>();
builder.Services.AddScoped<IPolicyRepository, PolicyRepository>();
builder.Services.AddScoped<ISupportTicketRepository, SupportTicketRepository>();
builder.Services.AddScoped<IUserRepository, UserRepository>();
builder.Services.AddScoped<IExpenseRepository, ExpenseRepository>();
builder.Services.AddScoped<IApprovalStepRepository, ApprovalStepRepository>();
builder.Services.AddScoped<ITravelRequestRepository, TravelRequestRepository>();
builder.Services.AddScoped<IAuditService, AuditService>();
builder.Services.AddScoped<IPolicyService, PolicyService>();
builder.Services.AddScoped<ISupportService, SupportService>();
builder.Services.AddScoped<IAnalyticsService, AnalyticsService>();
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<IExpenseService, ExpenseService>();
builder.Services.AddScoped<IApprovalService, ApprovalService>();
builder.Services.AddScoped<ITravelRequestService, TravelRequestService>();
builder.Services.AddScoped<IEmployeeService, EmployeeService>();

// 2. JWT Authentication Configuration

builder.Services.AddAuthentication(options =>
{
    options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
    options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
})
.AddJwtBearer(options =>
{
    options.RequireHttpsMetadata = false;
    options.SaveToken = true;
    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuer = true,
        ValidateAudience = true,
        ValidateLifetime = true,
        ValidateIssuerSigningKey = true,
        ValidIssuer = jwtIssuer,
        ValidAudience = jwtAudience,
        IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(jwtKey)),
        RoleClaimType = System.Security.Claims.ClaimTypes.Role,
        NameClaimType = System.Security.Claims.ClaimTypes.Name
    };
});

builder.Services.AddAuthorization();

// 3. Add Controllers & JSON casing options
builder.Services.AddControllers()
    .AddJsonOptions(options =>
    {
        options.JsonSerializerOptions.PropertyNamingPolicy = System.Text.Json.JsonNamingPolicy.CamelCase;
        options.JsonSerializerOptions.ReferenceHandler = System.Text.Json.Serialization.ReferenceHandler.IgnoreCycles;
    });

// 4. Configure CORS policy for Angular frontend
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAngularApp", policy =>
    {
        if (corsOrigins.Length > 0)
        {
            policy.WithOrigins(corsOrigins);
        }
        policy.AllowAnyHeader()
            .AllowAnyMethod()
            .AllowCredentials();
    });
});

// 5. OpenAPI & Swagger UI with JWT Bearer Support
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "VoyageHub API",
        Version = "v1",
        Description = "VoyageHub Corporate Travel & Expense Management API with JWT Bearer Authentication"
    });

    options.AddSecurityDefinition("Bearer", new OpenApiSecurityScheme
    {
        Name = "Authorization",
        Description = "Enter JWT Bearer token format: Bearer {your token}",
        In = ParameterLocation.Header,
        Type = SecuritySchemeType.Http,
        Scheme = "bearer",
        BearerFormat = "JWT"
    });

    options.AddSecurityRequirement(_ => new OpenApiSecurityRequirement
    {
        {
            new OpenApiSecuritySchemeReference("Bearer"),
            new List<string>()
        }
    });
});

builder.Services.Configure<ForwardedHeadersOptions>(options =>
{
    options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto;
    options.KnownIPNetworks.Clear();
    options.KnownProxies.Clear();
});

var app = builder.Build();

if (!app.Environment.IsDevelopment() && string.IsNullOrWhiteSpace(emailProvider))
{
    app.Logger.LogInformation("Email:Provider is not configured; defaulting to None (credential emails disabled).");
}

var swaggerEnabled = builder.Configuration.GetValue<bool>("Swagger:Enabled", builder.Environment.IsDevelopment());

if (swaggerEnabled)
{
    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "VoyageHub API v1");
        c.RoutePrefix = "swagger";
    });
}

// Redirect root to Swagger UI when enabled, otherwise return 200 text response
app.MapGet("/", () => swaggerEnabled
    ? Results.Redirect("/swagger")
    : Results.Text("VoyageHub API is running.", "text/plain"));

app.UseForwardedHeaders();

if (!app.Environment.IsDevelopment())
{
    app.UseHsts();
}

app.UseCors("AllowAngularApp");

app.UseHttpsRedirection();

app.UseAuthentication();

app.Use(async (context, next) =>
{
    var path = context.Request.Path.Value ?? string.Empty;
    if (HttpMethods.IsPost(context.Request.Method) &&
        path.StartsWith("/api/expenses", StringComparison.OrdinalIgnoreCase) &&
        (path.EndsWith("/upload-proof", StringComparison.OrdinalIgnoreCase) ||
         path.EndsWith("/proof", StringComparison.OrdinalIgnoreCase)))
    {
        var bodyFeature = context.Features.Get<Microsoft.AspNetCore.Http.Features.IHttpMaxRequestBodySizeFeature>();
        if (bodyFeature != null && !bodyFeature.IsReadOnly)
        {
            bodyFeature.MaxRequestBodySize = maxProofBytes + 65536;
        }
    }

    await next();
});

app.Use(async (context, next) =>
{
    if (context.User.Identity?.IsAuthenticated == true &&
        context.User.HasClaim("must_change_password", "true"))
    {
        var path = context.Request.Path.Value ?? string.Empty;
        if (!path.Equals("/api/auth/change-password", StringComparison.OrdinalIgnoreCase) &&
            !path.Equals("/api/auth/logout", StringComparison.OrdinalIgnoreCase))
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new
            {
                message = "Password change required before accessing other resources."
            });
            return;
        }
    }

    await next();
});

app.UseAuthorization();

app.MapControllers();

await app.RunAsync();
