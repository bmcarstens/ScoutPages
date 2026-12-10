using System.Security.Claims;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using Microsoft.OpenApi;
using ScoutPages.Api.Controllers;
using ScoutPages.Api.Hubs;
using ScoutPages.Api.Services;
using ScoutPages.Core.Entities;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;
using ScoutPages.Infrastructure.Data;
using ScoutPages.Infrastructure.Email;
using ScoutPages.Infrastructure.Storage;

var builder = WebApplication.CreateBuilder(args);
EnvConfig.Apply(builder.Configuration);

var settings = new AppSettings();
builder.Configuration.Bind(settings);
var dataProtectionPath = Environment.GetEnvironmentVariable("DATA_PROTECTION_PATH") ?? "./data/keys";
// Documents are always encrypted at rest: without STORAGE_ENCRYPTION_KEY, a key is made once and kept with the other keys.
if (string.IsNullOrWhiteSpace(settings.Storage.EncryptionKey))
{
    settings.Storage.GeneratedKeyFile = Path.GetFullPath(Path.Combine(dataProtectionPath, "storage.key"));
    settings.Storage.EncryptionKey = DocumentStorage.LoadOrCreateKey(settings.Storage.GeneratedKeyFile);
}
// Changing the key: a malformed STORAGE_ENCRYPTION_NEW_KEY stops the server here, before any file is written with it.
if (!string.IsNullOrWhiteSpace(settings.Storage.NewEncryptionKey)) DocumentStorage.ParseNewKey(settings.Storage.NewEncryptionKey);
builder.Services.AddSingleton(settings);
builder.Services.AddSingleton(settings.Storage);
builder.Services.AddSingleton(settings.Email);

// API documentation (OpenAPI + Swagger UI): on when developing, otherwise only with API_DOCS_ENABLED=true.
var apiDocsEnabled = builder.Environment.IsDevelopment()
    || string.Equals(Environment.GetEnvironmentVariable("API_DOCS_ENABLED"), "true", StringComparison.OrdinalIgnoreCase);
var maxUploadMb = int.TryParse(Environment.GetEnvironmentVariable("MAX_UPLOAD_MB"), out var mb) ? mb : 50;

// ─── Database ───────────────────────────────────────────────────────────────
builder.Services.AddDbContext<AppDbContext>(o => o.UseConfiguredDatabase(settings.Database));

// ─── Identity (users, password hashing, external logins) ───────────────────
builder.Services.AddIdentityCore<User>(o =>
    {
        // Emails are optional (youth and emergency contacts may have none) and unique per unit: UnitUserValidator checks them.
        o.User.RequireUniqueEmail = false;
        // Usernames are checked by UserNames.Problem (plain names, or any email address, which can use more characters).
        o.User.AllowedUserNameCharacters = "";
        o.Password.RequiredLength = 10;
        o.Password.RequireNonAlphanumeric = false;
        o.Lockout.MaxFailedAccessAttempts = 5;
    })
    .AddUserValidator<UnitUserValidator>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();
// Password reset links (and other Identity tokens) work for 2 hours.
builder.Services.Configure<DataProtectionTokenProviderOptions>(o => o.TokenLifespan = TimeSpan.FromHours(2));

builder.Services.AddDataProtection()
    .PersistKeysToFileSystem(new DirectoryInfo(dataProtectionPath))
    .SetApplicationName("ScoutPages");

// ─── Authentication ─────────────────────────────────────────────────────────
var signingKey = TokenService.LoadKey(settings.Auth.JwtSecret, dataProtectionPath);
builder.Services.AddSingleton<OrgDirectory>();
builder.Services.AddSingleton(sp => new TokenService(signingKey, settings, sp.GetRequiredService<OrgDirectory>()));

var auth = builder.Services.AddAuthentication(o =>
    {
        o.DefaultScheme = JwtBearerDefaults.AuthenticationScheme;
        o.DefaultChallengeScheme = JwtBearerDefaults.AuthenticationScheme;
    })
    .AddJwtBearer(o =>
    {
        o.MapInboundClaims = false;
        o.TokenValidationParameters = new TokenValidationParameters
        {
            ValidIssuer = TokenService.Issuer,
            ValidAudience = TokenService.Issuer,
            IssuerSigningKey = signingKey,
            NameClaimType = ClaimTypes.NameIdentifier,
            ClockSkew = TimeSpan.FromMinutes(1)
        };
        o.Events = new JwtBearerEvents
        {
            OnMessageReceived = ctx =>
            {
                var token = ctx.Request.Query["access_token"];
                if (!string.IsNullOrEmpty(token) && ctx.HttpContext.Request.Path.StartsWithSegments("/hubs"))
                    ctx.Token = token;
                return Task.CompletedTask;
            }
        };
    })
    .AddCookie(ExternalAuth.Scheme, o =>
    {
        o.Cookie.Name = "sp.external";
        o.ExpireTimeSpan = TimeSpan.FromMinutes(10);
        o.Cookie.SameSite = SameSiteMode.Lax;
    });

