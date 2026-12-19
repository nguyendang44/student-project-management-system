using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class PasswordChangeIntegrationTests
{
    private const string OldPassword = "CurrentPassword!123";
    private const string NewPassword = " NewPassword!456 ";
    private const string Path = "/api/v1/auth/change-password";
    private sealed class TestApp : WebApplicationFactory<Program>
    {
        private readonly string database = "password-change-" + Guid.NewGuid();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, c) => c.AddInMemoryCollection(new Dictionary<string, string?>
            {
                ["ConnectionStrings:Default"] = "Testing-Not-Used",
                ["Jwt:Key"] = "TEST-ONLY-PASSWORD-CHANGE-KEY-MUST-NOT-BE-USED-IN-PRODUCTION-2026",
                ["Jwt:Issuer"] = "StudentProjects", ["Jwt:Audience"] = "StudentProjects-Frontend"
            }));
            builder.ConfigureTestServices(s =>
            {
                s.RemoveAll<IDbContextOptionsConfiguration<StudentProjectsDbContext>>();
                s.RemoveAll<DbContextOptions<StudentProjectsDbContext>>();
                s.AddDbContext<StudentProjectsDbContext>(o => o.UseInMemoryDatabase(database));
            });
        }
        public async Task SeedAsync()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            await db.Database.EnsureCreatedAsync();
            foreach (var (role, roleId) in new[] { ("Student", RoleIds.Student), ("Lecturer", RoleIds.Lecturer), ("Admin", RoleIds.Admin) })
            {
                var user = new User { FullName = role, Email = role.ToLowerInvariant() + "@test.local", RoleId = roleId };
                user.PasswordHash = new PasswordHasher<User>().HashPassword(user, OldPassword);
                db.Users.Add(user);
                if (role == "Student") db.Students.Add(new StudentProfile { UserId = user.Id, StudentCode = "ST-TEST" });
                if (role == "Lecturer") db.Lecturers.Add(new LecturerProfile { UserId = user.Id, Specialty = "Testing" });
            }
            await db.SaveChangesAsync();
        }
        public async Task<T> ReadDb<T>(Func<StudentProjectsDbContext, Task<T>> read)
        {
            using var scope = Services.CreateScope();
            return await read(scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>());
        }
    }
    private static async Task<string> Login(HttpClient client, string email, string password = OldPassword)
    {
        using var response = await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password });
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        using var json = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        return json.RootElement.GetProperty("accessToken").GetString()!;
    }
    private static object Input(string current = OldPassword, string next = NewPassword, string confirm = NewPassword) =>
        new { currentPassword = current, newPassword = next, confirmPassword = confirm };

    [Theory]
    [InlineData("student@test.local")]
    [InlineData("lecturer@test.local")]
    [InlineData("admin@test.local")]
    public async Task ChangeOwnPassword_HashesAuditsAndRevokesAllOldTokens(string email)
    {
        using var app = new TestApp(); using var client = app.CreateClient(); await app.SeedAsync();
        var old = await Login(client, email); var other = await Login(client, email);
        var before = await app.ReadDb(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        var untouched = await app.ReadDb(db => db.Users.AsNoTracking().Where(u => u.Email != email).Select(u => new { u.Id, u.PasswordHash, u.TokenVersion }).ToListAsync());
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", old);
        using var result = await client.PostAsJsonAsync(Path, Input());
        Assert.Equal(HttpStatusCode.NoContent, result.StatusCode);
        Assert.Equal("", await result.Content.ReadAsStringAsync());
        var after = await app.ReadDb(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == email));
        Assert.NotEqual(before.PasswordHash, after.PasswordHash); Assert.NotEqual(NewPassword, after.PasswordHash);
        Assert.Equal(PasswordVerificationResult.Success, new PasswordHasher<User>().VerifyHashedPassword(after, after.PasswordHash, NewPassword));
        Assert.Equal(before.TokenVersion + 1, after.TokenVersion);
        Assert.Equal(before.FullName, after.FullName); Assert.Equal(before.Email, after.Email);
        var audits = await app.ReadDb(db => db.AuditEntries.Where(a => a.Action == "USER_PASSWORD_CHANGED").ToListAsync());
        var audit = Assert.Single(audits); Assert.Equal(after.Id, audit.ActorUserId); Assert.Equal(after.Id, audit.EntityId);
        foreach (var token in new[] { old, other })
        {
            client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
            Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Path, Input())).StatusCode);
        }
        client.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync("/api/v1/auth/login", new { email, password = OldPassword })).StatusCode);
        var fresh = await Login(client, email, NewPassword);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", fresh);
        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/api/v1/auth/me")).StatusCode);
        var others = await app.ReadDb(db => db.Users.AsNoTracking().Where(u => u.Email != email).Select(u => new { u.Id, u.PasswordHash, u.TokenVersion }).ToListAsync());
        Assert.Equal(untouched.OrderBy(u => u.Id), others.OrderBy(u => u.Id));
    }

    [Theory]
    [InlineData("wrong", NewPassword, NewPassword, "CURRENT_PASSWORD_INCORRECT")]
    [InlineData(OldPassword, "short", "short", "INVALID_PASSWORD")]
    [InlineData(OldPassword, "            ", "            ", "INVALID_PASSWORD")]
    [InlineData(OldPassword, NewPassword, "OtherPassword!123", "PASSWORD_CONFIRMATION_MISMATCH")]
    [InlineData(OldPassword, OldPassword, OldPassword, "PASSWORD_UNCHANGED")]
    public async Task RejectedInputs_DoNotChangeHashVersionOrAudit(string current, string next, string confirm, string code)
    {
        using var app = new TestApp();using var client = app.CreateClient();await app.SeedAsync();
        var token = await Login(client, "student@test.local");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        var before = await app.ReadDb(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == "student@test.local"));
        using var response = await client.PostAsJsonAsync(Path, Input(current, next, confirm));
        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        using var json = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        Assert.Equal(code, json.RootElement.GetProperty("code").GetString());
        var after = await app.ReadDb(db => db.Users.AsNoTracking().SingleAsync(u => u.Email == before.Email));
        Assert.Equal(before.PasswordHash, after.PasswordHash);Assert.Equal(before.TokenVersion, after.TokenVersion);
        Assert.False(await app.ReadDb(db => db.AuditEntries.AnyAsync(a => a.Action == "USER_PASSWORD_CHANGED")));
    }

    [Fact]
    public async Task Anonymous_DisabledAndRevokedSessions_CannotChangePassword()
    {
        using var app = new TestApp();using var client = app.CreateClient();await app.SeedAsync();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Path, Input())).StatusCode);
        var token = await Login(client, "student@test.local");
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        await client.PostAsync("/api/v1/auth/logout", null);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Path, Input())).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;token = await Login(client, "lecturer@test.local");
        await app.ReadDb(async db => { var u = await db.Users.SingleAsync(u => u.Email == "lecturer@test.local");u.IsActive = false;await db.SaveChangesAsync();return true; });
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", token);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsJsonAsync(Path, Input())).StatusCode);
    }

    [Fact]
    public async Task InvalidBodyAndLengthLimits_AreRejected()
    {
        using var app = new TestApp();using var client = app.CreateClient();await app.SeedAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(client, "student@test.local"));
        using var noBody = new StringContent("null", System.Text.Encoding.UTF8, "application/json");
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Path, noBody)).StatusCode);
        foreach (var input in new[] { Input(next: new string('a', 129), confirm: new string('a', 129)), Input(current: new string('a', 1025)) })
            Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsJsonAsync(Path, input)).StatusCode);
    }

    [Fact]
    public async Task ChangingPassword_DoesNotAllowEditingOwnProfile()
    {
        using var app = new TestApp();using var client = app.CreateClient();await app.SeedAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(client, "student@test.local"));
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PutAsJsonAsync("/api/v1/users/me/profile", new { fullName = "Changed" })).StatusCode);
        using var profile = (await client.GetFromJsonAsync<JsonDocument>("/api/v1/users/me/profile"))!;
        Assert.Equal("Student", profile.RootElement.GetProperty("fullName").GetString());
    }
    [Theory]
    [InlineData(12)]
    [InlineData(128)]
    public async Task PasswordLengthBoundaries_AreAccepted(int length)
    {
        using var app = new TestApp();using var client = app.CreateClient();await app.SeedAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(client, "student@test.local"));
        var next = new string('z', length);
        Assert.Equal(HttpStatusCode.NoContent, (await client.PostAsJsonAsync(Path, Input(next: next, confirm: next))).StatusCode);
        client.DefaultRequestHeaders.Authorization = null;
        Assert.False(string.IsNullOrEmpty(await Login(client, "student@test.local", next)));
    }

    [Fact]
    public async Task RepeatedIncorrectCurrentPassword_IsRateLimited()
    {
        using var app = new TestApp();using var client = app.CreateClient();await app.SeedAsync();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", await Login(client, "student@test.local"));
        var statuses = new List<HttpStatusCode>();
        for (var i = 0; i < 21; i++)
            statuses.Add((await client.PostAsJsonAsync(Path, Input(current: "wrong"))).StatusCode);
        Assert.Contains(HttpStatusCode.BadRequest, statuses);
        Assert.Contains(HttpStatusCode.TooManyRequests, statuses);
        Assert.False(await app.ReadDb(db => db.AuditEntries.AnyAsync(a => a.Action == "USER_PASSWORD_CHANGED")));
    }

}
