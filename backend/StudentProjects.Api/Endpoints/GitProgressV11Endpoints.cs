using System.Security.Claims;
using System.Text.Json;
using System.Xml;
using Microsoft.AspNetCore.Http.Features;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
using StudentProjects.Api.Services;

namespace StudentProjects.Api.Endpoints;

public static class GitProgressV11Endpoints
{
    public sealed record StartInput(string? BaseSha, string? HeadSha, bool Force = false, Guid? ResumeRunId = null);
    public sealed record WordClaimsInput(IReadOnlyList<WordReportLine>? Claims);
    public sealed record WordFunctionsInput(IReadOnlyList<WordFunctionInput>? Functions, string? SelectionToken = null);

    public static void MapGitProgressV11Endpoints(this IEndpointRouteBuilder app)
    {
        app.MapWordComparisonHistoryEndpoints();
        app.MapGitProgressScheduleEndpoints();
        var api = app.MapGroup("/api/v1/v11").RequireAuthorization(p => p.RequireRole("Student", "Lecturer", "Admin"));
        api.MapPost("/repositories/{id:guid}/progress", Start).RequireAuthorization(p => p.RequireRole("Lecturer", "Admin")).RequireRateLimiting("analysis-start");
        api.MapGet("/repositories/{id:guid}/progress", List);
        api.MapGet("/progress/{id:guid}", Get).RequireAuthorization(p => p.RequireRole("Lecturer", "Admin"));
        api.MapDelete("/progress/{id:guid}", RemoveFailed).RequireAuthorization(p => p.RequireRole("Lecturer", "Admin"));
        api.MapPost("/progress/{id:guid}/word-preview", PreviewWord)
            .RequireAuthorization(p => p.RequireRole("Lecturer")).RequireRateLimiting("word-comparison");
        api.MapPost("/progress/{id:guid}/word-functions-comparison", CompareWordFunctions)
            .RequireAuthorization(p => p.RequireRole("Lecturer")).RequireRateLimiting("word-comparison");
        api.MapPost("/progress/{id:guid}/word-identify", IdentifyWord)
            .RequireAuthorization(p => p.RequireRole("Lecturer")).RequireRateLimiting("word-comparison");
        api.MapPost("/progress/{id:guid}/word-claims-comparison", CompareWordClaims)
            .RequireAuthorization(p => p.RequireRole("Lecturer")).RequireRateLimiting("word-comparison");
        api.MapPost("/progress/{id:guid}/word-comparison", CompareWord)
            .RequireAuthorization(p => p.RequireRole("Lecturer")).RequireRateLimiting("analysis-start");
    }