// Social providers are only registered when configured.
if (!string.IsNullOrWhiteSpace(settings.Auth.MicrosoftClientId))
    auth.AddMicrosoftAccount(o =>
    {
        o.SignInScheme = ExternalAuth.Scheme;
        o.ClientId = settings.Auth.MicrosoftClientId;
        o.ClientSecret = settings.Auth.MicrosoftClientSecret;
        var tenant = string.IsNullOrWhiteSpace(settings.Auth.MicrosoftTenant) ? "common" : settings.Auth.MicrosoftTenant;
        o.AuthorizationEndpoint = $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/authorize";
        o.TokenEndpoint = $"https://login.microsoftonline.com/{tenant}/oauth2/v2.0/token";
        o.CallbackPath = "/signin-microsoft";
    });
if (!string.IsNullOrWhiteSpace(settings.Auth.GoogleClientId))
    auth.AddGoogle(o =>
    {
        o.SignInScheme = ExternalAuth.Scheme;
        o.ClientId = settings.Auth.GoogleClientId;
        o.ClientSecret = settings.Auth.GoogleClientSecret;
        o.ClaimActions.MapJsonKey("picture", "picture");
        // Whether Google has checked the address (see AuthController.EmailVerified).
        o.ClaimActions.MapJsonKey("email_verified", "email_verified");
    });
if (!string.IsNullOrWhiteSpace(settings.Auth.FacebookAppId))
    auth.AddFacebook(o =>
    {
        o.SignInScheme = ExternalAuth.Scheme;
        o.AppId = settings.Auth.FacebookAppId;
        o.AppSecret = settings.Auth.FacebookAppSecret;
        o.Fields.Add("picture");
    });
if (!string.IsNullOrWhiteSpace(settings.Auth.AppleClientId))
    auth.AddApple(o =>
    {
        o.SignInScheme = ExternalAuth.Scheme;
        o.ClientId = settings.Auth.AppleClientId;
        o.TeamId = settings.Auth.AppleTeamId;
        o.KeyId = settings.Auth.AppleKeyId;
        // Apple's client secret is a short-lived token signed with the .p8 key, made as needed. An environment variable
        // holds the key on one line, so "\n" stands for its line breaks.
        var key = settings.Auth.ApplePrivateKey.Replace("\\n", "\n").Trim();
        o.GenerateClientSecret = true;
        o.PrivateKey = (_, _) => Task.FromResult(key.AsMemory());
        // Apple sends the member's name only the first time they sign in with this app, as first and last name: make
        // the full name the other providers give, for registration.
        o.Events.OnCreatingTicket = ctx =>
        {
            if (ctx.Identity is { } id && id.FindFirst(ClaimTypes.Name) == null)
            {
                var name = string.Join(' ', new[] { id.FindFirst(ClaimTypes.GivenName)?.Value, id.FindFirst(ClaimTypes.Surname)?.Value }
                    .Where(s => !string.IsNullOrWhiteSpace(s)));
                if (name.Length > 0) id.AddClaim(new Claim(ClaimTypes.Name, name));
            }
            return Task.CompletedTask;
        };
    });
builder.Services.AddAuthorization();

// ─── Storage ────────────────────────────────────────────────────────────────
builder.Services.AddSingleton<IBlobStore>(_ => settings.Storage.Provider.Trim().ToLowerInvariant() switch
{
    "azure" or "azureblob" => new AzureBlobStore(settings.Storage),
    "s3" or "aws" => new S3BlobStore(settings.Storage),
    "gcs" or "google" => new GcsBlobStore(settings.Storage),
    _ => new LocalBlobStore(settings.Storage)
});
// Scoped: new files go in the request's unit folder.
builder.Services.AddScoped<IDocumentStorage, DocumentStorage>();

