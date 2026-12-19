namespace StudentProjects.Api.Services;

public static class GitProgressCoverage
{
    public const string IncompleteMessage = WordScopeWarning;

    public static bool IsIncomplete(ProgressReportDiagnostics? d, bool partialCoverage = false) =>
        (d?.GitSourcePartialCoverage ?? partialCoverage) || d is not null && (
            d.CoverageStatus is "partial" or "no-readable-patch" ||
            d.AnalysisStatus is "timeout" or "connection-error" or "invalid-response" ||
            d.FeatureReportStatus is "error" or "grouping-incomplete" ||
            d.MissingPatchFiles > 0 || d.TruncatedBatches > 0 ||
            d.FailedBatches > 0 || d.FeatureEvidenceOmitted > 0 ||
            d.PlannedBatches > d.CompletedBatches || d.EligibleFiles > d.FullyAnalyzedFiles);
    public const string CompleteScopeMessage = "Đã hoàn tất trong phạm vi dữ liệu được phép đọc";
    public static string FilteredLinesMessage(int count) =>
        $"Đã lọc {count} dòng vì an toàn hoặc độ dài; các dòng này không được gửi AI hoặc dùng làm bằng chứng. Việc lọc không phải lượt phân tích còn chờ.";

    // v5.5 persisted one flag for both source/API truncation and intentionally
    // filtered lines. Recover only reports with the known worker summary and
    // explicit complete counters; unknown historical shapes stay conservative.
    public static ProgressReportDiagnostics? DiagnosticsFor(StudentProjects.Domain.Entities.GitProgressRun run)
    {
        var d = GitProgressDiagnostics.Read(run.EvidenceJson);
        if (d is null || d.SkippedLines <= 0) return d;
        if (d.GitSourcePartialCoverage is null &&
            run.ModelName.Contains("|gp-web-v5.5", StringComparison.Ordinal) &&
            run.Summary.StartsWith("GitHub trả về ", StringComparison.Ordinal) &&
            run.Summary.Contains(" Phạm vi AI: ", StringComparison.Ordinal))
            d = d with { GitSourcePartialCoverage = run.Summary.Contains(
                "Danh sách file GitHub trả về có thể chưa đầy đủ do giới hạn API.", StringComparison.Ordinal) };
        if (d.GitSourcePartialCoverage is not null && d.CoverageStatus == "partial" &&
            d.EligibleFiles > 0 && d.FullyAnalyzedFiles == d.EligibleFiles &&
            d.PlannedBatches > 0 && d.CompletedBatches == d.PlannedBatches &&
            d.MissingPatchFiles == 0 && d.TruncatedBatches == 0 && d.FailedBatches == 0)
            d = d with { CoverageStatus = "complete" };
        return d;
    }

    public static bool IsIncomplete(StudentProjects.Domain.Entities.GitProgressRun run) =>
        IsIncomplete(DiagnosticsFor(run), run.PartialCoverage);

    public static bool SafeDiffReadComplete(ProgressReportDiagnostics? d) => d is not null &&
        d.CoverageStatus == "complete" && d.AnalysisStatus == "available" && d.PlannedBatches > 0 &&
        d.CompletedBatches == d.PlannedBatches && d.FullyAnalyzedFiles == d.EligibleFiles &&
        d.MissingPatchFiles == 0 && d.FailedBatches == 0 && d.TruncatedBatches == 0;

    public static string SummaryFor(StudentProjects.Domain.Entities.GitProgressRun run)
    {
        var summary = run.Summary.Replace("chưa dùng báo cáo này để tính tỷ lệ Word.",
            "Đối chiếu Word chỉ dựa trên bằng chứng hợp lệ hiện có.", StringComparison.Ordinal);
        var d = DiagnosticsFor(run);
        if (d is null || d.SkippedLines <= 0 || !SafeDiffReadComplete(d)) return summary;
        summary = summary.Replace($" Chưa đầy đủ: 0 file thiếu patch, {d.SkippedLines} dòng bị ẩn do an toàn/độ dài, 0 đoạn vượt giới hạn, 0 lượt chưa hoàn tất.", "", StringComparison.Ordinal);
        if (!IsIncomplete(d, run.PartialCoverage)) foreach (var message in new[] {
            " PHÂN TÍCH CHƯA ĐẦY ĐỦ: đối chiếu Word chỉ dựa trên bằng chứng hợp lệ hiện có. Các phần đã đọc được giữ lại.",
            " PHÂN TÍCH CHƯA ĐẦY ĐỦ: Đối chiếu Word chỉ dựa trên bằng chứng hợp lệ hiện có. Các phần đã đọc được giữ lại." })
            summary = summary.Replace(message, "", StringComparison.Ordinal);
        if (!summary.Contains("Đã lọc ", StringComparison.Ordinal))
            summary += " " + FilteredLinesMessage(d.SkippedLines);
        return summary;
    }
    public const string WordScopeWarning = "Phân tích Git chưa đầy đủ. Đối chiếu sử dụng các bằng chứng Git hợp lệ hiện có; tỷ lệ chỉ phản ánh phạm vi này.";
    public const string NoWordEvidence = "Báo cáo Git đã chọn chưa có bằng chứng hợp lệ để đối chiếu Word.";

    public static bool HasWordEvidence(string evidenceJson)
    {
        try { return GitProgressWordComparison.ReadEvidence(evidenceJson, complete: true).Count > 0; }
        catch (Exception e) when (e is System.Text.Json.JsonException or InvalidOperationException or InvalidDataException) { return false; }
    }

    public static WordComparisonResult AnnotateWord(WordComparisonResult result, StudentProjects.Domain.Entities.GitProgressRun run) =>
        result with { GitCoverageWarning = IsIncomplete(run) ? WordScopeWarning : null };

}
