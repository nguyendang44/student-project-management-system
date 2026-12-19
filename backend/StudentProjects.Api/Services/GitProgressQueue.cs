using Microsoft.EntityFrameworkCore;
using StudentProjects.Domain.Entities;
using StudentProjects.Infrastructure.Persistence;
namespace StudentProjects.Api.Services;

public static class GitProgressQueue
{
    // Caller saves this run and its request atomically with any scheduling metadata.
    public static async Task<(GitProgressRun Run, bool Created)> PrepareAsync(StudentProjectsDbContext db,
        Guid projectId, Guid repositoryId, Guid actor, string before, string after, string model, CancellationToken ct, bool force = false)
    {
        if (force)
        {
            // Manual analysis creates an immutable new run, preserving old reports
            // and the run IDs referenced by saved Word comparisons.
            var pending = await db.GitProgressRuns.FirstOrDefaultAsync(r => r.RepositoryLinkId == repositoryId &&
                r.BaseSha == before && r.HeadSha == after && (r.Status == "PENDING" || r.Status == "RUNNING") &&
                (r.ModelName == model || r.ModelName.StartsWith(model + "|run:")), ct);
            if (pending is not null) return (pending, false);
            model += "|run:" + Guid.NewGuid().ToString("N");
        }
        var run = await db.GitProgressRuns.FirstOrDefaultAsync(r => r.RepositoryLinkId == repositoryId &&
            r.BaseSha == before && r.HeadSha == after && r.ModelName == model, ct);
        var created = run is null;
        if (run is null) {
            run = new GitProgressRun { ProjectId = projectId, RepositoryLinkId = repositoryId,
                RequestedByUserId = actor, BaseSha = before, HeadSha = after, ModelName = model };
            db.GitProgressRuns.Add(run);
        } else {
            var diagnostics = GitProgressDiagnostics.Read(run.EvidenceJson);
            if (run.Status == "FAILED" || run.Status == "COMPLETED" &&
                (diagnostics?.AnalysisStatus is "timeout" or "connection-error" or "invalid-response" || GitProgressCoverage.IsIncomplete(run))) {
                run.Status = "PENDING"; run.StartedAt = null; run.CompletedAt = null; run.ErrorMessage = null;
            }
        }
        db.AuditEntries.Add(MilestoneAssessmentRequests.CreateComparison(run.Id, actor));
        return (run, created);
    }
}
