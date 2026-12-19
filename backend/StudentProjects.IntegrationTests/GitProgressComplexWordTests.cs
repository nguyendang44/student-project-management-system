using System.IO.Compression;
using System.Net;
using System.Text.Json;
using System.Xml;
using System.Xml.Linq;
using Microsoft.Extensions.Configuration;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GitProgressComplexWordTests
{
    private const string Ns = "http://schemas.openxmlformats.org/wordprocessingml/2006/main";
    private static string P(string text, string? style = null) => $"<w:p>{(style is null ? "" : $"<w:pPr><w:pStyle w:val=\"{style}\"/></w:pPr>")}<w:r><w:t>{System.Security.SecurityElement.Escape(text)}</w:t></w:r></w:p>";
    private static MemoryStream Doc(string body, string? styles = null, string ns = Ns)
    {
        var input = new MemoryStream();
        using (var zip = new ZipArchive(input, ZipArchiveMode.Create, true))
        {
            using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
                writer.Write($"<w:document xmlns:w=\"{ns}\"><w:body>{body}</w:body></w:document>");
            if (styles is not null) using (var writer = new StreamWriter(zip.CreateEntry("word/styles.xml").Open()))
                writer.Write($"<w:styles xmlns:w=\"{ns}\">{styles}</w:styles>");
        }
        input.Position = 0; return input;
    }
    private static void Reject(Action action)
    {
        var failed = false;
        try { action(); } catch (InvalidDataException) { failed = true; }
        Assert.True(failed);
    }

    [Fact]
    public void Nested_work_sections_lists_and_content_controls_keep_all_75_items()
    {
        var body = P("Giới thiệu", "Heading1") + P("Xây dựng ý tưởng của hệ thống.") +
            P("Công việc đã thực hiện", "Heading1") + P("1.1. Backend", "Heading2") +
            "<w:sdt><w:sdtContent>" + string.Join("", Enumerable.Range(1, 75).Select(i => P($"{i}. Thêm xử lý chức năng số {i}"))) + "</w:sdtContent></w:sdt>" +
            P("Kế hoạch", "Heading1") + P("Thêm chức năng thống kê tuần sau.");
        using var stream = Doc(body);
        var doc = GitProgressWordComparison.ReadDocument(stream);
        Assert.Equal(75, doc.Items.Count(i => i.Suggested));
        Assert.DoesNotContain(doc.Items.Where(i => i.Suggested), i => i.Text.Contains("ý tưởng") || i.Text.Contains("tuần sau"));
        Assert.All(doc.Items.Where(i => i.Suggested), i => Assert.Contains("Backend", i.Section));
        Assert.Contains(doc.Items, i => i.Text.StartsWith("75.") && i.Suggested);
    }

    [Fact]
    public void Tables_keep_column_labels_multiple_paragraphs_and_nested_rows()
    {
        using var stream = Doc(P("Công việc đã thực hiện", "Heading1") + """
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>STT</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Công việc</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Kết quả</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>1</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Liên kết GitHub</w:t></w:r></w:p><w:p><w:hyperlink><w:r><w:t>Ghi liên kết vào đồ án.</w:t></w:r></w:hyperlink></w:p></w:tc>
            <w:tc><w:p><w:r><w:t>Đã bổ sung API.</w:t></w:r></w:p><w:tbl><w:tr><w:tc><w:p><w:r><w:t>Backend kiểm tra URL hợp lệ.</w:t></w:r></w:p></w:tc></w:tr></w:tbl></w:tc></w:tr></w:tbl>
            """);
        var doc = GitProgressWordComparison.ReadDocument(stream);
        Assert.Equal(2, doc.Tables);
        Assert.Equal(2, doc.Items.Count);
        Assert.Contains("Công việc: Liên kết GitHub", doc.Items[0].Text);
        Assert.Contains("Ghi liên kết vào đồ án.", doc.Items[0].Text);
        Assert.DoesNotContain("STT:", doc.Items[0].Text);
        Assert.DoesNotContain("Backend kiểm tra", doc.Items[0].Text);
        Assert.Contains("Bảng 1 · dòng 2", doc.Items[0].Location);
        Assert.Contains("Bảng 2", doc.Items[1].Location);
    }

    [Fact]
    public void Planned_table_rows_are_not_selected_by_default()
    {
        using var stream = Doc(P("Công việc đã thực hiện", "Heading1") + """
            <w:tbl><w:tr><w:tc><w:p><w:r><w:t>Công việc</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Trạng thái</w:t></w:r></w:p></w:tc></w:tr>
            <w:tr><w:tc><w:p><w:r><w:t>Xuất PDF</w:t></w:r></w:p></w:tc><w:tc><w:p><w:r><w:t>Dự kiến</w:t></w:r></w:p></w:tc></w:tr></w:tbl>
            """);
        var item = Assert.Single(GitProgressWordComparison.ReadDocument(stream).Items);
        Assert.Equal("plan", item.Kind); Assert.False(item.Suggested);
    }

    [Fact]
    public void Custom_heading_styles_inherit_outline_levels_and_keep_work_scope()
    {
        var styles = "<w:style w:styleId=\"Custom\"><w:basedOn w:val=\"Base\"/></w:style><w:style w:styleId=\"Base\"><w:pPr><w:outlineLvl w:val=\"1\"/></w:pPr></w:style>";
        using var stream = Doc(P("Kết quả thực hiện", "Heading1") + P("GitHub", "Custom") + P("Thêm chức năng liên kết repository.") + P("Kế hoạch", "Heading1") + P("Sẽ bổ sung xuất Word."), styles);
        var doc = GitProgressWordComparison.ReadDocument(stream);
        Assert.Contains(doc.Items, i => i.Suggested && i.Section.EndsWith("GitHub"));
        Assert.DoesNotContain(doc.Items.Where(i => i.Suggested), i => i.Text.Contains("Sẽ bổ sung"));
    }

    [Fact]
    public void Long_paragraphs_are_split_without_silently_losing_text()
    {
        var text = string.Join(" ", Enumerable.Repeat("Bổ sung xử lý dữ liệu và giao diện của chức năng.", 120));
        using var stream = Doc(P("Công việc đã thực hiện", "Heading1") + P(text));
        var doc = GitProgressWordComparison.ReadDocument(stream);
        Assert.True(doc.Items.Count > 1); Assert.Equal(1, doc.SplitBlocks);
        Assert.All(doc.Items, item => Assert.True(item.Text.Length <= GitProgressWordComparison.MaxClaimCharacters));
        Assert.Equal(text, string.Join(" ", doc.Items.Select(i => i.Text)));
        Assert.All(doc.Items, i => Assert.Contains("phần", i.Location));
    }

    [Fact]
    public void Deleted_text_textboxes_and_images_do_not_become_claims()
    {
        using var stream = Doc(P("Công việc đã thực hiện", "Heading1") + """
            <w:p><w:r><w:t>Thêm kiểm tra dữ liệu.</w:t><w:tab/><w:t>Ghi lỗi.</w:t></w:r><w:del><w:r><w:t>Đã chạy thành công.</w:t></w:r></w:del>
              <w:r><w:drawing><w:t>Nội dung trong ảnh không được suy ra.</w:t></w:drawing></w:r></w:p>
            """);
        var doc = GitProgressWordComparison.ReadDocument(stream);
        var item = Assert.Single(doc.Items);
        Assert.Contains("Ghi lỗi.", item.Text); Assert.DoesNotContain("thành công", item.Text); Assert.DoesNotContain("trong ảnh", item.Text);
        Assert.Equal(1, doc.Images); Assert.Contains(doc.Warnings, w => w.Contains("Track Changes"));
    }

    [Fact]
    public void Strict_ooxml_and_duplicate_paragraphs_remain_readable()
    {
        using var stream = Doc(P("Công việc đã thực hiện", "Heading1") + P("Thêm hàm kiểm tra URL.") + P("Thêm hàm kiểm tra URL."), ns: "http://purl.oclc.org/ooxml/wordprocessingml/main");
        var doc = GitProgressWordComparison.ReadDocument(stream);
        Assert.Single(doc.Items); Assert.Contains(doc.Warnings, w => w.Contains("trùng nội dung"));
    }

    [Fact]
    public void Preview_can_exceed_selection_limit_but_comparison_cannot()
    {
        using var stream = Doc(P("Công việc đã thực hiện", "Heading1") + string.Join("", Enumerable.Range(1, 205).Select(i => P($"Thêm chức năng {i}."))));
        var doc = GitProgressWordComparison.ReadDocument(stream); Assert.Equal(205, doc.Items.Count);
        Reject(() => GitProgressWordComparison.ValidateWordClaims(doc.Items.Select(i => new WordReportLine(i.Id, i.Text)).ToArray(), 200));
    }

    [Fact]
    public void Invalid_claim_batches_and_document_limits_are_rejected()
    {
        Reject(() => GitProgressWordComparison.ValidateWordClaims(null));
        Reject(() => GitProgressWordComparison.ValidateWordClaims([null!]));
        Reject(() => GitProgressWordComparison.ValidateWordClaims([new(1, "A"), new(1, "B")]));
        Reject(() => GitProgressWordComparison.ValidateWordClaims([new(1, " ")]));
        Reject(() => GitProgressWordComparison.ValidateWordClaims([new(1, new string('a', 2001))]));
        using var stream = Doc(P(new string('x', 400001))); Reject(() => GitProgressWordComparison.ReadDocument(stream));
        using var imageOnly = Doc("<w:p><w:r><w:drawing/></w:r></w:p>"); Reject(() => GitProgressWordComparison.ReadDocument(imageOnly));
    }

    [Fact]
    public void Dtd_is_not_resolved()
    {
        using var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, true))
        using (var writer = new StreamWriter(zip.CreateEntry("word/document.xml").Open()))
            writer.Write($"<!DOCTYPE x [<!ENTITY x SYSTEM 'file:///etc/passwd'>]><w:document xmlns:w=\"{Ns}\"><w:body><w:p><w:r><w:t>&x;</w:t></w:r></w:p></w:body></w:document>");
        stream.Position = 0; var rejected = false;
        try { GitProgressWordComparison.ReadDocument(stream); } catch (XmlException) { rejected = true; }
        Assert.True(rejected);
    }

    [Fact]
    public async Task Word_reads_the_complete_corpus_and_rechecks_actions_across_chunks()
    {
        var evidence = Enumerable.Range(1, 80).Select(i => new WordEvidence(i, "Xem commit và nhánh: " + new string('a', 100),
            "backend/StudentProjects.Api/Services/" + new string('p', 70) + ".cs",
            i == 1 ? "+var commits = await github.GetCommitsAsync(owner, repo, ct);" : i == 80 ? "+var branches = await github.GetBranchesAsync(owner, repo, ct);" : "+var value = ComputeValue(" + i + ");")).ToArray();
        var seen = new HashSet<int>(); var calls = 0;
        using var http = new HttpClient(new DynamicReply((claims, lines) => {
            calls++; foreach (var line in lines) seen.Add(line.GetProperty("Id").GetInt32());
            var ids = lines.Where(l => l.GetProperty("Evidence").GetString()!.Contains("github.")).Select(l => l.GetProperty("Id").GetInt32()).ToArray();
            return new { items = claims.Select(c => new { id = c.GetProperty("Id").GetInt32(), status = ids.Length == 2 ? "full" : ids.Length == 1 ? "partial" : "missing", evidenceIds = ids }).ToArray() };
        })) { BaseAddress = new Uri("http://localhost:11434/") };
        var result = await new AiGitProgressClient(http, new ConfigurationBuilder().Build()).CompareWordAsync(
            [new(1, "Bổ sung chức năng xem commit và nhánh của repository.", "GitHub", "Bảng 1 · dòng 2")], evidence, CancellationToken.None);
        Assert.Equal(80, seen.Count); Assert.True(calls > 2); Assert.Equal(100m, result.Score);
        Assert.Equal("Bảng 1 · dòng 2", Assert.Single(result.Items).Location);
    }

    [Fact]
    public async Task Word_does_not_treat_repository_code_as_login_and_never_proves_test_execution()
    {
        using var http = new HttpClient(new DynamicReply((claims, lines) => new { items = claims.Select(c => new {
            id = c.GetProperty("Id").GetInt32(), status = "full", evidenceIds = lines.Select(e => e.GetProperty("Id").GetInt32()).ToArray() }).ToArray() }))
            { BaseAddress = new Uri("http://localhost:11434/") };
        var client = new AiGitProgressClient(http, new ConfigurationBuilder().Build());
        var wrong = await client.CompareWordAsync([new(1, "Thêm chức năng đăng nhập.")],
            [new(1, "Repository", "backend/GitHub.cs", "+db.Repositories.Add(link);")], CancellationToken.None);
        Assert.Equal("missing", Assert.Single(wrong.Items).Status);
        var execution = await client.CompareWordAsync([new(1, "Thêm ca kiểm thử và đã chạy đạt.")],
            [new(1, "Kiểm thử", "backend/IntegrationTests/GitHubTests.cs", "+public async Task Student_can_link()")], CancellationToken.None);
        Assert.Equal("partial", Assert.Single(execution.Items).Status);
    }

    [Fact]
    public void Action_paragraph_with_heading_style_is_preserved_as_work_not_section_path()
    {
        using var word=Doc(P("Công việc đã thực hiện","Heading1")+P("Gỡ liên kết GitHub","Heading2")+
            P("2. Frontend gọi githubApi.unlink(id), gửi DELETE","Heading3")+P("Hệ thống lưu thay đổi."));
        var doc=GitProgressWordComparison.ReadDocument(word);
        Assert.Contains(doc.Items,i=>i.Text.Contains("githubApi.unlink"));
        Assert.DoesNotContain(doc.Items,i=>i.Section.Contains("githubApi.unlink"));
        Assert.DoesNotContain(doc.Warnings,w=>w.Contains("Hãy chọn và sửa"));
    }

    private sealed class DynamicReply(Func<JsonElement.ArrayEnumerator, JsonElement.ArrayEnumerator, object> reply) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var payload = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            var prompt = payload.RootElement.GetProperty("prompt").GetString()!;
            using var data = JsonDocument.Parse(prompt[(prompt.LastIndexOf("\n{", StringComparison.Ordinal) + 1)..]);
            var answer = reply(data.RootElement.GetProperty("claims").EnumerateArray(), data.RootElement.GetProperty("evidence").EnumerateArray());
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new { done = true, response = JsonSerializer.Serialize(answer) })) };
        }
    }
}
