using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using StudentProjects.Api.Services;
using StudentProjects.Infrastructure.Persistence;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class WordAutomaticRecognitionTests
{
    private static string Fixture => Path.Combine(AppContext.BaseDirectory, "Fixtures", "WordInputOutputReport.docx");
    private static AiGitProgressClient Client(HttpClient http) => new(http, new ConfigurationBuilder().Build());

    [Fact]
    public async Task Actual_input_output_report_is_fully_sent_even_when_preview_suggests_zero()
    {
        using var input = File.OpenRead(Fixture);
        var parsed = GitProgressWordComparison.ReadDocument(input);
        Assert.Equal(75, parsed.Items.Count);
        var document = parsed with { Items = parsed.Items.Select(i => i with { Kind = "context", Suggested = false }).ToArray() };
        var sent = new List<int>();
        using var http = new HttpClient(new Reply(rows => {
            sent.AddRange(rows.Select(r => r.GetProperty("id").GetInt32()));
            return new { items = rows.Select(r => new { id = r.GetProperty("id").GetInt32(),
                kind = r.GetProperty("text").GetString()!.Contains("Backend", StringComparison.OrdinalIgnoreCase) ? "work" : "context" }).ToArray() };
        })) { BaseAddress = new("http://localhost:11434/") };
        var answer = await Client(http).RecognizeWordAsync(document, CancellationToken.None);
        Assert.Equal(75, answer.ReadItems); Assert.NotEmpty(answer.Claims);
        Assert.Equal(Enumerable.Range(1, 75), sent);
        Assert.Equal(answer.ReadItems, answer.WorkItems + answer.PlanItems + answer.ContextItems);
        Assert.All(answer.Claims, claim => Assert.Equal(parsed.Items.Single(i => i.Id == claim.Id).Text, claim.Text));
        Assert.DoesNotContain(answer.Claims, c => c.Text.StartsWith("Mục đích:") || c.Text.StartsWith("Mức xác minh:"));
    }

    [Fact]
    public async Task Explicit_plans_and_field_labels_do_not_become_achievements_when_model_mislabels_them()
    {
        var items = new[] {
            new WordDocumentItem(1,"Backend thêm API repository.","1 Liên kết repository","Đoạn 1","context",false),
            new WordDocumentItem(2,"Tạo chức năng thanh toán.","Kế hoạch › Backend","Đoạn 2","context",false),
            new WordDocumentItem(3,"Input: mã đồ án.","1 Liên kết repository","Đoạn 3","context",false),
            new WordDocumentItem(4,"Mã nguồn liên quan: GitHub.cs.","1 Liên kết repository","Đoạn 4","context",false)
        };
        using var http = new HttpClient(new Reply(rows => new { items = rows.Select(r => new { id = r.GetProperty("id").GetInt32(), kind = "work" }) })) { BaseAddress = new("http://localhost:11434/") };
        var answer = await Client(http).RecognizeWordAsync(new(150,4,0,0,0,items,[]), CancellationToken.None);
        Assert.Equal(1, Assert.Single(answer.Claims).Id); Assert.Equal(1, answer.PlanItems); Assert.Equal(2, answer.ContextItems);
    }

    [Theory]
    [InlineData("{}")]
    [InlineData("{\"items\":[]}")]
    [InlineData("{\"items\":[{\"id\":999,\"kind\":\"work\"}]}")]
    [InlineData("{\"items\":[{\"id\":1,\"kind\":\"full\"}]}")]
    [InlineData("{\"items\":[{\"id\":\"1\",\"kind\":\"work\"}]}")]
    public void Missing_invalid_or_invented_classifications_are_rejected(string text)
    {
        using var json = JsonDocument.Parse(text);
        Assert.Throws<InvalidDataException>(() => WordRecognitionPolicy.Validate(json.RootElement,
            [new(1,"Thêm API.","Backend","Đoạn 1","context",false)]));
    }

    [Fact]
    public void Duplicate_ids_are_rejected_and_long_documents_are_batched_without_omission()
    {
        var items = Enumerable.Range(1, 205).Select(i => new WordDocumentItem(i, new string('x', 1800), "Backend", "Đoạn " + i, "context", false)).ToArray();
        var batches = WordRecognitionPolicy.Batches(items);
        Assert.True(batches.Count > 1);
        Assert.Equal(items.Select(i => i.Id), batches.SelectMany(b => b).Select(i => i.Id));
        Assert.All(batches, batch => Assert.True(batch.Count <= 20));
        using var duplicate = JsonDocument.Parse("{\"items\":[{\"id\":1,\"kind\":\"work\"},{\"id\":1,\"kind\":\"context\"}]}");
        Assert.Throws<InvalidDataException>(() => WordRecognitionPolicy.Validate(duplicate.RootElement, items.Take(2).ToArray()));
    }

    [Fact]
    public async Task Cancellation_and_no_work_never_return_a_misleading_zero_percent()
    {
        var document = new WordDocumentPreview(10,1,0,0,0,[new(1,"Giới thiệu.","Giới thiệu","Đoạn 1","context",false)],[]);
        var calls = 0;
        using var http = new HttpClient(new Reply(rows => { calls++; return new { items = rows.Select(r => new { id = r.GetProperty("id").GetInt32(), kind = "context" }) }; })) { BaseAddress = new("http://localhost:11434/") };
        using var cancel = new CancellationTokenSource(); cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(http).RecognizeWordAsync(document, cancel.Token));
        Assert.Equal(0, calls);
        await Assert.ThrowsAsync<InvalidDataException>(() => Client(http).RecognizeWordAsync(document, CancellationToken.None));
    }

    [Fact]
    public void Long_vietnamese_blocks_remain_readable_without_json_escape_inflation()
    {
        var item = new WordDocumentItem(1, new string('ấ', 2000), new string('ệ', 1200), "Đoạn 1", "context", false);
        Assert.Equal(item.Text, Assert.Single(Assert.Single(WordRecognitionPolicy.Batches([item]))).Text);
    }

    [Fact]
    public async Task Only_assigned_lecturer_can_send_file_to_automatic_recognition_endpoint()
    {
        var calls = 0;
        using var http = new HttpClient(new Reply(rows => { calls++; return new { items = rows.Select(r => new { id = r.GetProperty("id").GetInt32(), kind = "work" }) }; })) { BaseAddress = new("http://localhost:11434/") };
        using var app = new WeeklyReportsIntegrationTests.TestApp(services => {
            services.RemoveAll<AiGitProgressClient>(); services.AddSingleton(_ => Client(http));
        });
        await app.Seed();
        Guid runId;
        using (var scope = app.Services.CreateScope()) {
            var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var project = await db.Projects.SingleAsync();
            var run = new StudentProjects.Domain.Entities.GitProgressRun { ProjectId = project.Id, Status = "COMPLETED", EvidenceJson = """[{"title":"Xử lý dữ liệu","citations":[{"file":"backend/Code.cs","evidence":"+Work();"}]}]""" };
            db.GitProgressRuns.Add(run); await db.SaveChangesAsync(); runId = run.Id;
        }
        foreach (var login in new[] { "owner", "wrong" }) {
            using var client = await WeeklyReportsIntegrationTests.Login(app, login); using var body = Form();
            Assert.Equal(HttpStatusCode.Forbidden, (await client.PostAsync($"/api/v1/v11/progress/{runId}/word-identify", body)).StatusCode);
        }
        Assert.Equal(0, calls);
        using var assigned = await WeeklyReportsIntegrationTests.Login(app, "lecturer"); using var form = Form();
        var response = await assigned.PostAsync($"/api/v1/v11/progress/{runId}/word-identify", form);
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var value = (await response.Content.ReadFromJsonAsync<WordFunctionSelection>())!;
        Assert.Equal(75, value.ReadItems); Assert.NotEmpty(value.Functions); Assert.True(calls > 0);
    }

    private static MultipartFormDataContent Form() => new() { { new ByteArrayContent(File.ReadAllBytes(Fixture)), "file", "Bao-cao.docx" } };
    private sealed class Reply(Func<JsonElement[], object> callback) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var prompt = payload.RootElement.GetProperty("prompt").GetString()!;
            using var data = JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{", StringComparison.Ordinal) + 1)..]);
            if (data.RootElement.TryGetProperty("workItems", out var work)) {
                var groups = new { functions = new[] { new { id = 1, title = "Chức năng GitHub", sourceIds = work.EnumerateArray().Select(i => i.GetProperty("id").GetInt32()).ToArray() } } };
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { done = true, response = JsonSerializer.Serialize(groups) })) };
            }
            var rows = data.RootElement.GetProperty("documentItems").EnumerateArray().Select(x => x.Clone()).ToArray();
            var result = callback(rows);
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { done = true, response = JsonSerializer.Serialize(result) })) };
        }
    }
}
