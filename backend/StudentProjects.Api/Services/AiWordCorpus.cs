using System.Text.Json;

namespace StudentProjects.Api.Services;

public sealed partial class AiGitProgressClient
{
    private async Task<WordComparisonResult> CompareWordCorpusAsync(IReadOnlyList<WordReportLine> claims,
        IReadOnlyList<WordEvidence> evidence, CancellationToken ct)
    {
        claims = GitProgressWordComparison.ValidateWordClaims(claims, GitProgressWordComparison.MaxSelectedClaims);
        var groups = claims.Select(c => new { Claim = c, Evidence = WordEvidenceRelevance.Filter(c.Text, c.Section, evidence) })
            .GroupBy(x => string.Join(",", x.Evidence.Select(e => e.Id)));
        var rows = new List<WordComparisonRow>();
        foreach (var group in groups) {
            ct.ThrowIfCancellationRequested();
            rows.AddRange((await CompareWordEligibleCorpusAsync(group.Select(x => x.Claim).ToArray(), group.First().Evidence, ct)).Items);
        }
        return GitProgressWordComparison.Score(rows.OrderBy(i => i.Id).ToArray());
    }

    private async Task<WordComparisonResult> CompareWordEligibleCorpusAsync(IReadOnlyList<WordReportLine> claims,
        IReadOnlyList<WordEvidence> evidence, CancellationToken ct)
    {
        claims = GitProgressWordComparison.ValidateWordClaims(claims, GitProgressWordComparison.MaxSelectedClaims);
        var chunks = new List<IReadOnlyList<WordEvidence>>();
        var chunk = new List<WordEvidence>(); var size = 0;
        var sentContext = new HashSet<(string Title, string? Description, string? Steps)>();
        var json = new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
        foreach (var row in evidence)
        {
            // Send each report's complete description/steps once, with real cited code.
            // Repeated metadata must not crowd out code or inflate the prompt for every line.
            var first = sentContext.Add((row.Title, row.FeatureDescription, row.ImplementationSteps));
            var bounded = row with { FeatureDescription = first ? row.FeatureDescription : null,
                ImplementationSteps = first ? row.ImplementationSteps : null };
            var cost = JsonSerializer.Serialize(bounded, json).Length;
            if (cost > 14000) throw new InvalidDataException("Một dòng bằng chứng Git vượt giới hạn đối chiếu.");
            if (chunk.Count > 0 && size + cost > 14000) { chunks.Add(chunk.ToArray()); chunk.Clear(); size = 0; }
            chunk.Add(bounded); size += cost;
        }
        if (chunk.Count > 0) chunks.Add(chunk.ToArray());
        var result = new List<WordComparisonRow>();
        foreach (var batch in claims.Chunk(GitProgressWordComparison.ClaimsPerRequest))
        {
            ct.ThrowIfCancellationRequested();
            if (chunks.Count == 0)
            { result.AddRange(batch.Select(c => new WordComparisonRow(c.Id, c.Text, "missing", [], c.Section, c.Location, "Báo cáo Git chưa có dòng phù hợp với thao tác hoặc loại bằng chứng mà ý này yêu cầu."))); continue; }
            if (chunks.Count == 1)
            {
                var answer = await CompareWordBatchResilientAsync(batch, chunks[0], ct);
                result.AddRange(answer.Items.Select(GitProgressWordSupport.Validate));
                continue;
            }
            var candidates = batch.ToDictionary(c => c.Id, _ => new List<WordEvidence>());
            foreach (var part in chunks)
            {
                var answer = await CompareWordBatchResilientAsync(batch, part, ct);
                foreach (var match in answer.Items) candidates[match.Id].AddRange(match.Evidence);
            }
            foreach (var claim in batch)
            {
                var selected = candidates[claim.Id].DistinctBy(e => e.Id).ToArray();
                if (selected.Length == 0) { result.Add(new(claim.Id, claim.Text, "missing", [], claim.Section, claim.Location, "AI chưa tìm thấy dòng Git hỗ trợ ý này trong các bằng chứng phù hợp.")); continue; }
                // Recheck the union: separate batches may each cover a different action.
                // Never award full by taking the maximum of unrelated partial results.
                var compact = GitProgressWordSupport.Select(claim.Text, selected).Select(e => e with {
                    FeatureDescription = null, ImplementationSteps = null }).ToArray();
                var final = await CompareWordBatchResilientAsync([claim], compact, ct);
                result.Add(GitProgressWordSupport.Validate(final.Items.Single()));
            }
        }
        return GitProgressWordComparison.Score(result.OrderBy(r => r.Id).ToArray());
    }
    private async Task<WordComparisonResult> CompareWordBatchResilientAsync(IReadOnlyList<WordReportLine> claims,
        IReadOnlyList<WordEvidence> evidence, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        try { return await CompareClaimsAsync(claims, evidence, false, ct, wordEvidenceLimit: 12); }
        catch (Exception e) when (!ct.IsCancellationRequested && RecoverableWordReply(e))
        {
            if (claims.Count > 1)
            {
                var middle = claims.Count / 2;
                var left = await CompareWordBatchResilientAsync(claims.Take(middle).ToArray(), evidence, ct);
                var right = await CompareWordBatchResilientAsync(claims.Skip(middle).ToArray(), evidence, ct);
                return GitProgressWordComparison.Score(left.Items.Concat(right.Items).ToArray());
            }
            ct.ThrowIfCancellationRequested();
            // At most one retry for a single item. Never fill an absent answer with a zero score.
            try { return await CompareClaimsAsync(claims, evidence, false, ct, wordEvidenceLimit: 12); }
            catch (Exception retry) when (!ct.IsCancellationRequested && RecoverableWordReply(retry))
            { throw new InvalidDataException("Ollama vẫn chưa trả đủ kết quả hợp lệ sau khi thử lại từng mục. Chưa tính tỷ lệ mới.", retry); }
        }
    }
    private static bool RecoverableWordReply(Exception e) => e is JsonException || e is InvalidDataException d &&
        d.Message != GitProgressComparisonResponse.EnvelopeTooLarge && d.Message != GitProgressComparisonResponse.GeneratedTooLarge;

}
