using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Infrastructure.Persistence;

namespace StudentProjects.Api.Services;

/// <summary>Single-instance LocalDB worker; deploy only one API instance, as with CodeAnalysisWorker.</summary>
public sealed class GitProgressWorker(IServiceScopeFactory scopes, ILogger<GitProgressWorker> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await Task.Yield();
        try
        {
            await using var startupScope = scopes.CreateAsyncScope();
            var db = startupScope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var interrupted = await db.GitProgressRuns.Where(x => x.Status == "RUNNING").ToListAsync(stoppingToken);
            foreach (var run in interrupted) { run.Status = "PENDING"; run.StartedAt = null; }
            await db.SaveChangesAsync(stoppingToken);
        }
        catch (Exception ex) { logger.LogError(ex, "Git progress recovery failed; check DB migration"); }
        while (!stoppingToken.IsCancellationRequested)
        {
            Guid? id = null;
            try
            {
                await using var scope = scopes.CreateAsyncScope();
                var db = scope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
                id = await db.GitProgressRuns.AsNoTracking().Where(x => x.Status == "PENDING")
                    .OrderBy(x => x.CreatedAt).Select(x => (Guid?)x.Id).FirstOrDefaultAsync(stoppingToken);
                if (id.HasValue) await ProcessAsync(id.Value, stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested) { break; }
            catch (Exception ex) { logger.LogWarning(ex, "Git progress queue poll failed"); }
            try { await Task.Delay(TimeSpan.FromSeconds(id.HasValue ? 1 : 5), stoppingToken); }
            catch (OperationCanceledException) { break; }
        }
    }

    private async Task ProcessAsync(Guid id, CancellationToken ct)
    {
        await using var scope = scopes.CreateAsyncScope();
        var services = scope.ServiceProvider;
        var db = services.GetRequiredService<StudentProjectsDbContext>();
        var run = await db.GitProgressRuns.FirstOrDefaultAsync(x => x.Id == id && x.Status == "PENDING", ct);
        if (run is null) return;
        run.Status = "RUNNING";
        run.StartedAt = DateTimeOffset.UtcNow;
        await db.SaveChangesAsync(ct);
        try
        {
            var link = await db.Repositories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == run.RepositoryLinkId, ct)
                ?? throw new AnalysisInputException("Repository không còn liên kết với Project.");
            if (!GitHubUrl.TryParse(link.RepositoryUrl, out var owner, out var repo))
                throw new AnalysisInputException("Repository URL không hợp lệ.");
            await services.GetRequiredService<GitHubSnapshotClient>().EnsurePublicAsync(owner, repo, ct);
            var diff = await services.GetRequiredService<GitHubProgressClient>()
                .CompareAsync(owner, repo, run.BaseSha, run.HeadSha, ct);
            var codeContext = await RepositoryContextBuilder.ReadAsync(
                services.GetRequiredService<GitHubSnapshotClient>(), owner, repo, diff, ct);
            var checkpoint = GitProgressAnalysisCheckpoint.Read(run.EvidenceJson);
            var groupingCheckpoint = GitProgressGroupingCheckpoint.Read(run.EvidenceJson);
            var pendingPlan = GitProgressDiffBatcher.Build(diff.Files);
            var attempt = await GitProgressAiAvailability.RunAsync(
                token => services.GetRequiredService<AiGitProgressClient>().AnalyzeAsync(diff, token, codeContext, checkpoint,
                    async progress =>
                    {
                        checkpoint = progress;
                        var done = progress.Completed.Select(x => x.Index).ToHashSet();
                        var sent = pendingPlan.Batches.Select((b, i) => (b, i)).Where(x => done.Contains(x.i)).ToArray();
                        var fullyRead = pendingPlan.Batches.Select((b, i) => (b, i)).GroupBy(x => x.b.File.Path)
                            .Count(g => g.All(x => done.Contains(x.i)));
                        var live = new ProgressReportDiagnostics(sent.Select(x => x.b.File.Path).Distinct().Count(),
                            progress.Completed.Sum(x => x.RawItems), progress.Completed.Sum(x => x.Candidates),
                            progress.Completed.Sum(x => x.Verified.Count), 0,
                            new(0, 0, 0, 0, 0, 0, 0), 0, 0, 0, 0, "not-requested",
                            AnalysisStatus: "available", EligibleFiles: pendingPlan.EligibleFiles,
                            FullyAnalyzedFiles: fullyRead, MissingPatchFiles: pendingPlan.MissingPatchFiles,
                            PlannedBatches: pendingPlan.Batches.Count, CompletedBatches: progress.Completed.Count,
                            SkippedLines: pendingPlan.OmittedLines, CoverageStatus: "running",
                            GitSourcePartialCoverage: diff.PartialCoverage);
                        run.EvidenceJson = GitProgressDiagnostics.Write([], live, progress, groupingCheckpoint);
                        run.Summary = $"Đang đọc diff: {progress.Completed.Count}/{pendingPlan.Batches.Count} đoạn. Tiến trình đã được lưu để tiếp tục sau gián đoạn.";
                        await db.SaveChangesAsync(token);
                    }), ct);
            var ai = attempt.Result;
            if (attempt.Status != "available")
                logger.LogWarning("Git progress {RunId}: AI unavailable ({Status}); retaining Git facts", id, attempt.Status);
            logger.LogInformation(
                "Git progress {RunId}: eligible={Eligible}, fullyAnalyzed={Complete}, " +
                "sent={Sent}, batches={Done}/{Planned}, failedBatches={Failed}, candidates={Candidates}, verified={Verified}",
                id, ai.EligibleFiles, ai.FullyAnalyzedFiles, ai.SentFiles,
                ai.CompletedBatches, ai.PlannedBatches, ai.FailedBatches,
                ai.CandidateCount, ai.RuleBasedFallback ? 0 : ai.Items.Count);
            if (ai.RuleBasedFallback)
                logger.LogInformation("Git progress {RunId}: ruleBasedFallback={Count} (no verified AI observations)",
                    id, ai.Items.Count);
            if (ai.Diagnostics is { } diagnostics)
            {
                logger.LogInformation(
                    "Git progress {RunId}: rejected unknownId={UnknownId}, unsentFile={UnsentFile}, " +
                    "unsentLine={UnsentLine}, nonFunctionalLine={NonFunctional}, " +
                    "weakDescription={WeakDescription}, duplicate={Duplicate}; eligibleBeforeCap={Eligible}",
                    id, diagnostics.UnknownId, diagnostics.UnsentFile, diagnostics.UnsentLine,
                    diagnostics.NonFunctionalLine, diagnostics.WeakDescription,
                    diagnostics.Duplicate, diagnostics.Eligible);
                logger.LogInformation(
                    "Git progress {RunId}: rejection details invalidLength={InvalidLength}, " +
                    "unsupportedClaim={UnsupportedClaim}, boilerplate={Boilerplate}, missingAction={MissingAction}, testSetupOnly={TestSetupOnly}",
                    id, diagnostics.InvalidLength, diagnostics.UnsupportedClaim,
                    diagnostics.Boilerplate, diagnostics.MissingAction, diagnostics.TestSetupOnly);
                logger.LogInformation("Git progress {RunId}: semanticMismatch={SemanticMismatch}, supportingDetail={SupportingDetail}",
                    id, diagnostics.SemanticMismatch, diagnostics.SupportingDetail);
            }
            run.TotalCommits = diff.AheadBy;
            // Persist GitHub's unfiltered comparison totals. The safe subset remains
            // in FilesJson and is the only set used for source evidence.
            run.TotalFiles = diff.RawFileCount;
            run.Additions = diff.RawAdditions;
            run.Deletions = diff.RawDeletions;
            run.SentFiles = ai.SentFiles;
            run.PartialCoverage = diff.PartialCoverage || ai.CoverageStatus != "complete" || attempt.Status != "available";
            // Persist metadata and screened citations, never raw Git patches / secrets.
            run.FilesJson = JsonSerializer.Serialize(diff.Files.Select(f => new
                { path = f.Path, status = f.Status, additions = f.Additions, deletions = f.Deletions }));
            // Keep Git-derived facts available as a report fallback.
            var features = GitProgressFeatureSynthesis.Extract(diff.Files);
            // Ask Ollama to group the verified changed lines into user-facing features.
            // A release may contain many independent features; related UI/API/service/test
            // lines can become one feature card. Exact safe added lines already read
            // by Ollama are passed to grouping, with screened observations when available.
            var featureEvidenceSet = GitProgressFeatureReport.BuildEvidence((ai.FeatureEvidence ?? []).Where(e => !GitProgressInputPolicy.IsSupportingPath(e.File)).ToArray(), []);
            var featureEvidence = featureEvidenceSet.Items;
            var featureReport = new ProgressAiFeatureReportResult([], 0, 0, 0,
                featureEvidence.Count == 0 ? "empty" : "not-requested");
            if (featureEvidence.Count > 0 && attempt.Status == "available" && ai.CompletedBatches > 0)
            {
                try
                {
                    featureReport = await services.GetRequiredService<AiGitProgressClient>()
                        .AnalyzeFeatureReportAsync(featureEvidence, null, ct, groupingCheckpoint, async saved =>
                        {
                            groupingCheckpoint = saved;
                            var live = new ProgressReportDiagnostics(ai.SentFiles, ai.RawItemCount, ai.CandidateCount,
                                ai.Items.Count, 0, ai.Diagnostics ?? new(0, 0, 0, 0, 0, 0, 0),
                                0, 0, 0, 0, "not-requested", AnalysisStatus: attempt.Status,
                                EligibleFiles: ai.EligibleFiles, FullyAnalyzedFiles: ai.FullyAnalyzedFiles,
                                MissingPatchFiles: ai.MissingPatchFiles, PlannedBatches: ai.PlannedBatches,
                                CompletedBatches: ai.CompletedBatches, FailedBatches: ai.FailedBatches,
                                SkippedLines: ai.SkippedLines, TruncatedBatches: ai.TruncatedBatches,
                                CoverageStatus: ai.CoverageStatus, FeatureReportStatus: "running",
                                GitSourcePartialCoverage: diff.PartialCoverage, Grouping: saved.Progress,
                                GroupingVersion: GitProgressGroupingCheckpoint.Version);
                            run.EvidenceJson = GitProgressDiagnostics.Write([], live, ai.Checkpoint ?? checkpoint, saved);
                            run.Summary = $"Đã đọc {ai.CompletedBatches}/{ai.PlannedBatches} đoạn diff. " +
                                $"Đang gom chức năng: {saved.Progress.LocalCompleted}/{saved.Progress.LocalTotal} cụm đã đạt; " +
                                $"ghép {saved.Progress.MergeCompleted}/{saved.Progress.MergeTotal} nhóm sơ bộ. Tiến trình đã được lưu.";
                            await db.SaveChangesAsync(ct);
                        }, diff.Files);
                }
                catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
                catch (Exception ex)
                {
                    featureReport = new ProgressAiFeatureReportResult([], 0, 0, 0, "error");
                    logger.LogWarning("Git progress {RunId}: feature report unavailable ({Reason})",
                        id, ex.GetType().Name);
                }
            }
            var supportingWork = GitProgressFeatureReport.MergeSupportGroups(featureReport.Items
                .Where(f => f.Name == "Các bổ sung và thay đổi nhỏ")
                .Concat(GitProgressFeatureReport.BuildSupportingWork(ai.FeatureEvidence ?? [])).ToArray());
            featureReport = featureReport with { Items = featureReport.Items.Where(f => f.Name != "Các bổ sung và thay đổi nhỏ").ToArray() };
            var aiVerified = ai.RuleBasedFallback ? 0 : ai.Items.Count;
            // Always ground GitHub V10 operations in exact GET/POST/DELETE route
            // mappings. The earlier route-only check missed model groups that
            // mixed one real route with generic cache or interface declarations.
            var githubRoutes = GitProgressFeatureReport.BuildGitHubRouteReport(diff.Files);
            var githubWork = GitProgressFeatureReport.GroupGitHubWork(githubRoutes, diff.Files);
            var groupedGitHubWork = githubWork.Count < githubRoutes.Count;
            var groupedCitations = groupedGitHubWork ? githubWork[0].Citations.ToHashSet() : [];
            var otherAiFeatures = githubRoutes.Count > 0
                ? featureReport.Items.Where(f => !GitProgressFeatureReport.IsGitHubFeatureClaim(f) &&
                    !f.Citations.All(groupedCitations.Contains)).ToArray()
                : featureReport.Items.ToArray();
            var routeOnlyAi = githubRoutes.Count == 0 &&
                GitProgressFeatureReport.IsRouteOnlyReport(featureReport.Items);
            var routeFallback = githubRoutes.Count == 0 &&
                (featureReport.Items.Count == 0 || routeOnlyAi)
                ? GitProgressFeatureReport.BuildRouteEvidenceReport(diff.Files) : [];
            var displayedCandidates = githubRoutes.Count > 0
                ? githubWork.Concat(otherAiFeatures).ToArray()
                : routeFallback.Count > 0 ? routeFallback : featureReport.Items;
            IReadOnlyList<ProgressAiFeature> displayedFeatures = displayedCandidates
                .Where(f => f.Verification?.Level != "red").ToArray();
            displayedFeatures = displayedFeatures.Concat(supportingWork).ToArray();
            var observations = githubRoutes.Count > 0
                ? GitProgressFeatureReport.BuildAi(githubWork.Where(f => f.Verification?.Level != "red").ToArray(),
                        groupedGitHubWork ? "diff-work-report" : "diff-feature-report")
                    .Concat(GitProgressFeatureReport.BuildAi(otherAiFeatures.Where(f => f.Verification?.Level != "red").ToArray(), offset: githubWork.Count)).ToList()
                : displayedFeatures.Count > 0
                    ? GitProgressFeatureReport.BuildAi(displayedFeatures,
                        routeFallback.Count > 0 ? "diff-feature-report" : "ai-feature-report").ToList()
                    : GitProgressFeatureReport.Build(features, []).ToList();
            if (githubRoutes.Count > 0) observations.AddRange(GitProgressFeatureReport.BuildAi(supportingWork, offset: displayedFeatures.Count));
            // Keep old evidence comments only as a fallback/audit view. When the AI
            // feature report is available, don't flood the student-facing report with
            // a second flat list of code-line observations.
            if (displayedFeatures.Count == 0 && (aiVerified > 0 || features.Count == 0))
                observations.AddRange(ai.Items.Select(f => (object)new
                {
                    file = f.File, area = GitProgressMeaningPolicy.AreaForPath(f.File),
                    title = (string?)null, evidence = f.Evidence,
                    description = f.Description, citations = (object?)null,
                    source = ai.RuleBasedFallback ? "diff-rule" : "ollama"
                }));
            observations.AddRange(GitProgressFeatureReport.BuildReviews(featureReport.NeedsReview.Concat(
                displayedCandidates.Where(f => f.Verification?.Level == "red"))));
            // GET strips diagnostic/checkpoint rows from normal work items. Only
            // screened observations can enter a private resume checkpoint; raw
            // model responses, prompts and complete patches are never persisted.
            var reportDiagnostics = new ProgressReportDiagnostics(
                ai.SentFiles, ai.RawItemCount, ai.CandidateCount, aiVerified,
                ai.RuleBasedFallback ? ai.Items.Count : 0,
                ai.Diagnostics ?? new GitProgressMeaningPolicy.RejectionDiagnostics(0, 0, 0, 0, 0, 0, 0),
                displayedFeatures.Count > 0 ? displayedFeatures.Count : features.Count,
                featureReport.RawItems, featureReport.ParsedItems, featureReport.Items.Count,
                featureReport.Status, codeContext.Status,
                codeContext.Excerpts.Count, codeContext.Excerpts.Select(x => x.File).Distinct().Count(), attempt.Status,
                ai.EligibleFiles, ai.FullyAnalyzedFiles, ai.MissingPatchFiles,
                ai.PlannedBatches, ai.CompletedBatches, ai.FailedBatches,
                ai.SkippedLines, ai.TruncatedBatches, ai.CoverageStatus,
                featureReport.RawItems, featureReport.ParsedItems, featureReport.Items.Count,
                featureReport.RejectedEvidence, featureReport.Status, featureEvidence.Count,
                featureEvidenceSet.Omitted, GitSourcePartialCoverage: diff.PartialCoverage,
                Grouping: featureReport.Grouping, GroupingVersion: GitProgressGroupingCheckpoint.Version);
            run.PartialCoverage = GitProgressCoverage.IsIncomplete(reportDiagnostics, run.PartialCoverage);
            run.EvidenceJson = GitProgressDiagnostics.Write(observations, reportDiagnostics,
                run.PartialCoverage ? ai.Checkpoint ?? checkpoint : null,
                run.PartialCoverage ? featureReport.Checkpoint ?? groupingCheckpoint : null);
            run.Summary = GitProgressEvidencePolicy.ComposeSummary(diff, ai.SentFiles, aiVerified,
                attempt.Status == "available" && ai.CompletedBatches > 0);
            if (attempt.Status == "available")
                run.Summary += $" Phạm vi AI: {ai.FullyAnalyzedFiles}/{ai.EligibleFiles} file văn bản đủ điều kiện " +
                    $"đã phân tích hết phần patch an toàn, {ai.CompletedBatches}/{ai.PlannedBatches} lượt Ollama hoàn thành." +
                    (ai.CoverageStatus == "partial"
                        ? $" Chưa đầy đủ: {ai.MissingPatchFiles} file thiếu patch, " +
                          $"{ai.SkippedLines} dòng bị ẩn do an toàn/độ dài, " +
                          $"{ai.TruncatedBatches} đoạn vượt giới hạn, {ai.FailedBatches} lượt chưa hoàn tất."
                        : ai.CoverageStatus == "no-readable-patch" ? " Không có patch văn bản có thể gửi AI." : "");
            if (ai.SkippedLines > 0)
                run.Summary += " " + GitProgressCoverage.FilteredLinesMessage(ai.SkippedLines);
            if (groupedGitHubWork)
                run.Summary += $" Đối chiếu {githubRoutes.Count} thao tác API GitHub và trình bày thành {githubWork.Count} mục công việc. " +
                    "Liên kết và xem danh sách repository được trình bày cùng nhau, kèm mã kiểm thử khi có trong diff. " +
                    $"Giữ thêm {otherAiFeatures.Length} mục khác do Ollama tổng hợp có bằng chứng.";
            else if (githubRoutes.Count > 0)
                run.Summary += $" Các nhận xét AI liên quan GitHub được đối chiếu và chuẩn hóa thành {githubRoutes.Count} thao tác API riêng biệt từ Git diff; " +
                    $"các dòng cấu hình chung không được tính là bằng chứng cho thao tác. " +
                    $"Đã giữ thêm {otherAiFeatures.Length} nhóm AI không thuộc GitHub nếu có bằng chứng. Chưa chứng minh chức năng chạy đúng.";
            else if (routeFallback.Count > 0)
                run.Summary += routeOnlyAi
                    ? $" Các nhóm AI chỉ dẫn khai báo định tuyến nên được chuẩn hóa thành {routeFallback.Count} thao tác API có bằng chứng Git; có đối chiếu handler/frontend nếu tìm thấy dòng thêm tương ứng. Chưa chứng minh chức năng chạy đúng."
                    : $" Các nhóm AI chưa đủ căn cứ; trích riêng {routeFallback.Count} tuyến API thực sự được thêm trong diff và mã liên quan có bằng chứng. Chưa chứng minh chức năng hoàn thành.";
            else if (featureReport.Status == "grouping-incomplete")
                run.Summary += " Đã đọc các nhóm sơ bộ, nhưng lượt gom chức năng toàn cục chưa hợp lệ; cần phân tích tiếp để tránh nhóm trùng hoặc gom quá rộng.";
            else if (featureReport.Items.Count > 0)
                run.Summary += $" Ollama đã tổng hợp {featureReport.Items.Count} chức năng/công việc theo mục tiêu người dùng; mỗi nhóm có các bước triển khai và dòng Git đối chiếu. Không suy ra hoàn thành nếu chưa có kết quả kiểm thử thực tế.";
            else if (features.Count > 0)
                run.Summary += $" AI chưa nhóm được chức năng đủ căn cứ; giữ {features.Count} nhóm bằng chứng Git dự phòng để đối chiếu.";
            else if (ai.RuleBasedFallback)
                run.Summary += " Chưa xác định được nhóm chức năng từ diff; xem danh sách file thay đổi để đối chiếu.";
            logger.LogInformation("Git progress {RunId}: aiFeatureGroups={FeatureGroups}, featureEvidence={FeatureEvidence}, verifiedAiDetails={AiVerified}, featureReportStatus={FeatureReportStatus}",
                id, featureReport.Items.Count, featureEvidence.Count, aiVerified, featureReport.Status);
            if (attempt.Status != "available")
                run.Summary += " Ollama chưa hoàn tất; báo cáo này chỉ giữ dữ kiện Git. Có thể gửi lại yêu cầu để thử AI.";
            if (featureReport.Grouping is { } grouped)
                run.Summary += $" Gom chức năng theo cụm: {grouped.LocalCompleted}/{grouped.LocalTotal} cụm đã đạt; " +
                    $"ghép {grouped.MergeCompleted}/{grouped.MergeTotal} nhóm sơ bộ. " +
                    (grouped.Stage == "complete" ? "Đã hoàn tất bước gom chức năng." : "Chưa hoàn tất bước gom chức năng; các cụm đã đạt được giữ lại để tiếp tục.");
            if (run.PartialCoverage)
                run.Summary += " PHÂN TÍCH CHƯA ĐẦY ĐỦ: đối chiếu Word chỉ dựa trên bằng chứng hợp lệ hiện có. Các phần đã đọc được giữ lại.";
            run.Status = "COMPLETED";
            run.CompletedAt = DateTimeOffset.UtcNow;
            await db.SaveChangesAsync(ct);
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { /* reset on restart */ }
        catch (Exception ex)
        {
            logger.LogWarning(ex, "Git progress run {Id} failed", id);
            await using var errorScope = scopes.CreateAsyncScope();
            var errorDb = errorScope.ServiceProvider.GetRequiredService<StudentProjectsDbContext>();
            var failed = await errorDb.GitProgressRuns.FirstOrDefaultAsync(x => x.Id == id);
            if (failed is not null)
            {
                failed.Status = "FAILED";
                var message = ex is AnalysisInputException ? ex.Message : "Không hoàn thành phân tích tiến độ. Xem log backend.";
                failed.ErrorMessage = message[..Math.Min(message.Length, 1000)];
                failed.CompletedAt = DateTimeOffset.UtcNow;
                await errorDb.SaveChangesAsync();
            }
        }
    }
}
