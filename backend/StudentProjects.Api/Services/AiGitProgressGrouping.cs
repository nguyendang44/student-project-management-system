using System.Text.Encodings.Web;
using System.Text.Json;

namespace StudentProjects.Api.Services;

public sealed partial class AiGitProgressClient
{
    private static readonly JsonSerializerOptions GroupingJson = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static bool GroupingFailure(Exception e) => e is ProgressGroupingAssignmentException or HttpRequestException or OperationCanceledException or
        JsonException or AnalysisInputException or InvalidOperationException or KeyNotFoundException or InvalidDataException;

    public static IReadOnlyList<IReadOnlyList<ProgressEvidenceReference>> FeatureBatches(IReadOnlyList<ProgressEvidenceReference> evidence)
    {
        var result = new List<IReadOnlyList<ProgressEvidenceReference>>();
        var batch = new List<ProgressEvidenceReference>(); var size = 2;
        foreach (var line in evidence) {
            var cost = JsonSerializer.Serialize(new { evidenceId = line.Id, file = line.File,
                addedCode = line.Evidence, observation = line.ValidatedDescription }, GroupingJson).Length + 1;
            if (batch.Count > 0 && (batch.Count >= 55 || size + cost > 12_000)) {
                result.Add(batch.ToArray()); batch.Clear(); size = 2;
            }
            batch.Add(line); size += cost;
        }
        if (batch.Count > 0) result.Add(batch.ToArray());
        return result;
    }

