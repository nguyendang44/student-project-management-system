using System.IO.Compression;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text;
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
using Microsoft.Extensions.Hosting;
using StudentProjects.Api.Services;
using StudentProjects.Domain.Entities;
using StudentProjects.Domain.Enums;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class WeeklyReportsIntegrationTests
{
    private const string Password = "weekly-report-test-password";
    private static readonly Guid Owner = Guid.NewGuid(), Other = Guid.NewGuid(), Lecturer = Guid.NewGuid(), WrongLecturer = Guid.NewGuid(), Admin = Guid.NewGuid(), ProjectId = Guid.NewGuid();
    internal sealed class TestApp(Action<IServiceCollection>? configure = null) : WebApplicationFactory<Program>
    {
        private readonly string database = "weekly-" + Guid.NewGuid();
        protected override void ConfigureWebHost(IWebHostBuilder builder)
        {
            builder.UseEnvironment("Testing");
            builder.ConfigureAppConfiguration((_, config) => config.AddInMemoryCollection(new Dictionary<string, string?> {
                ["Jwt:Key"] = "WEEKLY-REPORT-TEST-KEY-AT-LEAST-32-BYTES-LONG", ["Jwt:Issuer"] = "weekly-test",
                ["Jwt:Audience"] = "weekly-test", ["ConnectionStrings:Default"] = "Testing-Not-Used"
            }));
            builder.ConfigureTestServices(services =>
            {
                services.RemoveAll<IDbContextOptionsConfiguration<StudentProjectsDbContext>>();
                services.RemoveAll<DbContextOptions<StudentProjectsDbContext>>();
                services.AddDbContext<StudentProjectsDbContext>(o => o.UseInMemoryDatabase(database));
                services.RemoveAll<IDbContextOptionsConfiguration<WeeklyReportsDbContext>>();
                services.RemoveAll<DbContextOptions<WeeklyReportsDbContext>>();
                services.AddDbContext<WeeklyReportsDbContext>(o => o.UseInMemoryDatabase(database + "-files"));
                foreach (var d in services.Where(d => d.ServiceType == typeof(IHostedService) &&
                    d.ImplementationType?.Namespace == "StudentProjects.Api.Services").ToArray()) services.Remove(d);
                configure?.Invoke(services);
            });
        }
        public async Task Seed()
        {
            using var scope = Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            await db.Database.EnsureCreatedAsync();
            await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Database.EnsureCreatedAsync();
            foreach (var (id, email, role) in new[] { (Owner, "owner", RoleIds.Student), (Other, "other", RoleIds.Student),
                (Lecturer, "lecturer", RoleIds.Lecturer), (WrongLecturer, "wrong", RoleIds.Lecturer), (Admin, "admin", RoleIds.Admin) })
            {
                var user = new User { Id = id, Email = email + "@weekly.test", FullName = email, RoleId = role, IsActive = true };
                user.PasswordHash = new PasswordHasher<User>().HashPassword(user, Password); db.Users.Add(user);
            }
            db.Projects.Add(new Project { Id = ProjectId, StudentUserId = Owner, LecturerUserId = Lecturer, Status = ProjectStatus.IN_PROGRESS });
            await db.SaveChangesAsync();
        }
    }
    internal static async Task<HttpClient> Login(TestApp app, string name)
    {
        var client = app.CreateClient();
        var login = await client.PostAsJsonAsync("/api/v1/auth/login", new { email = name + "@weekly.test", password = Password });
        Assert.Equal(HttpStatusCode.OK, login.StatusCode);
        using var json = (await login.Content.ReadFromJsonAsync<JsonDocument>())!;
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", json.RootElement.GetProperty("accessToken").GetString());
        return client;
    }
    private static byte[] Word(string text = "Đã thêm API liên kết repository")
    {
        using var memory = new MemoryStream();
        using (var archive = new ZipArchive(memory, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(archive.CreateEntry("word/document.xml").Open(), Encoding.UTF8))
            writer.Write("<w:document xmlns:w=\"http://schemas.openxmlformats.org/wordprocessingml/2006/main\"><w:body><w:p><w:r><w:t>" + text + "</w:t></w:r></w:p></w:body></w:document>");
        return memory.ToArray();
    }
    private static MultipartFormDataContent Form(byte[]? bytes = null, string name = "Bao-cao.docx", string start = "2026-11-23", string end = "2026-11-29", string? git = null)
    {
        var form = new MultipartFormDataContent {
            { new StringContent("Báo cáo tuần"), "title" }, { new StringContent(start), "weekStart" },
            { new StringContent(end), "weekEnd" }, { new StringContent("Đã làm chức năng GitHub"), "summary" },
            { new ByteArrayContent(bytes ?? Word()), "file", name }
        };
        if (git is not null) form.Add(new StringContent(git), "gitProgressRunId");
        return form;
    }
    private static string Url => $"/api/v1/v11/projects/{ProjectId}/weekly-reports";

    [Fact]
    public async Task Owner_can_submit_and_assigned_lecturer_downloads_exact_saved_word()
    {
        using var app = new TestApp(); await app.Seed();
        using var student = await Login(app, "owner"); using var teacher = await Login(app, "lecturer");
        var bytes = Word(); using var form = Form(bytes);
        var response = await student.PostAsync(Url, form); Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        using var created = (await response.Content.ReadFromJsonAsync<JsonDocument>())!;
        var id = created.RootElement.GetProperty("id").GetGuid();
        var historyText = await teacher.GetStringAsync(Url);
        using var history = JsonDocument.Parse(historyText);
        Assert.Equal(1, history.RootElement.GetProperty("total").GetInt32());
        Assert.DoesNotContain("fileContent", historyText);
        var download = await teacher.GetAsync($"/api/v1/v11/weekly-reports/{id}/file");
        Assert.Equal(HttpStatusCode.OK, download.StatusCode);
        Assert.Equal(bytes, await download.Content.ReadAsByteArrayAsync());
        Assert.Equal(WeeklyReportRules.ContentType, download.Content.Headers.ContentType?.MediaType);
        Assert.Contains("no-store", download.Headers.CacheControl!.ToString());
    }

    [Theory]
    [InlineData("other")]
    [InlineData("wrong")]
    public async Task Other_project_members_cannot_list_or_download(string login)
    {
        using var app = new TestApp(); await app.Seed(); using var owner = await Login(app, "owner");
        using var form = Form(); using var created = (await (await owner.PostAsync(Url, form)).Content.ReadFromJsonAsync<JsonDocument>())!;
        var id = created.RootElement.GetProperty("id").GetGuid(); using var outsider = await Login(app, login);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.GetAsync($"/api/v1/v11/weekly-reports/{id}/file")).StatusCode);
    }

    [Theory]
    [InlineData("lecturer")]
    [InlineData("admin")]
    [InlineData("other")]
    public async Task Only_the_owner_student_can_submit(string login)
    {
        using var app = new TestApp(); await app.Seed(); using var client = await Login(app, login); using var form = Form();
        Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync(Url, form)).StatusCode);
        using var scope = app.Services.CreateScope(); Assert.Empty(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Reports.ToListAsync());
    }

    [Theory]
    [InlineData("2026-11-23", "2026-11-30")]
    [InlineData("2026-11-29", "2026-11-23")]
    [InlineData("23/11/2026", "2026-11-29")]
    public async Task Invalid_dates_do_not_store_a_report(string start, string end)
    {
        using var app = new TestApp(); await app.Seed(); using var client = await Login(app, "owner"); using var form = Form(start: start, end: end);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Url, form)).StatusCode);
    }

    [Theory]
    [InlineData("Bao-cao.pdf", true)]
    [InlineData("Bao-cao.docx", false)]
    public async Task Wrong_extension_or_fake_docx_is_rejected(string name, bool validZip)
    {
        using var app = new TestApp(); await app.Seed(); using var client = await Login(app, "owner");
        using var form = Form(validZip ? Word() : Encoding.UTF8.GetBytes("Not a Word ZIP"), name);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Url, form)).StatusCode);
    }

    [Fact]
    public async Task Unknown_git_report_cannot_be_attached_and_resubmission_keeps_both_versions()
    {
        using var app = new TestApp(); await app.Seed(); using var client = await Login(app, "owner");
        using (var invalid = Form(git: Guid.NewGuid().ToString())) Assert.Equal(HttpStatusCode.BadRequest, (await client.PostAsync(Url, invalid)).StatusCode);
        using (var first = Form()) Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(Url, first)).StatusCode);
        using (var second = Form(Word("Bổ sung kết quả trong cùng tuần"))) Assert.Equal(HttpStatusCode.Created, (await client.PostAsync(Url, second)).StatusCode);
        using var history = JsonDocument.Parse(await client.GetStringAsync(Url));
        Assert.Equal(2, history.RootElement.GetProperty("total").GetInt32());
    }

    [Fact]
    public async Task Anonymous_users_cannot_read_or_submit()
    {
        using var app = new TestApp(); await app.Seed(); using var client = app.CreateClient(); using var form = Form();
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync(Url)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.PostAsync(Url, form)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await client.GetAsync($"/api/v1/v11/weekly-reports/{Guid.NewGuid()}/file")).StatusCode);
    }

    [Fact]
    public async Task Oversize_request_is_rejected_without_storing_file_bytes()
    {
        using var app = new TestApp(); await app.Seed(); using var client = await Login(app, "owner");
        using var form = Form(new byte[WeeklyReportRules.MaxFileBytes + 64 * 1024]);
        Assert.Equal(HttpStatusCode.RequestEntityTooLarge, (await client.PostAsync(Url, form)).StatusCode);
        using var scope = app.Services.CreateScope();
        Assert.Empty(await scope.ServiceProvider.GetRequiredService<WeeklyReportsDbContext>().Reports.ToListAsync());
    }
}
