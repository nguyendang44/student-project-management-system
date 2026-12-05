using System.Net;
using System.Text;
using System.Text.Json;
using Microsoft.Extensions.Configuration;
using StudentProjects.Api.Services;
using Xunit;

namespace StudentProjects.IntegrationTests;

public sealed class GitProgressBoundedGroupingTests
{
    private static ProgressEvidenceReference[] Evidence(int count = 3) => Enumerable.Range(1, count)
        .Select(i => new ProgressEvidenceReference($"E{i}", "frontend/src/pages/WorkspacePage.tsx", $"+await workspaceApi.create(input{i});")).ToArray();
    private static AiGitProgressClient Client(HttpMessageHandler handler) => new(new HttpClient(handler) {
        BaseAddress = new Uri("http://localhost:11434/") }, new ConfigurationBuilder().Build());

    [Fact]
    public async Task Retry_only_grouping_never_resends_completed_source_analysis()
    {
        var diff = new ProgressDiff(new('a', 40), new('b', 40), 1,
            [new("frontend/src/pages/WorkspacePage.tsx", "added", 3, 0, string.Join('\n', Evidence().Select(e => e.Evidence)))], false);
        var firstModel = new Model { FailMergeFrom = 1 }; var firstClient = Client(firstModel);
        var read = await firstClient.AnalyzeAsync(diff, default);
        var evidence = GitProgressFeatureReport.BuildEvidence(read.FeatureEvidence!, []).Items;
        var grouped = await firstClient.AnalyzeFeatureReportAsync(evidence, null, default);
        Assert.Equal("grouping-incomplete", grouped.Status); Assert.Equal(1, firstModel.ReadCalls);
        var nextModel = new Model(); var nextClient = Client(nextModel);
        var reusedRead = await nextClient.AnalyzeAsync(diff, default, checkpoint: read.Checkpoint);
        var result = await nextClient.AnalyzeFeatureReportAsync(
            GitProgressFeatureReport.BuildEvidence(reusedRead.FeatureEvidence!, []).Items, null, default, grouped.Checkpoint);
        Assert.Equal("accepted", result.Status); Assert.Equal(0, nextModel.ReadCalls); Assert.Equal(0, nextModel.LocalCalls);
        Assert.Equal(3, result.Items.SelectMany(f => f.Citations).Distinct().Count());
    }

    [Fact]
    public async Task Only_failed_recognition_cluster_is_resent_after_restart()
    {
        ProgressGroupingCheckpoint? checkpoint = null;
        var broken = new Model { Empty = true, FailLocalId = "E56" };
        var partial = await Client(broken).AnalyzeFeatureReportAsync(Evidence(165), null, default,
            onCheckpoint: c => { checkpoint = c; return Task.CompletedTask; });
        Assert.Equal("grouping-incomplete", partial.Status);
        Assert.Equal(2, checkpoint!.Progress.LocalCompleted); Assert.Equal(3, checkpoint.Progress.LocalTotal);
        Assert.Equal(4, broken.LocalCalls); // two successes, two attempts for the failed sibling
        var resumed = new Model { Empty = true };
        var restored = JsonSerializer.Deserialize<ProgressGroupingCheckpoint>(JsonSerializer.Serialize(checkpoint));
        var result = await Client(resumed).AnalyzeFeatureReportAsync(Evidence(165), null, default, restored);
        Assert.Equal("empty", result.Status); Assert.Equal(1, resumed.LocalCalls);
        Assert.Equal(3, result.Grouping!.LocalCompleted); Assert.Equal("complete", result.Grouping.Stage);
    }

    [Fact]
    public async Task Merge_retry_reuses_all_local_clusters_and_already_validated_merges()
    {
        var broken = new Model { FailMergeFrom = 2 };
        var partial = await Client(broken).AnalyzeFeatureReportAsync(Evidence(), null, default);
        Assert.Equal("grouping-incomplete", partial.Status); Assert.Equal(3, partial.Items.Count);
        Assert.Equal(1, partial.Grouping!.MergeCompleted); Assert.Equal(3, broken.MergeCalls);
        var resumed = new Model();
        var result = await Client(resumed).AnalyzeFeatureReportAsync(Evidence(), null, default, partial.Checkpoint);
        Assert.Equal("accepted", result.Status); Assert.Equal(0, resumed.LocalCalls); Assert.Equal(1, resumed.MergeCalls);
        Assert.Equal(3, result.Items.Count); Assert.Equal(3, result.Items.SelectMany(f => f.Citations).Distinct().Count());
        Assert.Equal("complete", result.Grouping!.Stage);
    }

