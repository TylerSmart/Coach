namespace App.Data.Entities;

public sealed class WeeklyCoachingBrief : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public DateOnly WeekStartDate { get; set; }

    public DateOnly WeekEndDate { get; set; }

    public string SummaryMarkdown { get; set; } = string.Empty;

    public string HighlightsJson { get; set; } = "[]";

    public string FrictionInsightsJson { get; set; } = "[]";

    public bool UsedFallback { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public ICollection<CoachProposal> Proposals { get; set; } = new List<CoachProposal>();
}
