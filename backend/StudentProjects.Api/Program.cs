using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using StudentProjects.Api.Endpoints;
using StudentProjects.Api.Operations;
using StudentProjects.Api.Configuration;
using StudentProjects.Api.Services;
// V080_AUTOMATION_GUIDANCE
using StudentProjects.Api.Security;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure;
using StudentProjects.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);
builder.WebHost.UseUrls("http://localhost:5103");
builder.Services.AddOpenApi();
builder.Services.AddInfrastructureSkeleton(builder.Configuration);
builder.Services.AddDbContext<WeeklyReportsDbContext>(options =>
    options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddScoped<IPasswordHasher<User>, PasswordHasher<User>>();
builder.Services.AddSingleton<TokenService>();
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    options.AddPolicy("analysis-start", http => RateLimitPartition.GetFixedWindowLimiter(
    partitionKey: http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
    factory: _ => new FixedWindowRateLimiterOptions
    {
        PermitLimit = 8, Window = TimeSpan.FromHours(1), QueueLimit = 0, AutoReplenishment = true
    }));
options.AddPolicy("word-comparison", http => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: http.User.FindFirstValue(ClaimTypes.NameIdentifier) ?? http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 120, Window = TimeSpan.FromHours(1), QueueLimit = 0, AutoReplenishment = true
        }));
options.AddPolicy("auth-login", http => RateLimitPartition.GetFixedWindowLimiter(
        partitionKey: http.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        factory: _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = 20, Window = TimeSpan.FromMinutes(1), QueueLimit = 0, AutoReplenishment = true
        }));
});