    private static async Task<IResult> CompareWord(Guid id, HttpRequest request, ClaimsPrincipal user,
        StudentProjectsDbContext db, AiGitProgressClient ai, CancellationToken ct)
    {
        var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return Results.NotFound();
        var assigned = await db.Projects.AnyAsync(x => x.Id == run.ProjectId && x.LecturerUserId == Actor(user), ct);
        if (!assigned) return Results.Forbid();
        if (run.Status != "COMPLETED") return Results.Conflict(new { message = "Chờ báo cáo Git hoàn tất rồi đối chiếu." });
        if (!GitProgressCoverage.HasWordEvidence(run.EvidenceJson))
            return Results.Conflict(new { message = GitProgressCoverage.NoWordEvidence });

        const int maxRequest = GitProgressWordComparison.MaxFileBytes + 16 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit)
            limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest) return Results.BadRequest(new { message = "File Word tối đa 10 MB." });
        if (!request.HasFormContentType) return Results.BadRequest(new { message = "Hãy tải một file Word .docx." });

        WordDocumentPreview document;
        try
        {
            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (form.Files.Count != 1 || file is null || file.Length <= 0 ||
                file.Length > GitProgressWordComparison.MaxFileBytes ||
                !Path.GetExtension(file.FileName).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { message = "Chọn một file Word .docx tối đa 10 MB." });
            await using var stream = file.OpenReadStream();
            document = GitProgressWordComparison.ReadDocument(stream);
        }
        catch (InvalidDataException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (XmlException)
        {
            return Results.BadRequest(new { message = "File Word có nội dung XML không hợp lệ." });
        }

        IReadOnlyList<WordEvidence> evidence;
        try { evidence = GitProgressWordComparison.ReadEvidence(run.EvidenceJson, complete: true, source: run); }
        catch (InvalidDataException ex) { return Results.Conflict(new { message = ex.Message }); }
        if (evidence.Count == 0) return Results.Conflict(new { message = "Báo cáo Git chưa có mục công việc kèm dòng bằng chứng." });
        try {
            var recognized = await ai.RecognizeWordFunctionsAsync(document, ct);
            var source = recognized.Document.Items.ToDictionary(i => i.Id);
            var results = new List<WordComparisonRow>();
            foreach (var f in recognized.Functions) {
                var claims = f.SourceIds.Select(id => new WordReportLine(id, source[id].Text, source[id].Section, source[id].Location)).ToArray();
                results.AddRange((await ai.CompareWordFunctionsAsync([new(f.Id, f.Title, claims)], evidence, ct)).Items);
            }
            return Results.Ok(GitProgressCoverage.AnnotateWord(GitProgressWordComparison.Score(results), run));
        }
        catch (InvalidDataException ex) { return Results.Json(new { message = ex.Message }, statusCode: 502); }
        catch (Exception ex) when (!ct.IsCancellationRequested &&
            ex is HttpRequestException or JsonException or OperationCanceledException)
        {
            return Results.Json(new { message = "Ollama chưa trả được kết quả. Kiểm tra Ollama rồi thử lại." }, statusCode: 502);
        }
    }

    private static async Task<IResult> IdentifyWord(Guid id, HttpRequest request, ClaimsPrincipal user,
        StudentProjectsDbContext db, AiGitProgressClient ai, WeeklyReportsDbContext weekly, IConfiguration config, CancellationToken ct)
    {
        var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return Results.NotFound();
        if (!await db.Projects.AnyAsync(p => p.Id == run.ProjectId && p.LecturerUserId == Actor(user), ct)) return Results.Forbid();
        if (run.Status != "COMPLETED") return Results.Conflict(new { message = "Chọn báo cáo Git đã hoàn tất để đối chiếu Word." });
        if (!GitProgressCoverage.HasWordEvidence(run.EvidenceJson))
            return Results.Conflict(new { message = GitProgressCoverage.NoWordEvidence });
        const int maxRequest = GitProgressWordComparison.MaxFileBytes + 16 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest || !request.HasFormContentType)
            return Results.BadRequest(new { message = "Chọn một file Word .docx tối đa 10 MB." });
        WordDocumentPreview document; string fileName; string fileHash; Guid? weeklyId = null;
        try
        {
            var form = await request.ReadFormAsync(ct); var file = form.Files.GetFile("file");
            if (form.Files.Count != 1 || file is null || file.Length <= 0 || file.Length > GitProgressWordComparison.MaxFileBytes ||
                !Path.GetExtension(file.FileName).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { message = "Chọn một file Word .docx tối đa 10 MB." });
            var bytes = await WeeklyReportRules.ReadWordAsync(file, ct);
            using var stream = new MemoryStream(bytes); document = GitProgressWordComparison.ReadDocument(stream);
            fileName = WeeklyReportRules.FileName(file.FileName); fileHash = WordComparisonProofs.Hash(bytes);
            var weeklyValue = form["weeklyReportId"].ToString();
            if (!string.IsNullOrEmpty(weeklyValue)) {
                if (!Guid.TryParse(weeklyValue, out var linked)) return Results.BadRequest(new { message = "Bản nộp Word không hợp lệ." });
                var saved = await weekly.Reports.AsNoTracking().FirstOrDefaultAsync(w => w.Id == linked && w.ProjectId == run.ProjectId, ct);
                if (saved is null || WordComparisonProofs.Hash(saved.FileContent) != fileHash)
                    return Results.BadRequest(new { message = "File đối chiếu không khớp bản Word đã nộp." });
                weeklyId = linked; fileName = saved.FileName;
            }
        }
        catch (InvalidDataException e) { return Results.BadRequest(new { message = e.Message }); }
        catch (XmlException) { return Results.BadRequest(new { message = "File Word có nội dung XML không hợp lệ." }); }
        try {
            var recognized = await ai.RecognizeWordFunctionsAsync(document, ct);
            var now = DateTimeOffset.UtcNow; var comparisonId = Guid.NewGuid();
            recognized = recognized with { ComparisonId = comparisonId };
            var ticket = new WordSelectionTicket(comparisonId, run.ProjectId, run.Id, Actor(user), weeklyId,
                fileName, fileHash, WordComparisonProofs.Hash(GitProgressDiagnostics.PublicEvidence(run.EvidenceJson)),
                run.BaseSha, run.HeadSha, ai.Model, WordComparisonProofs.Rule, now, now.AddHours(24), recognized);
            return Results.Ok(recognized with { SelectionToken = WordComparisonProofs.Sign(ticket, "selection", config) });
        }
        catch (InvalidDataException e) { return Results.Json(new { message = e.Message }, statusCode: 502); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or JsonException or OperationCanceledException)
        { return Results.Json(new { message = "AI chưa đọc xong báo cáo Word. Kiểm tra Ollama rồi thử lại; chưa tính tỷ lệ mới." }, statusCode: 502); }
    }

    private static async Task<IResult> CompareWordFunctions(Guid id, HttpRequest request, ClaimsPrincipal user,
        StudentProjectsDbContext db, AiGitProgressClient ai, IConfiguration config, CancellationToken ct)
    {
        var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return Results.NotFound();
        if (!await db.Projects.AnyAsync(p => p.Id == run.ProjectId && p.LecturerUserId == Actor(user), ct)) return Results.Forbid();
        if (run.Status != "COMPLETED") return Results.Conflict(new { message = "Chọn báo cáo Git đã hoàn tất." });
        if (!GitProgressCoverage.HasWordEvidence(run.EvidenceJson))
            return Results.Conflict(new { message = GitProgressCoverage.NoWordEvidence });
        const int maxRequest = 16 * 1024 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest) return Results.BadRequest(new { message = "Nội dung chức năng vượt giới hạn." });
        IReadOnlyList<WordFunctionInput> functions; WordSelectionTicket? ticket = null;
        try {
            var input = await request.ReadFromJsonAsync<WordFunctionsInput>(ct);
            WordFunctionPolicy.ValidateInput(input?.Functions); functions = input!.Functions!;
            if (!string.IsNullOrEmpty(input.SelectionToken)) {
                ticket = WordComparisonProofs.Read<WordSelectionTicket>(input.SelectionToken, "selection", config);
                WordComparisonProofs.Check(ticket, run.Id, Actor(user));
                if (functions.Count != 1 || ticket.ProjectId != run.ProjectId || ticket.Model != ai.Model ||
                    ticket.EvidenceHash != WordComparisonProofs.Hash(GitProgressDiagnostics.PublicEvidence(run.EvidenceJson))) throw WordComparisonProofs.Invalid();
                var function = ticket.Selection.Functions.SingleOrDefault(f => f.Id == functions[0].Id) ?? throw WordComparisonProofs.Invalid();
                var sources = ticket.Selection.Document.Items.ToDictionary(i => i.Id);
                functions = [new(function.Id, function.Title, function.SourceIds.Select(id => new WordReportLine(id,
                    sources[id].Text, sources[id].Section, sources[id].Location)).ToArray(), function.Kind)];
            }
        }
        catch (Exception e) when (e is InvalidDataException or JsonException or NotSupportedException)
        { return Results.BadRequest(new { message = "Danh sách chức năng Word không hợp lệ." }); }
        try {
            var evidence = GitProgressWordComparison.ReadEvidence(run.EvidenceJson, complete: true, source: run);
            if (evidence.Count == 0) return Results.Conflict(new { message = "Báo cáo Git chưa có bằng chứng hợp lệ." });
            var result = GitProgressCoverage.AnnotateWord(await ai.CompareWordFunctionsAsync(functions, evidence, ct), run);
            if (ticket is null) return Results.Ok(result);
            var receipt = new WordResultReceipt(ticket.Id, ticket.RunId, ticket.ActorId, ticket.FileHash,
                ticket.Rule, ticket.ExpiresAt, result.Items.Single());
            return Results.Ok(new { result.Score, result.Full, result.Partial, result.Missing, result.Items, result.GitCoverageWarning,
                proof = WordComparisonProofs.Sign(receipt, "function", config) });
        }
        catch (InvalidDataException e) { return Results.Json(new { message = e.Message }, statusCode: 502); }
        catch (Exception e) when (!ct.IsCancellationRequested && e is HttpRequestException or JsonException or OperationCanceledException)
        { return Results.Json(new { message = "Ollama chưa đối chiếu xong chức năng. Chưa tính tỷ lệ mới." }, statusCode: 502); }
    }

    private static async Task<IResult> PreviewWord(Guid id, HttpRequest request, ClaimsPrincipal user,
        StudentProjectsDbContext db, CancellationToken ct)
    {
        var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return Results.NotFound();
        if (!await db.Projects.AnyAsync(p => p.Id == run.ProjectId && p.LecturerUserId == Actor(user), ct)) return Results.Forbid();
        if (run.Status != "COMPLETED") return Results.Conflict(new { message = "Chờ báo cáo Git hoàn tất rồi đối chiếu." });
        if (!GitProgressCoverage.HasWordEvidence(run.EvidenceJson))
            return Results.Conflict(new { message = GitProgressCoverage.NoWordEvidence });
        const int maxRequest = GitProgressWordComparison.MaxFileBytes + 16 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest || !request.HasFormContentType)
            return Results.BadRequest(new { message = "Chọn một file Word .docx tối đa 10 MB." });
        try
        {
            var form = await request.ReadFormAsync(ct);
            var file = form.Files.GetFile("file");
            if (form.Files.Count != 1 || file is null || file.Length <= 0 || file.Length > GitProgressWordComparison.MaxFileBytes ||
                !Path.GetExtension(file.FileName).Equals(".docx", StringComparison.OrdinalIgnoreCase))
                return Results.BadRequest(new { message = "Chọn một file Word .docx tối đa 10 MB." });
            await using var input = file.OpenReadStream();
            return Results.Ok(GitProgressWordComparison.ReadDocument(input));
        }
        catch (InvalidDataException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (XmlException) { return Results.BadRequest(new { message = "File Word có nội dung XML không hợp lệ." }); }
    }

    private static async Task<IResult> CompareWordClaims(Guid id, HttpRequest request, ClaimsPrincipal user,
        StudentProjectsDbContext db, AiGitProgressClient ai, CancellationToken ct)
    {
        var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return Results.NotFound();
        if (!await db.Projects.AnyAsync(p => p.Id == run.ProjectId && p.LecturerUserId == Actor(user), ct)) return Results.Forbid();
        if (run.Status != "COMPLETED") return Results.Conflict(new { message = "Chờ báo cáo Git hoàn tất rồi đối chiếu." });
        if (!GitProgressCoverage.HasWordEvidence(run.EvidenceJson))
            return Results.Conflict(new { message = GitProgressCoverage.NoWordEvidence });
        const int maxRequest = 48 * 1024;
        if (request.HttpContext.Features.Get<IHttpMaxRequestBodySizeFeature>() is { IsReadOnly: false } limit) limit.MaxRequestBodySize = maxRequest;
        if (request.ContentLength > maxRequest) return Results.BadRequest(new { message = "Nội dung lượt đối chiếu vượt giới hạn." });
        IReadOnlyList<WordReportLine> claims;
        try
        {
            var input = await request.ReadFromJsonAsync<WordClaimsInput>(ct);
            claims = GitProgressWordComparison.ValidateWordClaims(input?.Claims);
        }
        catch (InvalidDataException ex) { return Results.BadRequest(new { message = ex.Message }); }
        catch (JsonException) { return Results.BadRequest(new { message = "Nội dung đối chiếu Word không hợp lệ." }); }
        catch (NotSupportedException) { return Results.BadRequest(new { message = "Gửi các mục Word bằng JSON." }); }
        var evidence = GitProgressWordComparison.ReadEvidence(run.EvidenceJson, complete: true, source: run);
        if (evidence.Count == 0) return Results.Conflict(new { message = "Báo cáo Git chưa có nhóm kèm bằng chứng hợp lệ để đối chiếu." });
        try { return Results.Ok(GitProgressCoverage.AnnotateWord(await ai.CompareWordAsync(claims, evidence, ct), run)); }
        catch (InvalidDataException ex) { return Results.Json(new { message = ex.Message }, statusCode: 502); }
        catch (Exception ex) when (!ct.IsCancellationRequested && ex is HttpRequestException or JsonException or OperationCanceledException)
        { return Results.Json(new { message = "Ollama chưa hoàn tất lượt đối chiếu. Có thể thử lại." }, statusCode: 502); }
    }

    private static Guid Actor(ClaimsPrincipal user) =>
        Guid.TryParse(user.FindFirstValue(ClaimTypes.NameIdentifier), out var id) ? id : Guid.Empty;
    private static bool CanRead(Project project, ClaimsPrincipal user) => user.IsInRole("Admin") ||
        (user.IsInRole("Student") && project.StudentUserId == Actor(user)) ||
        (user.IsInRole("Lecturer") && project.LecturerUserId == Actor(user));
    private static bool CanStart(Project project, ClaimsPrincipal user) =>
        user.IsInRole("Admin") ||
        (user.IsInRole("Lecturer") && project.LecturerUserId == Actor(user));
    private static async Task<(RepositoryLink? Link, Project? Project)> FindLinkAsync(
        Guid id, StudentProjectsDbContext db, CancellationToken ct)
    {
        var link = await db.Repositories.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        var project = link is null ? null : await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == link.ProjectId, ct);
        return (link, project);
    }

    private static async Task<IResult> Start(Guid id, StartInput? input, ClaimsPrincipal user,
        StudentProjectsDbContext db, AiGitProgressClient ai, CancellationToken ct)
    {
        var (link, project) = await FindLinkAsync(id, db, ct);
        if (link is null || project is null) return Results.NotFound();
        if (!CanStart(project, user)) return Results.Forbid();
        if (!GitHubUrl.TryParse(link.RepositoryUrl, out _, out _))
            return Results.Conflict(new { message = "URL repository đã lưu không hợp lệ." });
        if (!GitProgressEvidencePolicy.IsSha(input?.BaseSha) ||
            !GitProgressEvidencePolicy.IsSha(input?.HeadSha))
            return Results.BadRequest(new { message = "Chọn đủ hai SHA commit 40 ký tự từ danh sách GitHub." });
        var before = input!.BaseSha!.ToLowerInvariant();
        var after = input.HeadSha!.ToLowerInvariant();
        if (before == after) return Results.BadRequest(new { message = "Hai commit phải khác nhau." });
        var analysisKey = ai.AnalysisKey;
        if (!input.Force && input.ResumeRunId is { } resumeId)
        {
            var previous = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(r => r.Id == resumeId &&
                r.ProjectId == project.Id && r.RepositoryLinkId == id && r.BaseSha == before && r.HeadSha == after, ct);
            if (previous is null) return Results.NotFound();
            if (!previous.ModelName.StartsWith(ai.AnalysisKey, StringComparison.Ordinal))
                return Results.Conflict(new { message = "Báo cáo dùng phiên bản phân tích cũ. Bấm Phân tích tiến độ để chạy mới." });
            analysisKey = previous.ModelName;
        }
        var queued = await GitProgressQueue.PrepareAsync(db, project.Id, id, Actor(user), before, after, analysisKey, ct, input.Force);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        {
            db.ChangeTracker.Clear();
            var duplicate = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x =>
                x.RepositoryLinkId == id && x.BaseSha == before && x.HeadSha == after && x.ModelName == queued.Run.ModelName, ct);
            if (duplicate is null) throw;
            db.AuditEntries.Add(MilestoneAssessmentRequests.CreateComparison(duplicate.Id, Actor(user)));
            await db.SaveChangesAsync(ct);
            return Results.Ok(new { duplicate.Id, duplicate.Status, cached = duplicate.Status == "COMPLETED" });
        }
        var run = queued.Run;
        if (!queued.Created) return Results.Ok(new { run.Id, run.Status, cached = run.Status == "COMPLETED" });
        return Results.Accepted($"/api/v1/v11/progress/{run.Id}", new { run.Id, run.Status, cached = false });
    }

    private static async Task<IResult> List(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var (link, project) = await FindLinkAsync(id, db, ct);
        if (link is null || project is null) return Results.NotFound();
        if (!CanRead(project, user)) return Results.Forbid();
        // Deduplicate before the display limit; old model versions must not crowd out other pairs.
        var rows = await db.GitProgressRuns.AsNoTracking().Where(x => x.RepositoryLinkId == id)
            .Select(x => new GitProgressRun { Id = x.Id, ProjectId = x.ProjectId, RepositoryLinkId = x.RepositoryLinkId,
                BaseSha = x.BaseSha, HeadSha = x.HeadSha, ModelName = x.ModelName, Status = x.Status,
                TotalCommits = x.TotalCommits, TotalFiles = x.TotalFiles, CreatedAt = x.CreatedAt, CompletedAt = x.CompletedAt,
                PartialCoverage = x.PartialCoverage, EvidenceJson = x.EvidenceJson, Summary = x.Summary })
            .ToListAsync(ct);
        var runs = GitProgressRunHistory.Latest(rows).Take(40).Select(x => new { x.Id, x.BaseSha, x.HeadSha,
            x.ModelName, x.Status, x.TotalCommits, x.TotalFiles, x.CreatedAt, x.CompletedAt,
            partialCoverage = GitProgressCoverage.IsIncomplete(x),
            diffReadComplete = GitProgressCoverage.SafeDiffReadComplete(GitProgressCoverage.DiagnosticsFor(x)),
            groupingStatus = GitProgressCoverage.DiagnosticsFor(x)?.FeatureReportStatus,
            filteredLines = GitProgressCoverage.DiagnosticsFor(x)?.SkippedLines ?? 0 });
        return Results.Ok(runs);
    }

    private static async Task<IResult> RemoveFailed(Guid id, ClaimsPrincipal user,
        StudentProjectsDbContext db, WeeklyReportsDbContext weekly, CancellationToken ct)
    {
        var existing = await db.GitProgressRuns.AsNoTracking().SingleOrDefaultAsync(r => r.Id == id, ct);
        if (existing is null) return Results.NotFound();
        var project = await db.Projects.AsNoTracking().SingleOrDefaultAsync(p => p.Id == existing.ProjectId, ct);
        if (project is null) return Results.NotFound();
        if (!CanStart(project, user)) return Results.Forbid();
        await using var transaction = db.Database.IsSqlServer() ? await db.Database.BeginTransactionAsync(ct) : null;
        var run = transaction is null
            ? await db.GitProgressRuns.SingleOrDefaultAsync(r => r.Id == id, ct)
            : await db.GitProgressRuns.FromSqlInterpolated(
                $"SELECT * FROM dbo.GitProgressRuns WITH (UPDLOCK, HOLDLOCK) WHERE Id = {id}").SingleOrDefaultAsync(ct);
        if (run is null) return Results.NotFound();
        if (!GitProgressRunHistory.CanRemove(run))
            return Results.Conflict(new { message = "Chỉ được xóa kết quả đã kết thúc. Hãy đợi báo cáo đang chờ hoặc đang chạy xử lý xong." });
        if (await db.MilestoneCriterionAssessments.AnyAsync(a => a.GitProgressRunId == id, ct))
            return Results.Conflict(new { message = "Báo cáo đang được dùng trong lịch sử đánh giá Milestone nên không thể xóa." });
        if (await weekly.Comparisons.AnyAsync(c => c.GitProgressRunId == id, ct))
            return Results.Conflict(new { message = "Kết quả đang được dùng trong Lịch sử đối chiếu Word. Hãy xóa các lượt đối chiếu tham chiếu trước." });
        if (await weekly.Reports.AnyAsync(w => w.GitProgressRunId == id, ct))
            return Results.Conflict(new { message = "Báo cáo tuần đang tham chiếu kết quả Git này nên chưa thể xóa." });
        if (await db.GuidanceSessions.AnyAsync(g => g.GitProgressRunId == id, ct))
            return Results.Conflict(new { message = "Nhật ký hướng dẫn đang tham chiếu kết quả Git này nên chưa thể xóa." });
        // Schedules keep provenance; completed schedule rows must not reference a deleted run.
        if (await db.GitProgressSchedules.AnyAsync(g => g.GitProgressRunId == id || g.SourceRunId == id, ct))
            return Results.Conflict(new { message = "Lịch hẹn phân tích đang tham chiếu kết quả Git này nên chưa thể xóa." });
        db.GitProgressRuns.Remove(run);
        db.AuditEntries.Add(new AuditEntry { ActorUserId = Actor(user), Action = "GIT_PROGRESS_REPORT_REMOVED",
            EntityName = "GitProgressRun", EntityId = id });
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException)
        { return Results.Conflict(new { message = "Báo cáo vừa thay đổi hoặc phát sinh tham chiếu. Tải lại lịch sử rồi thử lại." }); }
        if (transaction is not null) await transaction.CommitAsync(ct);
        return Results.NoContent();
    }

    private static async Task<IResult> Get(Guid id, ClaimsPrincipal user, StudentProjectsDbContext db, CancellationToken ct)
    {
        var run = await db.GitProgressRuns.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (run is null) return Results.NotFound();
        var project = await db.Projects.AsNoTracking().FirstOrDefaultAsync(x => x.Id == run.ProjectId, ct);
        if (project is null) return Results.NotFound();
        if (!CanRead(project, user)) return Results.Forbid();
        var url = await db.Repositories.AsNoTracking().Where(x => x.Id == run.RepositoryLinkId)
            .Select(x => x.RepositoryUrl).FirstOrDefaultAsync(ct);
        return Results.Ok(new { run.Id, run.ProjectId, run.RepositoryLinkId, run.BaseSha, run.HeadSha,
            run.ModelName, run.Status, run.TotalCommits, run.TotalFiles, run.Additions, run.Deletions,
            run.SentFiles, partialCoverage = GitProgressCoverage.IsIncomplete(run),
            summary = GitProgressCoverage.SummaryFor(run), run.FilesJson,
            evidenceJson = GitProgressFeatureReport.RefreshVerification(GitProgressDiagnostics.PublicEvidence(run.EvidenceJson)),
            aiDiagnostics = GitProgressCoverage.DiagnosticsFor(run),
            run.ErrorMessage, run.CreatedAt, run.StartedAt, run.CompletedAt, repositoryUrl = url });
    }
}