    [Fact]
    public async Task Eleven_completed_clusters_and_fourteen_of_sixteen_merges_resume_only_the_last_two_objectives()
    {
        var evidence = Evidence(551);
        var partial = await Client(new Model { ElevenClusters = true, FailCandidateId = "E497" })
            .AnalyzeFeatureReportAsync(evidence, null, default);
        Assert.Equal("grouping-incomplete", partial.Status);
        Assert.Equal(11, partial.Grouping!.LocalCompleted); Assert.Equal(11, partial.Grouping.LocalTotal);
        Assert.Equal(14, partial.Grouping.MergeCompleted); Assert.Equal(16, partial.Grouping.MergeTotal);
        Assert.Equal("invalid-assignment", partial.Grouping.FailureReason);
        var serialized = JsonSerializer.Serialize(partial.Checkpoint);
        var saved = JsonSerializer.Deserialize<ProgressGroupingCheckpoint>(serialized);
        var next = new Model();
        var complete = await Client(next).AnalyzeFeatureReportAsync(evidence, null, default, saved);
        Assert.Equal("accepted", complete.Status); Assert.Equal(0, next.LocalCalls);
        Assert.Equal(6, next.MergeCalls); // three bounded comparisons for each remaining objective
        Assert.Equal(16, complete.Grouping!.MergeCompleted); Assert.Equal(17, complete.Items.Count);
        Assert.Equal(17, complete.Items.SelectMany(f => f.Citations).Distinct().Count());
    }

