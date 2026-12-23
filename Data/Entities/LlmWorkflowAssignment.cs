using App.Core.Ai;

namespace App.Data.Entities;

public sealed class LlmWorkflowAssignment : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public CoachLlmWorkflow Workflow { get; set; }

    public Guid? ProfileId { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public LlmModelProfile? Profile { get; set; }
}