    private async Task<ProgressAiFeatureReportResult> GroupFeaturesIncrementallyAsync(
        IReadOnlyList<ProgressEvidenceReference> evidence, RepositoryCodeContext? context, CancellationToken ct,
        ProgressGroupingCheckpoint? checkpoint, Func<ProgressGroupingCheckpoint, Task>? onCheckpoint, IReadOnlyList<ProgressFile>? sourceFiles)
    {
        if (evidence.Count == 0) return new([], 0, 0, 0, "empty");
        var fingerprint = GitProgressGroupingCheckpoint.Hash(new { Model, evidence, context });
        var valid = checkpoint?.Fingerprint == fingerprint;
        var local = valid ? checkpoint!.Local.ToDictionary(x => x.Key, x => x.Value) : new Dictionary<string, ProgressAiFeatureReportResult>();
        var merges = valid ? checkpoint!.Merges.ToDictionary(x => x.Key, x => x.Value) : new Dictionary<string, IReadOnlyList<ProgressFeatureBundleGroup>>();
        var batches = FeatureBatches(evidence);
        var reports = new List<ProgressAiFeatureReportResult>();
        var localDone = 0; var failure = (string?)null; var failureDetail = (string?)null; var localFailure = (string?)null;
        var progress = new ProgressGroupingProgress("recognizing", 0, batches.Count);
        ProgressGroupingCheckpoint Snapshot() => new(fingerprint,
            new Dictionary<string, ProgressAiFeatureReportResult>(local),
            new Dictionary<string, IReadOnlyList<ProgressFeatureBundleGroup>>(merges), progress);
        async Task Save() { if (onCheckpoint is not null) await onCheckpoint(Snapshot()); }
        await Save();
        foreach (var batch in batches) {
            ct.ThrowIfCancellationRequested();
            var key = GitProgressGroupingCheckpoint.Hash(batch);
            ProgressAiFeatureReportResult? report = null;
            if (local.TryGetValue(key, out var cached) && CachedGroupsMatch(cached, batch)) report = cached;
            // One bounded repair attempt. A bad cluster never erases completed siblings.
            for (var retry = 0; report is null && retry < 2; retry++) {
                try { report = await AnalyzeFeatureReportBatchAsync(batch, context, ct); }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception e) when (GroupingFailure(e)) { failure = e is JsonException or InvalidDataException ? "invalid-response" : "local-batch-failed"; }
            }
            if (report is not null) {
                // Screen has checked both source citations and the feature claims.
                // Review entries have already passed the bounded safe-text
                // filter and remain separate from accepted source evidence.
                report = report with { Checkpoint = null, Grouping = null };
                local[key] = report; reports.Add(report); localDone++;
            }
            else localFailure = failure ?? "local-batch-failed";
            progress = new("recognizing", localDone, batches.Count, FailureReason: localFailure);
            await Save();
        }
        var flowHints = GitProgressFlowHints.Build(sourceFiles ?? []);
        var rawPreliminary = GitProgressFeatureReport.Merge(reports.SelectMany(r => r.Items).ToArray());
        var collapsed = GitProgressFeatureReport.CollapseTechnicalFragments(rawPreliminary, flowHints);
        var preliminary = collapsed.Business;
        var items = preliminary;
        var mergeDone = 0;
        var mergeTotal = Math.Max(0, preliminary.Count - 1);
        if (localDone == batches.Count) {
            failure = null;
            progress = new("merging", localDone, batches.Count, 0, mergeTotal);
            await Save();
            var pool = new List<ProgressAiFeature>();
            if (preliminary.Count > 0) pool.Add(preliminary[0]);
            for (var i = 1; i < preliminary.Count; i++) {
                ct.ThrowIfCancellationRequested();
                var candidate = preliminary[i]; var offset = 0; var stopped = false;
                while (offset < pool.Count) {
                    ct.ThrowIfCancellationRequested();
                    // Compare each incoming objective with every earlier objective,
                    // using at most six earlier bundles per small prompt.
                    var existing = pool.Skip(offset).Take(6).ToArray();
                    var input = existing.Append(candidate).ToArray();
                    var key = GitProgressGroupingCheckpoint.Hash(input);
                    IReadOnlyList<ProgressAiFeature>? combined = null;
                    if (merges.TryGetValue(key, out var saved)) combined = GitProgressFeatureReport.ConsolidateBundles(input, saved);
                    for (var retry = 0; combined is null && retry < 2; retry++) {
                        try {
                            var mapping = await ConsolidateBundlesAsync(input, flowHints, retry > 0, ct);
                            combined = GitProgressFeatureReport.ConsolidateBundles(input, mapping, out var rejection);
                            if (combined is not null) merges[key] = mapping;
                            else { failure = "invalid-assignment"; failureDetail = rejection; }
                        }
                        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                        catch (Exception e) when (GroupingFailure(e)) {
                            failure = e is ProgressGroupingAssignmentException ? "invalid-assignment" : e is JsonException or InvalidDataException ? "invalid-response" : "merge-request-failed";
                            failureDetail = e is ProgressGroupingAssignmentException assignment ? assignment.Reason : null;
                        }
                    }
                    if (combined is null) { stopped = true; break; }
                    // A merge may include only the incoming candidate and one or
                    // more prior bundles. Other prior objectives stay unchanged.
                    var incomingId = $"F{input.Length}";
                    var mappingUsed = merges[key];
                    var incomingIndex = mappingUsed.Select((g, n) => (g, n)).Single(x => x.g.FeatureIds.Contains(incomingId)).n;
                    candidate = combined[incomingIndex];
                    var previous = combined.Where((_, n) => n != incomingIndex).ToArray();
                    pool.RemoveRange(offset, existing.Length); pool.InsertRange(offset, previous);
                    offset += previous.Length;
                    failure = null; failureDetail = null;
                    progress = new("merging", localDone, batches.Count, mergeDone, mergeTotal);
                    await Save();
                }
                if (stopped) {
                    items = pool.Append(candidate).Concat(preliminary.Skip(i + 1)).ToArray();
                    break;
                }
                pool.Add(candidate); mergeDone++;
                items = pool.ToArray();
                progress = new("merging", localDone, batches.Count, mergeDone, mergeTotal);
                await Save();
            }
        }
        var complete = localDone == batches.Count && mergeDone == mergeTotal;
        progress = new(complete ? "complete" : "incomplete", localDone, batches.Count, mergeDone, mergeTotal, complete ? null : failure, complete ? null : failureDetail);
        await Save();
        var status = !complete ? "grouping-incomplete" : items.Count > 0 || collapsed.Support.Count > 0 ? "accepted" : reports.All(r => r.Status == "empty") ? "empty" : "filtered";
        return new(items.Where(f => f.Verification?.Level != "red").Concat(collapsed.Support).ToArray(), reports.Sum(r => r.RawItems), reports.Sum(r => r.ParsedItems), reports.Sum(r => r.RejectedEvidence), status)
        { Grouping = progress, Checkpoint = Snapshot(), NeedsReview = reports.SelectMany(r => r.NeedsReview)
            .Concat(items.Where(f => f.Verification?.Level == "red")).DistinctBy(f => (f.Name, f.Summary)).ToArray() };
    }

    private static bool CachedGroupsMatch(ProgressAiFeatureReportResult saved, IReadOnlyList<ProgressEvidenceReference> current) =>
        saved.Status is "accepted" or "empty" or "filtered" && saved.Items.All(f =>
            f.Verification?.Level != "red" && f.Citations.Count > 0 && f.Steps.Count > 0 &&
            f.Citations.Concat(f.Steps.SelectMany(s => s.Citations)).All(c => current.Any(e => e.File == c.File && e.Evidence == c.Evidence))) &&
        saved.NeedsReview.All(f => f.Citations.All(c => current.Any(e => e.File == c.File && e.Evidence == c.Evidence)));
}