// ─── Email ──────────────────────────────────────────────────────────────────
builder.Services.AddHttpClient();
// Admin > Scoutbook test: read-only calls to Scoutbook's (unofficial) API, with a short timeout.
builder.Services.AddHttpClient(ScoutbookClient.HttpClientName, c =>
{
    c.Timeout = TimeSpan.FromSeconds(20);
    c.DefaultRequestHeaders.UserAgent.ParseAdd("ScoutPages/1.0 (read-only Scoutbook test)");
});
builder.Services.AddScoped<ScoutbookClient>();
// A unit's own provider (if it has one), then EMAIL_PROVIDER, then the backup SMTP servers (see RoutingEmailSender).
try { settings.Email.BackupServers(); }
catch (Exception ex) when (ex is System.Text.Json.JsonException or FormatException)
{
    Console.Error.WriteLine($"SMTP_BACKUP_SERVERS isn't a JSON list of SMTP servers, so it's not used: {ex.Message}");
}
builder.Services.AddScoped<UnitEmail>();
builder.Services.AddScoped<RoutingEmailSender>();
builder.Services.AddScoped<IEmailSender>(sp => sp.GetRequiredService<RoutingEmailSender>());
builder.Services.AddSingleton<EmailQueue>();
builder.Services.AddHostedService<EmailWorker>();
builder.Services.AddHostedService<ScheduledAnnouncements>();
builder.Services.AddHostedService<ReminderService>();
builder.Services.AddHostedService<StorageEncryptionService>();
// Re-encrypts stored documents with STORAGE_ENCRYPTION_NEW_KEY (progress on Admin > Environment).
builder.Services.AddSingleton<KeyRotationStatus>();
builder.Services.AddHostedService<KeyRotationService>();
builder.Services.AddScoped<SignInAttempts>();

// ─── App services ───────────────────────────────────────────────────────────
builder.Services.AddHttpContextAccessor();
builder.Services.AddMemoryCache();
builder.Services.AddScoped<TenantContext>();
// The database context filters by the request's unit (TenantContext).
builder.Services.AddScoped<ScoutPages.Core.Interfaces.ITenantProvider>(sp => sp.GetRequiredService<TenantContext>());
builder.Services.AddScoped<UnitCatalog>();
builder.Services.AddScoped<UnitDeletion>();
builder.Services.AddScoped<MfaService>();
builder.Services.AddSingleton<UnitSetup>();
builder.Services.AddScoped<CurrentUser>();
builder.Services.AddScoped<AccessService>();
builder.Services.AddScoped<Reauth>();
builder.Services.AddScoped<Audit>();
builder.Services.AddScoped<Notifier>();
builder.Services.AddScoped<EmailConfirmation>();
builder.Services.AddScoped<ContactInvitations>();
builder.Services.AddSingleton<InvitationTokens>();
builder.Services.AddSingleton<EmailTemplates>();
builder.Services.AddScoped<MemberEmails>();
builder.Services.AddScoped<LocalLogin>();
builder.Services.AddScoped<LinkedAccounts>();
builder.Services.AddScoped<WelcomeMessages>();
builder.Services.AddScoped<Announcements>();
builder.Services.AddScoped<Reminders>();
builder.Services.AddScoped<EquipmentReceipts>();
builder.Services.AddSingleton<BrandingStore>();
builder.Services.AddScoped<SiteAssets>();
builder.Services.AddScoped<ListImport>();
builder.Services.AddSingleton<IconFetcher>();
builder.Services.AddSingleton<DomainVerification>();
builder.Services.AddSignalR();
builder.Services.AddControllers().AddJsonOptions(o =>
{
    o.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
    o.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.Never;
});
if (apiDocsEnabled)
    builder.Services.AddOpenApi(o => o.AddDocumentTransformer((doc, _, _) =>
    {
        doc.Info = new OpenApiInfo
        {
            Title = "ScoutPages API",
            Version = "v1",
            Description = "Every endpoint the web app uses. Sign in with POST /api/auth/login, copy the token, then choose " +
                          "Authorize and paste it. Permissions are checked on the server for the signed-in member. See docs/API.md.",
        };
        doc.Components ??= new OpenApiComponents();
        doc.Components.SecuritySchemes ??= new Dictionary<string, IOpenApiSecurityScheme>();
        doc.Components.SecuritySchemes["Bearer"] = new OpenApiSecurityScheme
        {
            Type = SecuritySchemeType.Http, Scheme = "bearer", BearerFormat = "JWT",
            Description = "The token returned by POST /api/auth/login (or /api/auth/exchange after a social sign-in).",
        };
        doc.Security ??= [];
        doc.Security.Add(new OpenApiSecurityRequirement { [new OpenApiSecuritySchemeReference("Bearer", doc)] = [] });
        return Task.CompletedTask;
    }));

builder.Services.Configure<Microsoft.AspNetCore.Http.Features.FormOptions>(o => o.MultipartBodyLengthLimit = maxUploadMb * 1024L * 1024L);
builder.WebHost.ConfigureKestrel(k =>
{
    k.Limits.MaxRequestBodySize = maxUploadMb * 1024L * 1024L;
    // No "Server: Kestrel" header (it only helps fingerprinting).
    k.AddServerHeader = false;
});
// Strict-Transport-Security on HTTPS responses (behind a proxy, X-Forwarded-Proto says it was HTTPS). Not includeSubDomains:
// other sites on the same domain may not use HTTPS.
builder.Services.AddHsts(o => { o.MaxAge = TimeSpan.FromDays(365); o.IncludeSubDomains = false; });
// Forwarded headers only from trusted proxies (TRUSTED_PROXIES; default loopback and private networks), and limits per
// client on sign-in, registration and creating units.
builder.Services.Configure<ForwardedHeadersOptions>(TrustedProxies.Configure);
RateLimits.Add(builder.Services);
var corsOrigins = (Environment.GetEnvironmentVariable("CORS_ORIGINS") ?? "http://localhost:4200")
    .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
