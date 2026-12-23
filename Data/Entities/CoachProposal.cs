using App.Core.Ai;

namespace App.Data.Entities;

public sealed class CoachProposal : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public CoachProposalType Type { get; set; }

    public CoachProposalStatus Status { get; set; } = CoachProposalStatus.Pending;

    public string Title { get; set; } = string.Empty;

    public string Rationale { get; set; } = string.Empty;

    public string PayloadJson { get; set; } = "{}";

    public Guid? SourceBriefId { get; set; }

    public Guid? SourceMessageId { get; set; }

    public DateTimeOffset? RespondedAt { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public WeeklyCoachingBrief? SourceBrief { get; set; }

    public CoachMessage? SourceMessage { get; set; }
}
