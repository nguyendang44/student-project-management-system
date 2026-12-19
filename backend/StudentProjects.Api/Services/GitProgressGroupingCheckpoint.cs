using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StudentProjects.Api.Services;

public sealed record ProgressGroupingProgress(string Stage, int LocalCompleted, int LocalTotal,
    int MergeCompleted = 0, int MergeTotal = 0, string? FailureReason = null, string? FailureDetail = null);
public sealed class ProgressGroupingAssignmentException(string reason) : Exception(reason)
{
    public string Reason { get; } = reason;
}
public sealed record ProgressFeatureBundleGroup(string Name, string Summary, IReadOnlyList<string> FeatureIds);
// Stores screened groups, bounded/sanitized review entries and validated ID
// assignments only. No raw replies, prompts or complete patches are stored.
public sealed record ProgressGroupingCheckpoint(string Fingerprint,
    IReadOnlyDictionary<string, ProgressAiFeatureReportResult> Local,
    IReadOnlyDictionary<string, IReadOnlyList<ProgressFeatureBundleGroup>> Merges,
    ProgressGroupingProgress Progress);

public static class GitProgressGroupingCheckpoint
{
    public const string Source = "__git-progress-grouping-checkpoint-v1";
    public const string Version = "bounded-feature-bundles-v2";
    // The local input and persisted validated mappings did not change. Keep
    // their v1 identity so upgrading the merge protocol can reuse old work.
    private const string CacheVersion = "bounded-feature-bundles-v1";
    public static string Hash<T>(T input) => Convert.ToHexString(SHA256.HashData(
        Encoding.UTF8.GetBytes(CacheVersion + JsonSerializer.Serialize(input))));

    public static ProgressGroupingCheckpoint? Read(string? persisted)
    {
        try {
            using var json = JsonDocument.Parse(persisted ?? "[]");
            if (json.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var row in json.RootElement.EnumerateArray())
                if (row.ValueKind == JsonValueKind.Object && row.TryGetProperty("source", out var source) &&
                    source.ValueKind == JsonValueKind.String && source.GetString() == Source &&
                    row.TryGetProperty("checkpoint", out var checkpoint)) {
                    var saved = checkpoint.Deserialize<ProgressGroupingCheckpoint>();
                    return saved is { Local: not null, Merges: not null, Progress: not null } ? saved : null;
                }
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException or NotSupportedException) { }
        return null;
    }
}
