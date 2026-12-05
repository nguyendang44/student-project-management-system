namespace StudentProjects.Domain.Entities;

/// <summary>A persisted, one-time project/repository check. The baseline is resolved when due.</summary>
public sealed class GitProgressSchedule
{
    public Guid Id { get; set; } = Guid.NewGuid();
    public Guid ProjectId { get; set; }
    public Guid RepositoryLinkId { get; set; }
    public Guid RequestedByUserId { get; set; }
    public DateTimeOffset ScheduledAt { get; set; }
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.UtcNow;
    public string Mode { get; set; } = "ONCE";
    public int IntervalMinutes { get; set; }
    public DateTimeOffset? LastCheckedAt { get; set; }
    public string LastOutcome { get; set; } = "";
    public string Status { get; set; } = "PENDING";
    public Guid? SourceRunId { get; set; }
    public Guid? GitProgressRunId { get; set; }
    public string BaseSha { get; set; } = "";
    public string HeadSha { get; set; } = "";
    public string Branch { get; set; } = "";
    public string Message { get; set; } = "";
    public DateTimeOffset? FinishedAt { get; set; }
    public DateTimeOffset? LeaseUntil { get; set; }
    public Guid ConcurrencyStamp { get; set; } = Guid.NewGuid();
}