builder.Services.AddCors(o => o.AddDefaultPolicy(p => p.WithOrigins(corsOrigins).AllowAnyHeader().AllowAnyMethod().AllowCredentials()));

var app = builder.Build();

// ─── Migrate + seed ─────────────────────────────────────────────────────────
using (var scope = app.Services.CreateScope())
{
    var log = scope.ServiceProvider.GetRequiredService<ILogger<Program>>();
    var db = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    log.LogInformation("Database provider: {Provider}", DatabaseSetup.Normalize(settings.Database.Provider));
    // Wait for a database server that is still starting (e.g. in docker compose), then migrate once.
    for (var attempt = 1; attempt <= 20; attempt++)
    {
        try { if (await db.Database.CanConnectAsync()) break; }
        catch (Exception ex) { log.LogDebug(ex, "Connect attempt failed"); }
        if (DatabaseSetup.Normalize(settings.Database.Provider) == "sqlite") break; // created on demand
        log.LogWarning("Waiting for the database ({Attempt}/20)...", attempt);
        await Task.Delay(3000);
    }
    await db.Database.MigrateAsync();
    // The unit types (config/unit-types in storage; written from the templates on a new install).
    await UnitTypes.LoadAsync(scope.ServiceProvider.GetRequiredService<IBlobStore>(), log);
    // Every unit's lookup data, images, default lists and branding (and the unit itself on a new single-unit site).
    await scope.ServiceProvider.GetRequiredService<UnitSetup>().EnsureAsync();
    // Email + password sign-in is per unit now (off for new units): units whose members already use passwords keep it.
    await LocalLogin.EnsureUnitsAsync(app.Services, log);
    log.LogInformation("Deployment: {Mode} ({Count} unit(s))", settings.MultiUnit ? "multi-unit" : "single unit",
        scope.ServiceProvider.GetRequiredService<OrgDirectory>().All.Count);
    if (settings.Storage.GeneratedKeyFile is { } keyFile)
        log.LogWarning("STORAGE_ENCRYPTION_KEY is blank: documents are encrypted with the key in {KeyFile}. Back it up: without it, stored documents can't be read.", keyFile);
}

// Errors never show exception details (type, message, stack trace), in any environment, including Development: the
// response is a plain message and a trace id to find the full error in the server log. A save that lost a race with
// another request (a concurrency conflict) is a 409 "try again".
app.UseExceptionHandler(errors => errors.Run(async ctx =>
{
    var ex = ctx.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerFeature>()?.Error;
    var conflict = ex is Microsoft.EntityFrameworkCore.DbUpdateConcurrencyException;
    ctx.Response.StatusCode = conflict ? StatusCodes.Status409Conflict : StatusCodes.Status500InternalServerError;
    ctx.Response.Headers.CacheControl = "no-store";
    await ctx.Response.WriteAsJsonAsync(new
    {
        error = conflict ? "Someone else changed this at the same time. Please try again." : "Something went wrong. Please try again.",
        traceId = System.Diagnostics.Activity.Current?.Id ?? ctx.TraceIdentifier,
    });
}));
app.UseForwardedHeaders();
app.UseMiddleware<SecurityHeaders>(apiDocsEnabled);
if (!app.Environment.IsDevelopment()) app.UseHsts();
if (apiDocsEnabled)
{
    // /openapi/v1.json (the document) and /swagger (the interactive page).
    app.MapOpenApi();
    app.UseSwaggerUI(o =>
    {
        o.SwaggerEndpoint("/openapi/v1.json", "ScoutPages API v1");
        o.RoutePrefix = "swagger";
        o.DocumentTitle = "ScoutPages API";
        o.EnablePersistAuthorization();
    });
}
app.UseDefaultFiles();
app.UseStaticFiles();
app.UseCors();
app.UseRateLimiter();
app.UseAuthentication();
app.UseMiddleware<TenantMiddleware>();
app.UseMiddleware<CurrentUserMiddleware>();
app.UseMiddleware<FeatureGate>();
app.UseAuthorization();
app.MapControllers();
// Live connections close when their sign-in expires, instead of receiving messages for as long as they stay open.
app.MapHub<MessagingHub>("/hubs/messaging", o => o.CloseOnAuthenticationExpiration = true);
app.MapGet("/healthz", () => Results.Ok(new { status = "ok" }))
    .WithSummary("Health check for Docker and load balancers.").WithTags("Health");
app.MapFallbackToFile("index.html");

app.Run();

public partial class Program;