// JWT options are built after the test host has applied its configuration overrides.
// Do not capture the key/issuer/audience during Program's early startup phase.
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme).AddJwtBearer(options =>
{
    var key = builder.Configuration["Jwt:Key"];
    var issuer = builder.Configuration["Jwt:Issuer"];
    var audience = builder.Configuration["Jwt:Audience"];
    if (string.IsNullOrWhiteSpace(key) || Encoding.UTF8.GetByteCount(key) < 32 ||
        string.IsNullOrWhiteSpace(issuer) || string.IsNullOrWhiteSpace(audience))
        throw new InvalidOperationException("Configure Jwt:Key (32+ bytes), Jwt:Issuer, Jwt:Audience via user-secrets or environment.");

    options.TokenValidationParameters = new TokenValidationParameters
    {
        ValidateIssuerSigningKey = true, IssuerSigningKey = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)),
        ValidateIssuer = true, ValidIssuer = issuer,
        ValidateAudience = true, ValidAudience = audience,
        ValidateLifetime = true, RequireExpirationTime = true, RequireSignedTokens = true,
        ClockSkew = TimeSpan.FromSeconds(30)
    };
    options.Events = new JwtBearerEvents
    {
        OnTokenValidated = async ctx =>
        {
            var sub = ctx.Principal?.FindFirstValue(ClaimTypes.NameIdentifier) ??
                      ctx.Principal?.FindFirstValue(JwtRegisteredClaimNames.Sub);
            var role = ctx.Principal?.FindFirstValue(ClaimTypes.Role);
            var version = ctx.Principal?.FindFirstValue("token_version");
            if (!Guid.TryParse(sub, out var userId) ||
                !int.TryParse(version, out var tokenVersion) || string.IsNullOrWhiteSpace(role))
            {
                ctx.Fail("Invalid token claims."); return;
            }
            var db = ctx.HttpContext.RequestServices.GetRequiredService<StudentProjectsDbContext>();
            var user = await db.Users.AsNoTracking().Include(x => x.Role).SingleOrDefaultAsync(x => x.Id == userId);
            if (user is null || !user.IsActive || user.TokenVersion != tokenVersion || user.Role.Name != role)
                ctx.Fail("Token has been revoked, the role has changed, or the account is disabled.");
        }
    };
});
builder.Services.AddAuthorization();
// V010_GITHUB_PUBLIC_INTEGRATION
builder.Services.AddMemoryCache();
builder.Services.AddHttpClient<IGitHubPublicClient, GitHubPublicClient>(http =>
{
    http.BaseAddress = new Uri("https://api.github.com/");
    http.Timeout = TimeSpan.FromSeconds(10);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
// V011_AI_CODE_ANALYSIS: public GitHub source snapshot, structured AI review, DB worker.
builder.Services.AddHttpClient<GitHubSnapshotClient>(client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.Timeout = TimeSpan.FromSeconds(20);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<AiCodeReviewClient>(client =>
{
    client.BaseAddress = new Uri("http://127.0.0.1:11434/");
    client.Timeout = TimeSpan.FromMinutes(10);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHostedService<CodeAnalysisWorker>();
// V011_GIT_PROGRESS: immutable GitHub compare SHAs, local Ollama and persisted worker results.
builder.Services.AddHttpClient<GitHubProgressClient>(client =>
{
    client.BaseAddress = new Uri("https://api.github.com/");
    client.Timeout = TimeSpan.FromSeconds(30);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddHttpClient<AiGitProgressClient>(client =>
{
    client.BaseAddress = new Uri("http://127.0.0.1:11434/");
    client.Timeout = TimeSpan.FromMinutes(10);
}).ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler { AllowAutoRedirect = false });
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddDbContext<OperationsDbContext>(options=>options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddDbContext<SettingsDbContext>(options=>options.UseSqlServer(builder.Configuration.GetConnectionString("Default")));
builder.Services.AddSingleton<OperationsStore>();
builder.Services.AddSingleton<AutomationCoordinator>();
builder.Services.AddSingleton<AuditSnapshotInterceptor>();
builder.Services.AddDbContext<StudentProjectsDbContext>((services,options)=>options.AddInterceptors(services.GetRequiredService<AuditSnapshotInterceptor>()));
builder.Services.AddScoped<GitProgressScheduleProcessor>();
builder.Services.AddHostedService<GitProgressScheduleWorker>();
builder.Services.AddHostedService<GitProgressWorker>();
builder.Services.AddHostedService<MilestoneAutoAssessmentWorker>();

builder.Services.AddSingleton<V08NotificationEngine>();
builder.Services.AddHostedService<V08NotifierWorker>();
var app = builder.Build();
// Fail fast in every environment if essential configuration is still missing.
// Configuration is complete here, including WebApplicationFactory's test overrides.
if (string.IsNullOrWhiteSpace(app.Configuration.GetConnectionString("Default")))
    throw new InvalidOperationException("Configure ConnectionStrings:Default for SQL Server.");
var startupKey = app.Configuration["Jwt:Key"];
if (string.IsNullOrWhiteSpace(startupKey) || Encoding.UTF8.GetByteCount(startupKey) < 32 ||
    string.IsNullOrWhiteSpace(app.Configuration["Jwt:Issuer"]) ||
    string.IsNullOrWhiteSpace(app.Configuration["Jwt:Audience"]))
    throw new InvalidOperationException("Configure Jwt:Key (32+ bytes), Jwt:Issuer, Jwt:Audience via user-secrets or environment.");
if (app.Environment.IsDevelopment()) app.MapOpenApi();
app.Use(async (context,next)=>{
 try{await next(context);}
 catch(OperationCanceledException)when(context.RequestAborted.IsCancellationRequested){throw;}
 catch(Exception ex){
  var id=await context.RequestServices.GetRequiredService<OperationsStore>().Fault("http",ex,CancellationToken.None);
  if(context.Response.HasStarted)throw;
  context.Response.Clear();context.Response.StatusCode=500;
  await context.Response.WriteAsJsonAsync(new{code="SYSTEM_ERROR",message="Có lỗi kỹ thuật khi xử lý yêu cầu. Vui lòng thử lại hoặc liên hệ quản trị viên.",traceId=id?.ToString()??context.TraceIdentifier});
 }
});
app.UseRouting();
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapGet("/health", () => Results.Ok(new { status = "ok", service = "StudentProjects API + Auth, Users and Topic Management v0.5 + Lecturer Supervision v0.6" }));
app.MapAuthEndpoints();
app.MapGlobalLecturerCapacityEndpoints();
app.MapProjectProgressV07Endpoints();
app.MapV08Endpoints();
app.MapGitHubV10Endpoints();
app.MapCodeAnalysisV11Endpoints();
app.MapGitProgressV11Endpoints();
app.MapWeeklyReportsEndpoints();
app.MapUserManagementEndpoints();
app.MapSkeletonEndpoints();
app.MapOperationsEndpoints();
app.MapSystemSettingsEndpoints();
app.MapTopicEndpoints();
app.MapLecturerSupervisionEndpoints();
await DevAdminSeeder.SeedAsync(app);
app.Run();

public partial class Program { } // WebApplicationFactory test entry point
