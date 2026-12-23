namespace App.Data.Entities;

public sealed class CoachMessage : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public Guid ConversationId { get; set; }

    public string Role { get; set; } = "user";

    public string Content { get; set; } = string.Empty;

    public bool UsedFallback { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;

    public CoachConversation Conversation { get; set; } = null!;

    public ICollection<CoachProposal> Proposals { get; set; } = new List<CoachProposal>();
}
