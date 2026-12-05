using System.IO.Compression;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Xml;
using System.Xml.Linq;
using StudentProjects.Domain.Entities;

namespace StudentProjects.Api.Services;

public sealed record WordReportLine(int Id, string Text, string? Section = null, string? Location = null, string? Context = null);
public sealed record WordEvidence(int Id, string Title, string File, string Evidence,
    Guid? GitProgressRunId = null, string? BaseSha = null, string? HeadSha = null,
    string? FeatureDescription = null, string? ImplementationSteps = null);
public sealed record WordComparisonDetail(int Id, int SourceId, string SourceText, string Claim, string Status,
    IReadOnlyList<WordEvidence> Evidence, string Reason, string? Section = null, string? Location = null);
public sealed record WordEvidenceProcessing(int Read, int Eligible, int Selected, int SelectionRounds, bool ContextCompacted);
public sealed record WordComparisonRow(int Id, string Claim, string Status, IReadOnlyList<WordEvidence> Evidence,
    string? Section = null, string? Location = null, string? Reason = null, decimal? CoveragePercent = null,
    IReadOnlyList<WordComparisonDetail>? Details = null,
    IReadOnlyList<string>? SupportedAspects = null, IReadOnlyList<string>? MissingAspects = null,
    string? AssessmentMode = null)
{
    public WordEvidenceProcessing? EvidenceProcessing { get; init; }
}
public sealed record WordComparisonResult(decimal Score, int Full, int Partial, int Missing,
    IReadOnlyList<WordComparisonRow> Items, string? GitCoverageWarning = null);

public static partial class GitProgressWordComparison
{
    public const int MaxFileBytes = 10 * 1024 * 1024;

    public static IReadOnlyList<WordReportLine> ReadClaims(Stream input)
    {
        var document = ReadDocument(input);
        var claims = document.Items.Where(item => item.Suggested)
            .Select((item, index) => new WordReportLine(index + 1, item.Text, item.Section, item.Location)).ToArray();
        if (claims.Length == 0) throw new InvalidDataException("Chưa xác định được công việc. Hãy xem trước Word và chọn nội dung cần đối chiếu.");
        return ValidateWordClaims(claims, MaxSelectedClaims);
    }

