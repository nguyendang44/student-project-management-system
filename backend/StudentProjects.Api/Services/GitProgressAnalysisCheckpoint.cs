using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace StudentProjects.Api.Services;

// Only validated observations are saved. Prompts, raw responses and raw patches
// are never written to the checkpoint. Fingerprints bind progress to this input.
public sealed record ProgressCompletedBatch(int Index, int RawItems, int Candidates,
    IReadOnlyList<ProgressEvidence> Verified, GitProgressMeaningPolicy.RejectionDiagnostics Diagnostics);
public sealed record ProgressAnalysisCheckpoint(string Fingerprint, IReadOnlyList<ProgressCompletedBatch> Completed);

public static class GitProgressAnalysisCheckpoint
{
    public const string Source = "__git-progress-checkpoint-v1";

    public static string Fingerprint(string version, GitProgressDiffBatcher.Plan plan)
    {
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        void Add(string value) => hash.AppendData(Encoding.UTF8.GetBytes(value + "\n"));
        Add(version);
        foreach (var batch in plan.Batches) { Add(batch.File.Path); Add(batch.PromptData); }
        return Convert.ToHexString(hash.GetHashAndReset());
    }

    public static ProgressAnalysisCheckpoint? Read(string? json)
    {
        try
        {
            using var doc = JsonDocument.Parse(json ?? "[]");
            if (doc.RootElement.ValueKind != JsonValueKind.Array) return null;
            foreach (var row in doc.RootElement.EnumerateArray())
                if (row.TryGetProperty("source", out var source) && source.GetString() == Source &&
                    row.TryGetProperty("checkpoint", out var checkpoint))
                    return checkpoint.Deserialize<ProgressAnalysisCheckpoint>();
        }
        catch (Exception e) when (e is JsonException or InvalidOperationException) { }
        return null;
    }
}
