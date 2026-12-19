using StudentProjects.Domain.Common;
namespace StudentProjects.Domain.Entities;
// Commentary is independent of scoring assessments and never overrides an AI/GV outcome.
public sealed class MilestoneCriterionComment : Entity
{
    public Guid CriterionId { get; set; }
    public Guid ActorUserId { get; set; }
    public string ActorName { get; set; } = "";
    public string Text { get; set; } = "";
}
