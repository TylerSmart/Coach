using App.Core.Ai;

namespace App.Data.Entities;

public sealed class CoachAiJob : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public CoachAiJobType JobType { get; set; }

    public CoachLlmWorkflow Workflow { get; set; }

    public CoachAiJobStatus Status { get; set; } = CoachAiJobStatus.Queued;

    public string InputJson { get; set; } = "{}";

    public string? ResultJson { get; set; }

    public Guid? ResultEntityId { get; set; }

    public int AttemptCount { get; set; }

    public int MaxAttempts { get; set; } = 6;

    public DateTimeOffset? NextRetryAt { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset? StartedAt { get; set; }

    public DateTimeOffset? CompletedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;
}
