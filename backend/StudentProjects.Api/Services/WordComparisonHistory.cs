using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace StudentProjects.Api.Services;

public sealed class WordComparisonHistory
{
    public Guid Id { get; set; }
    public Guid ProjectId { get; set; }
    public Guid? WeeklyReportId { get; set; }
    public Guid GitProgressRunId { get; set; }
    public Guid ActorUserId { get; set; }
    public string ActorName { get; set; } = "";
    public string FileName { get; set; } = "";
    public string Title { get; set; } = "";
    public string FileHash { get; set; } = "";
    public string BaseSha { get; set; } = "";
    public string HeadSha { get; set; } = "";
    public string ModelName { get; set; } = "";
    public string RuleVersion { get; set; } = "";
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset CompletedAt { get; set; }
    public decimal Score { get; set; }
    public int Full { get; set; }
    public int Partial { get; set; }
    public int Missing { get; set; }
    public string SelectionJson { get; set; } = "";
    public string ResultJson { get; set; } = "";
    public static void Map(ModelBuilder model)
    {
        model.Entity<WordComparisonHistory>(e => {
            e.ToTable("WordComparisonHistories"); e.HasKey(x => x.Id);
            e.Property(x => x.ActorName).HasMaxLength(200);
            e.Property(x => x.FileName).HasMaxLength(180);
            e.Property(x => x.Title).HasMaxLength(200).HasDefaultValue("");
            e.Property(x => x.FileHash).HasMaxLength(64);
            e.Property(x => x.BaseSha).HasMaxLength(64); e.Property(x => x.HeadSha).HasMaxLength(64);
            e.Property(x => x.ModelName).HasMaxLength(200); e.Property(x => x.RuleVersion).HasMaxLength(100);
            e.Property(x => x.Score).HasPrecision(5, 2);
            e.HasIndex(x => new { x.ProjectId, x.CompletedAt });
            e.HasIndex(x => new { x.WeeklyReportId, x.CompletedAt });
        });
    }
}

// A save accepts only server-issued, purpose-separated receipts. Scores sent by
// the browser are never authoritative. Completed snapshots are immutable.
public sealed record WordSelectionTicket(Guid Id, Guid ProjectId, Guid RunId, Guid ActorId, Guid? WeeklyReportId,
    string FileName, string FileHash, string EvidenceHash, string BaseSha, string HeadSha, string Model,
    string Rule, DateTimeOffset CreatedAt, DateTimeOffset ExpiresAt, WordFunctionSelection Selection);
public sealed record WordResultReceipt(Guid ComparisonId, Guid RunId, Guid ActorId, string FileHash,
    string Rule, DateTimeOffset ExpiresAt, WordComparisonRow Row);

public static class WordComparisonProofs
{
    public const string Rule = "word-whole-function-above80-v2";
    public static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    public static string Hash(byte[] bytes) => Convert.ToHexString(SHA256.HashData(bytes)).ToLowerInvariant();
    public static string Hash(string value) => Hash(Encoding.UTF8.GetBytes(value));
    private static byte[] Key(IConfiguration config) => Encoding.UTF8.GetBytes(config["Jwt:Key"] is { Length: >= 32 } key
        ? key : throw new InvalidOperationException("JWT key is not configured for comparison receipts."));
    public static string Sign<T>(T value, string purpose, IConfiguration config)
    {
        var body = WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(value, Json));
        var mac = HMACSHA256.HashData(Key(config), Encoding.ASCII.GetBytes("StudentProjects.WordComparison.v1/" + purpose + "/" + body));
        var token = body + "." + WebEncoders.Base64UrlEncode(mac);
        if (token.Length > 12 * 1024 * 1024) throw new InvalidDataException("Kết quả vượt giới hạn lưu; hãy chia báo cáo thành các phần.");
        return token;
    }
    public static T Read<T>(string? token, string purpose, IConfiguration config) where T : class
    {
        try {
            if (string.IsNullOrEmpty(token) || token.Length > 12 * 1024 * 1024) throw Invalid();
            var parts = token.Split('.'); if (parts.Length != 2) throw Invalid();
            var received = WebEncoders.Base64UrlDecode(parts[1]);
            var expected = HMACSHA256.HashData(Key(config), Encoding.ASCII.GetBytes("StudentProjects.WordComparison.v1/" + purpose + "/" + parts[0]));
            if (received.Length != expected.Length || !CryptographicOperations.FixedTimeEquals(received, expected)) throw Invalid();
            return JsonSerializer.Deserialize<T>(WebEncoders.Base64UrlDecode(parts[0]), Json) ?? throw Invalid();
        }
        catch (Exception e) when (e is FormatException or JsonException or ArgumentException) { throw Invalid(); }
    }
    public static void Check(WordSelectionTicket ticket, Guid runId, Guid actor)
    {
        if (ticket.Id == Guid.Empty || ticket.RunId != runId || ticket.ActorId != actor || ticket.Rule != Rule ||
            ticket.ExpiresAt < DateTimeOffset.UtcNow || ticket.Selection.Functions.Count == 0) throw Invalid();
    }
    public static WordComparisonResult Complete(WordSelectionTicket ticket, IReadOnlyList<string>? receipts, IConfiguration config)
    {
        if (receipts is null || receipts.Count != ticket.Selection.Functions.Count) throw Invalid();
        var expected = ticket.Selection.Functions.ToDictionary(f => f.Id); var rows = new List<WordComparisonRow>();
        var seen = new HashSet<int>();
        foreach (var token in receipts) {
            var proof = Read<WordResultReceipt>(token, "function", config);
            if (proof.ComparisonId != ticket.Id || proof.RunId != ticket.RunId || proof.ActorId != ticket.ActorId ||
                proof.FileHash != ticket.FileHash || proof.Rule != ticket.Rule || proof.ExpiresAt < DateTimeOffset.UtcNow ||
                !expected.TryGetValue(proof.Row.Id, out var function) || proof.Row.Claim != function.Title || !seen.Add(proof.Row.Id)) throw Invalid();
            rows.Add(proof.Row);
        }
        return GitProgressWordComparison.Score(rows.OrderBy(r => r.Id).ToArray());
    }
    public static InvalidDataException Invalid() => new("Lượt đối chiếu hết hạn, thiếu kết quả hoặc dữ liệu đã thay đổi. Hãy đối chiếu lại; chưa lưu tỷ lệ mới.");
}
