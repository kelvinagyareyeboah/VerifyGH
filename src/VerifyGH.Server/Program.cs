// ============================================================================
//  VerifyGH.Server - Program.cs
//  Application entry point and service/middleware configuration.
// ============================================================================

#region Using Directives

using System.Security.Claims;
using System.Text;

using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;

using VerifyGH.Server.Data;
using VerifyGH.Server.Hubs;
using VerifyGH.Server.Models;
using VerifyGH.Server.Services;

#endregion

// Create the web application builder using the command-line arguments.
var builder = WebApplication.CreateBuilder(args);

#region 1. Database & EF Core

// Read the default connection string from configuration.
// If it is missing, fail fast with a clear error message.
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection")
    ?? throw new InvalidOperationException(
        "Connection string 'DefaultConnection' not found.");

// Decide which database provider to use.
// SQLite is chosen when the connection string points to a ".db" file,
// or when the "DatabaseProvider" setting is explicitly set to "Sqlite".
var connectionStringLooksLikeSqlite = connectionString.Contains(
    ".db",
    StringComparison.OrdinalIgnoreCase);

var providerSettingIsSqlite = string.Equals(
    builder.Configuration["DatabaseProvider"],
    "Sqlite",
    StringComparison.OrdinalIgnoreCase);

var isSqlite = connectionStringLooksLikeSqlite
               || providerSettingIsSqlite;

// Register the EF Core database context with the selected provider.
builder.Services.AddDbContext<ApplicationDbContext>(options =>
{
    if (isSqlite)
    {
        // Local / lightweight development database.
        options.UseSqlite(connectionString);
    }
    else
    {
        // Default to SQL Server for everything else.
        options.UseSqlServer(connectionString);
    }
});

#endregion

#region 2. ASP.NET Identity with Password Policies

builder.Services
    .AddIdentity<ApplicationUser, IdentityRole>(options =>
    {
        // ----- Password rules -----
        options.Password.RequireDigit = true;
        options.Password.RequireLowercase = true;
        options.Password.RequireUppercase = true;
        options.Password.RequireNonAlphanumeric = false;
        options.Password.RequiredLength = 6;

        // ----- User rules -----
        options.User.RequireUniqueEmail = true;

        // ----- Sign-in rules -----
        options.SignIn.RequireConfirmedAccount = false;
    })
    .AddEntityFrameworkStores<ApplicationDbContext>()
    .AddDefaultTokenProviders();

#endregion

#region 3. Application Services

// Generates and signs JWTs for authenticated users.
builder.Services.AddScoped<ITokenService, TokenService>();

// Business logic for project-related operations.
builder.Services.AddScoped<IProjectService, ProjectService>();

#endregion

#region 4. JWT Authentication & Token Validation

// Load the "JwtSettings" section from configuration.
var jwtSettings = builder.Configuration.GetSection("JwtSettings");

// Signing secret. Falls back to a default value if none is configured.
var secretKey = jwtSettings["Secret"]
    ?? "VerifyGH_Default_Secret_Key_Fallback_32chars!";

// Pre-compute the signing key used to validate incoming tokens.
var secretKeyBytes = Encoding.UTF8.GetBytes(secretKey);
var signingKey = new SymmetricSecurityKey(secretKeyBytes);

// Resolve issuer and audience, with defaults.
var validIssuer = jwtSettings["Issuer"] ?? "VerifyGHServer";
var validAudience = jwtSettings["Audience"] ?? "VerifyGHClient";

builder.Services
    .AddAuthentication(options =>
    {
        // Use JWT bearer authentication for both authenticate and challenge.
        options.DefaultAuthenticateScheme = JwtBearerDefaults.AuthenticationScheme;
        options.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(options =>
    {
        // Allow plain HTTP metadata retrieval (needed for local development).
        options.RequireHttpsMetadata = false;

        // Keep the validated token available on the authentication properties.
        options.SaveToken = true;

        // Rules used to validate every incoming token.
        options.TokenValidationParameters = new TokenValidationParameters
        {
            // Signature validation
            ValidateIssuerSigningKey = true,
            IssuerSigningKey = signingKey,

            // Issuer validation
            ValidateIssuer = true,
            ValidIssuer = validIssuer,

            // Audience validation
            ValidateAudience = true,
            ValidAudience = validAudience,

            // Expiry validation (no grace period)
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,

            // Claim type mappings
            RoleClaimType = ClaimTypes.Role,
            NameClaimType = ClaimTypes.Name
        };

        // Allow SignalR to pass the access token through the query string,
        // because browsers cannot set custom headers on WebSocket connections.
        options.Events = new JwtBearerEvents
        {
            OnMessageReceived = context =>
            {
                // Token supplied by the SignalR client.
                var accessToken = context.Request.Query["access_token"];

                // Path of the current request.
                var path = context.HttpContext.Request.Path;

                // Only accept the query-string token for requests to SignalR hubs.
                var hasToken = !string.IsNullOrEmpty(accessToken);
                var isHubRequest = path.StartsWithSegments("/hubs");

                if (hasToken && isHubRequest)
                {
                    context.Token = accessToken;
                }

                return Task.CompletedTask;
            }
        };
    });

#endregion

#region 5. CORS Setup for Blazor WebAssembly & SignalR

builder.Services.AddCors(options =>
{
    options.AddPolicy("VerifyGHClientPolicy", policy =>
    {
        policy
            // Accept requests from any origin.
            .SetIsOriginAllowed(_ => true)

            // Accept any request header.
            .AllowAnyHeader()

            // Accept any HTTP method.
            .AllowAnyMethod()

            // Allow cookies / credentials (required by SignalR).
            .AllowCredentials();
    });
});

#endregion

#region 6. SignalR & Controllers

// Real-time communication support.
builder.Services.AddSignalR();

// MVC-style API controllers.
builder.Services.AddControllers();

#endregion

#region 7. OpenAPI / Swagger

builder.Services.AddOpenApi();

#endregion

// Build the application from the configured services.
var app = builder.Build();

#region Database Seeding

// Seed Identity roles (Student, Lecturer, Employer, Admin) and the default admin.
try
{
    await DbInitializer.SeedRolesAndAdminAsync(app.Services);
}
catch (Exception ex)
{
    // Seeding problems should not stop the app from starting.
    var logger = app.Services.GetRequiredService<ILogger<Program>>();

    logger.LogWarning(
        ex,
        "An error occurred while seeding Identity roles. " +
        "Please ensure database migrations have been applied.");
}

#endregion

#region HTTP Request Pipeline

// Expose the OpenAPI document in development only.
if (app.Environment.IsDevelopment())
{
    app.MapOpenApi();
}

// Only redirect to HTTPS in production; keep HTTP in dev for WASM compatibility.
if (!app.Environment.IsDevelopment())
{
    app.UseHttpsRedirection();
}

// CORS must run before authentication and authorization.
app.UseCors("VerifyGHClientPolicy");

// Identify the caller, then check what they are allowed to do.
app.UseAuthentication();
app.UseAuthorization();

// Map API controller endpoints.
app.MapControllers();

// Map the SignalR notification hub.
app.MapHub<NotificationHub>("/hubs/notifications");

#endregion

// Start the web server.
app.Run();