    [Fact]
    public void Upgrading_merge_protocol_keeps_the_old_validated_cache_identity()
    {
        var input = new { sample = "original input" };
        var expected = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(Encoding.UTF8.GetBytes(
            "bounded-feature-bundles-v1" + JsonSerializer.Serialize(input))));
        Assert.Equal(expected, GitProgressGroupingCheckpoint.Hash(input));
        Assert.Equal("bounded-feature-bundles-v2", GitProgressGroupingCheckpoint.Version);
    }

    [Fact]
    public void Empty_selection_keeps_every_original_group_and_selection_cannot_rename_or_drop_sources()
    {
        var a = Feature("Tạo thư mục", "+await foldersApi.create(name);", "Giao diện gửi yêu cầu tạo thư mục.");
        var b = Feature("Sao chép tài liệu", "+await documentsApi.clone(documentId);", "Giao diện gửi yêu cầu sao chép tài liệu.");
        var originals = new[] { a, b };
        var kept = GitProgressFeatureReport.ConsolidateBundles(originals, GitProgressFeatureReport.BundleSelection(originals, []));
        Assert.Equal(originals, kept);
        var failure = Assert.Throws<ProgressGroupingAssignmentException>(() => GitProgressFeatureReport.BundleSelection(originals, ["F2"]));
        Assert.Equal("unknown-id", failure.Reason); // incoming ID is never a merge target
    }

    [Fact]
    public void Inherited_equal_names_are_deduplicated_without_inventing_labels_or_dropping_evidence()
    {
        var first = Feature("Tạo thư mục", "+await foldersApi.create(name);", "Giao diện gửi yêu cầu tạo thư mục.");
        var later = Feature("Tạo thư mục", "+await folderService.create(input);", "Lớp xử lý nhận yêu cầu tạo thư mục.");
        var input = new[] { first, later };
        var groups = GitProgressFeatureReport.BundleSelection(input, []);
        var result = GitProgressFeatureReport.ConsolidateBundles(input, groups);
        var only = Assert.Single(result!); Assert.Equal(first.Name, only.Name);
        Assert.Equal(2, only.Citations.Count); Assert.Equal(2, only.Steps.Count);
    }

    [Fact]
    public async Task Lost_duplicate_and_unknown_bundle_ids_cannot_complete_the_report()
    {
        foreach (var invalid in new[] { "missing", "duplicate", "unknown" }) {
            var fake = new Model { InvalidAssignment = invalid };
            var result = await Client(fake).AnalyzeFeatureReportAsync(Evidence(), null, default);
            Assert.Equal("grouping-incomplete", result.Status);
            Assert.Equal("invalid-assignment", result.Grouping!.FailureReason);
            Assert.Equal(3, result.Items.Count); Assert.Equal(3, result.Items.SelectMany(f => f.Citations).Distinct().Count());
            Assert.Equal(2, fake.MergeCalls); Assert.Empty(result.Checkpoint!.Merges);
            Assert.Equal(invalid == "missing" ? "invalid-selection-shape" : invalid == "duplicate" ? "duplicate-id" : "unknown-id", result.Grouping.FailureDetail);
        }
    }

    [Fact]
    public async Task Bounded_repair_recovers_a_single_bad_assignment_without_repeating_recognition()
    {
        var fake = new Model { InvalidFirstMerge = true };
        var result = await Client(fake).AnalyzeFeatureReportAsync(Evidence(), null, default);
        Assert.Equal("accepted", result.Status); Assert.Equal(1, fake.LocalCalls); Assert.Equal(3, fake.MergeCalls);
        Assert.Equal(3, result.Items.SelectMany(f => f.Citations).Distinct().Count());
    }

    [Fact]
    public async Task Large_global_report_never_sends_all_steps_in_one_prompt_or_loses_their_citations()
    {
        var fake = new Model { StepsPerFeature = 6 };
        var result = await Client(fake).AnalyzeFeatureReportAsync(Evidence(110), null, default);
        Assert.Equal("accepted", result.Status); Assert.Equal(30, result.Items.Count);
        Assert.Equal(180, result.Items.Sum(f => f.Steps.Count));
        Assert.True(JsonSerializer.Serialize(GitProgressFeatureReport.ConsolidationSteps(result.Items).Select(s => new { s.Id, s.Step.Detail }), new JsonSerializerOptions { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }).Length > 30_000);
        Assert.True(fake.MaxMergeDescriptors <= 7); Assert.True(fake.MaxMergePrompt < 16_000);
        Assert.Equal(30, result.Items.SelectMany(f => f.Citations).Distinct().Count());
        Assert.Equal(29, result.Grouping!.MergeCompleted);
    }

    [Fact]
    public async Task Compatible_objectives_can_merge_without_rewriting_source_steps()
    {
        var fake = new Model { MergeIncoming = true };
        var result = await Client(fake).AnalyzeFeatureReportAsync(Evidence(), null, default);
        Assert.Equal("accepted", result.Status);
        var item = Assert.Single(result.Items); Assert.Equal(3, item.Steps.Count); Assert.Equal(3, item.Citations.Count);
        foreach (var source in Evidence()) Assert.Contains(item.Citations, c => c.File == source.File && c.Evidence == source.Evidence);
    }

    [Fact]
    public async Task Changed_evidence_invalidates_group_cache_without_trusting_old_citations()
    {
        var first = await Client(new Model()).AnalyzeFeatureReportAsync(Evidence(), null, default);
        var changed = Evidence(); changed[0] = changed[0] with { Evidence = "+await workspaceApi.create(revisedInput);" };
        var fake = new Model();
        var result = await Client(fake).AnalyzeFeatureReportAsync(changed, null, default, first.Checkpoint);
        Assert.Equal(1, fake.LocalCalls); Assert.Equal(2, fake.MergeCalls);
        Assert.Contains(result.Items.SelectMany(f => f.Citations), c => c.Evidence.Contains("revisedInput"));
        Assert.DoesNotContain(result.Items.SelectMany(f => f.Citations), c => c.Evidence.Contains("input1)"));
    }

    [Fact]
    public async Task Cancellation_keeps_the_completed_sibling_and_resumes_remaining_clusters()
    {
        using var cancel = new CancellationTokenSource(); ProgressGroupingCheckpoint? saved = null;
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => Client(new Model { Empty = true }).AnalyzeFeatureReportAsync(
            Evidence(165), null, cancel.Token, onCheckpoint: c => { saved = c; if (c.Progress.LocalCompleted == 1) cancel.Cancel(); return Task.CompletedTask; }));
        Assert.Single(saved!.Local);
        var fake = new Model { Empty = true };
        var result = await Client(fake).AnalyzeFeatureReportAsync(Evidence(165), null, default, saved);
        Assert.Equal(2, fake.LocalCalls); Assert.Equal("empty", result.Status);
    }

    [Fact]
    public async Task Safe_rejected_claims_stay_in_review_and_never_enter_accepted_groups_after_resume()
    {
        var first = await Client(new Model { AddReview = true }).AnalyzeFeatureReportAsync(Evidence(), null, default);
        Assert.NotEmpty(first.NeedsReview);
        var resumedModel = new Model();
        var result = await Client(resumedModel).AnalyzeFeatureReportAsync(Evidence(), null, default, first.Checkpoint);
        Assert.NotEmpty(result.NeedsReview); Assert.Equal(0, resumedModel.LocalCalls);
        Assert.DoesNotContain(result.Items, f => f.Name.Contains("JWT"));
    }

    [Fact]
    public async Task Grouping_checkpoint_is_private_and_contains_only_screened_results()
    {
        var result = await Client(new Model { FailMergeFrom = 1 }).AnalyzeFeatureReportAsync(Evidence(), null, default);
        var d = new ProgressReportDiagnostics(1, 0, 0, 0, 0, new(0, 0, 0, 0, 0, 0, 0), 0, 0, 0, 0, "empty");
        var raw = GitProgressDiagnostics.Write([new { source = "visible", title = "Public result" }], d,
            groupingCheckpoint: result.Checkpoint);
        Assert.NotNull(GitProgressGroupingCheckpoint.Read(raw));
        Assert.DoesNotContain(GitProgressGroupingCheckpoint.Source, GitProgressDiagnostics.PublicEvidence(raw));
        Assert.DoesNotContain("Fingerprint", GitProgressDiagnostics.PublicEvidence(raw));
        Assert.DoesNotContain("prompt", raw); Assert.DoesNotContain("rawResponse", raw);
        Assert.All(result.Checkpoint!.Local.Values, r => Assert.Empty(r.NeedsReview));
    }

    [Fact]
    public void Different_document_operations_or_invented_metadata_are_not_merged()
    {
        var clone = Feature("Sao chép tài liệu", "+await documentsApi.clone(documentId);", "Giao diện gửi yêu cầu sao chép tài liệu.");
        var move = Feature("Di chuyển tài liệu", "+await documentsApi.move(documentId, folderId);", "Giao diện gửi yêu cầu di chuyển tài liệu.");
        Assert.Null(GitProgressFeatureReport.ConsolidateBundles([clone, move], [new("Quản lý tài liệu", "Bổ sung các thao tác quản lý tài liệu trên giao diện.", ["F1", "F2"])]));
        Assert.Null(GitProgressFeatureReport.ConsolidateBundles([clone, clone], [new("Đã hoàn thành sao chép", "Đã hoàn thành và chạy thành công chức năng sao chép tài liệu.", ["F1", "F2"])]));
        Assert.Null(GitProgressFeatureReport.ConsolidateBundles([clone, clone], [new("Sao chép workspace", "Bổ sung thao tác sao chép workspace trên giao diện người dùng.", ["F1", "F2"])]));
    }

    [Fact]
    public void Character_bounded_local_clusters_cover_every_source_in_original_order()
    {
        var sources = Evidence(100).Select(e => e with { ValidatedDescription = new string('a', 500) }).ToArray();
        var batches = AiGitProgressClient.FeatureBatches(sources);
        Assert.True(batches.Count > 2);
        Assert.Equal(sources, batches.SelectMany(x => x).ToArray());
        Assert.All(batches, b => Assert.InRange(b.Count, 1, 55));
    }

    private static ProgressAiFeature Feature(string name, string code, string detail)
    {
        var citation = new ProgressFeatureCitation("frontend/src/pages/DocumentPage.tsx", code);
        return new(name, "Bổ sung thao tác tài liệu trong giao diện cho người dùng.", [new(detail, [citation])], [citation], [], [], "", "");
    }

    private sealed class Model : HttpMessageHandler
    {
        public bool Empty { get; init; }
        public bool ElevenClusters { get; init; }
        public string? FailCandidateId { get; init; }
        public bool AddReview { get; init; }
        public string? FailLocalId { get; init; }
        public int FailMergeFrom { get; init; } = int.MaxValue;
        public string? InvalidAssignment { get; init; }
        public bool InvalidFirstMerge { get; init; }
        public bool MergeIncoming { get; init; }
        public int StepsPerFeature { get; init; } = 1;
        public int LocalCalls { get; private set; }
        public int ReadCalls { get; private set; }
        public int MergeCalls { get; private set; }
        public int MaxMergeDescriptors { get; private set; }
        public int MaxMergePrompt { get; private set; }
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            using var body = JsonDocument.Parse(await request.Content!.ReadAsStringAsync(ct));
            if (body.RootElement.GetProperty("format").GetProperty("properties").TryGetProperty("items", out _)) {
                ReadCalls++;
                return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
                    response = "{\"items\":[]}", done = true, done_reason = "stop" }), Encoding.UTF8, "application/json") };
            }
            var prompt = body.RootElement.GetProperty("prompt").GetString()!;
            using var data = JsonDocument.Parse(prompt[(prompt.LastIndexOf('\n') + 1)..]);
            object answer;
            if (body.RootElement.GetProperty("format").GetProperty("properties").TryGetProperty("features", out _)) {
                LocalCalls++;
                if (data.RootElement[0].GetProperty("evidenceId").GetString() == FailLocalId) return new(HttpStatusCode.ServiceUnavailable);
                answer = new { features = Empty ? Array.Empty<object>() : data.RootElement.EnumerateArray().Take(ElevenClusters ?
                    int.Parse(data.RootElement[0].GetProperty("evidenceId").GetString()![1..]) < 221 ? 1 : 2 : 15).Select(e => (object)new {
                    name = "Tạo workspace " + e.GetProperty("evidenceId").GetString(),
                    summary = "Bổ sung thao tác gửi yêu cầu tạo workspace từ giao diện người dùng.",
                    steps = Enumerable.Range(0, StepsPerFeature).Select(i => new {
                        detail = "Giao diện gọi create qua workspaceApi để gửi yêu cầu tạo workspace bằng dữ liệu người dùng cung cấp; phần mô tả này thuộc cùng một thao tác tạo workspace, được giữ lại khi ghép nhóm. Bước " + i,
                        evidenceIds = new[] { e.GetProperty("evidenceId").GetString() }
                    }).ToArray()
                }).ToArray() };
            } else {
                MergeCalls++; MaxMergeDescriptors = Math.Max(MaxMergeDescriptors, data.RootElement.GetArrayLength());
                MaxMergePrompt = Math.Max(MaxMergePrompt, prompt.Length);
                if (MergeCalls >= FailMergeFrom) return new(HttpStatusCode.ServiceUnavailable);
                var incoming = data.RootElement[data.RootElement.GetArrayLength() - 1].GetProperty("name").GetString()!;
                var selected = MergeIncoming ? data.RootElement.EnumerateArray().SkipLast(1).Select(e => e.GetProperty("featureId").GetString()!).ToArray() : Array.Empty<string>();
                var invalid = InvalidAssignment ?? (InvalidFirstMerge && MergeCalls == 1 ? "unknown" : null);
                if (FailCandidateId is not null && incoming.EndsWith(" " + FailCandidateId, StringComparison.Ordinal)) invalid = "unknown";
                if (invalid == "duplicate") selected = ["F1", "F1"];
                if (invalid == "unknown") selected = ["BAD-ID"];
                answer = invalid == "missing" ? new { groups = Array.Empty<object>() } : (object)new { mergeWith = selected };
            }
            var generated = JsonSerializer.SerializeToNode(answer)!;
            if (AddReview && generated["features"] is System.Text.Json.Nodes.JsonArray localFeatures)
                localFeatures.Add(JsonSerializer.SerializeToNode(new { name = "Tích hợp JWT", summary = "Bổ sung cơ chế JWT để xác thực toàn bộ người dùng.",
                    steps = new[] { new { detail = "Backend tạo JWT để xác thực tài khoản người dùng.", evidenceIds = new[] { "UNKNOWN" } } } }));
            return new(HttpStatusCode.OK) { Content = new StringContent(JsonSerializer.Serialize(new {
                response = generated.ToJsonString(), done = true, done_reason = "stop" }), Encoding.UTF8, "application/json") };
        }
    }
}