    public static IReadOnlyList<WordEvidence> ReadEvidence(string evidenceJson, bool complete = false, GitProgressRun? source = null)
    {
        using var doc = JsonDocument.Parse(GitProgressDiagnostics.PublicEvidence(evidenceJson));
        var rows = new List<WordEvidence>();
        foreach (var item in doc.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("title", out var title) || title.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("citations", out var citations) || citations.ValueKind != JsonValueKind.Array)
                continue;
            // Review candidates are never achievement evidence for Word or Milestones.
            if (item.TryGetProperty("source", out var itemSource) && itemSource.ValueKind == JsonValueKind.String &&
                itemSource.GetString() == "verification-review" ||
                item.TryGetProperty("verification", out var verification) && verification.ValueKind == JsonValueKind.Object &&
                verification.TryGetProperty("level", out var level) && level.ValueKind == JsonValueKind.String && level.GetString() == "red")
                continue;
            var candidates = new List<(string File, string Line)>();
            foreach (var citation in citations.EnumerateArray())
            {
                if (citation.ValueKind != JsonValueKind.Object ||
                    !citation.TryGetProperty("file", out var file) || file.ValueKind != JsonValueKind.String ||
                    !citation.TryGetProperty("evidence", out var line) || line.ValueKind != JsonValueKind.String)
                    continue;
                var path = file.GetString()!;
                var code = line.GetString()!;
                if (GitProgressEvidencePolicy.SafePath(path) && GitProgressEvidencePolicy.IsAiSafeDiffLine(code))
                    candidates.Add((path, code));
            }
            var distinct = candidates.Distinct().ToArray();
            // Preserve both route mappings for grouped work and represent each cited file.
            var representative = distinct.Where(x => x.Line.Contains(".Map", StringComparison.Ordinal))
                .Concat(distinct.GroupBy(x => x.File, StringComparer.OrdinalIgnoreCase).Select(file => file.First()))
                .Concat(distinct.Where(x => x.Line.Contains("@submit", StringComparison.Ordinal) ||
                    x.Line.Contains("@click", StringComparison.Ordinal) ||
                    x.Line.Contains("await githubApi.", StringComparison.Ordinal)))
                .Concat(distinct.Where(x => x.Line.Contains("await ", StringComparison.Ordinal)))
                .Concat(distinct).Distinct().Take(complete ? int.MaxValue : 10);
            foreach (var (path, line) in representative)
                rows.Add(new WordEvidence(rows.Count + 1, title.GetString()!, path, line,
                    source?.Id, source?.BaseSha, source?.HeadSha,
                    complete && item.TryGetProperty("description", out var description) ? description.GetString() : null,
                    complete && item.TryGetProperty("steps", out var steps) && steps.ValueKind == JsonValueKind.Array
                        ? string.Join("\n", steps.EnumerateArray().Where(s => s.ValueKind == JsonValueKind.Object && s.TryGetProperty("detail", out _))
                            .Select(s => s.GetProperty("detail").GetString())) : null));
        }
        if (!complete && rows.Sum(row => row.Title.Length + row.File.Length + row.Evidence.Length) > 16_000)
            throw new InvalidDataException("Báo cáo có nhiều bằng chứng. Hãy đối chiếu với một khoảng commit nhỏ hơn.");
        return rows;
    }

    public static IReadOnlyList<WordComparisonRow> ValidateBatch(JsonElement answer,
        IReadOnlyList<WordReportLine> claims, IReadOnlyList<WordEvidence> evidence, int maxEvidence = 4)
    {
        if (answer.ValueKind != JsonValueKind.Object || !answer.TryGetProperty("items", out var items) ||
            items.ValueKind != JsonValueKind.Array || items.GetArrayLength() != claims.Count)
            throw new InvalidDataException("Ollama chưa trả đủ kết quả để tính tỷ lệ.");
        var byId = claims.ToDictionary(x => x.Id);
        var citations = evidence.ToDictionary(x => x.Id);
        var seen = new HashSet<int>();
        var result = new List<WordComparisonRow>();
        foreach (var item in items.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object || !item.TryGetProperty("id", out var id) ||
                id.ValueKind != JsonValueKind.Number || !id.TryGetInt32(out var key) ||
                !byId.TryGetValue(key, out var claim) || !seen.Add(key) ||
                !item.TryGetProperty("status", out var statusValue) || statusValue.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("evidenceIds", out var ids) || ids.ValueKind != JsonValueKind.Array ||
                ids.GetArrayLength() > maxEvidence)
                throw new InvalidDataException("Kết quả đối chiếu từ Ollama sai cấu trúc.");
            var status = statusValue.GetString()!;
            if (status is not ("full" or "partial" or "missing"))
                throw new InvalidDataException("Ollama trả mức đối chiếu không hợp lệ.");
            var selected = new List<WordEvidence>();
            foreach (var reference in ids.EnumerateArray())
            {
                if (reference.ValueKind != JsonValueKind.Number || !reference.TryGetInt32(out var citationId) ||
                    !citations.TryGetValue(citationId, out var citation))
                    throw new InvalidDataException("Ollama dẫn bằng chứng ngoài báo cáo Git. Vui lòng thử lại.");
                if (!selected.Contains(citation)) selected.Add(citation);
            }
            if (status != "missing" && selected.Count == 0)
                throw new InvalidDataException("Ollama chưa dẫn bằng chứng cho một công việc. Vui lòng thử lại.");
            if (status == "full" && RuntimeClaim().IsMatch(claim.Text)) status = "partial";
            result.Add(new WordComparisonRow(key, claim.Text, status, status == "missing" ? [] : selected, claim.Section, claim.Location));
        }
        return result.OrderBy(x => x.Id).ToArray();
    }

    public static WordComparisonResult Score(IReadOnlyList<WordComparisonRow> items)
    {
        var full = items.Count(row => row.Status == "full");
        var partial = items.Count(row => row.Status == "partial");
        return new WordComparisonResult(items.Count == 0 ? 0 : Math.Round((full + partial * 0.5m) * 100 / items.Count, 1),
            full, partial, items.Count - full - partial, items);
    }

    [GeneratedRegex(@"(?i)\b(?:pass(?:ed)?|chạy\s+(?:đạt|đúng|thành công)|hoạt động\s+(?:đúng|ổn định|chính xác)|kiểm thử\s+(?:đạt|thành công)|triển khai\s+thành công|đã deploy|đã đưa lên production)\b")]
    private static partial Regex RuntimeClaim();
}
