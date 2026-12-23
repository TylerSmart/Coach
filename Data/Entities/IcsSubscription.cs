namespace App.Data.Entities;

public sealed class IcsSubscription : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid UserId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string EncryptedUrl { get; set; } = string.Empty;

    public string UrlHostPreview { get; set; } = string.Empty;

    public string ColorToken { get; set; } = "secondary";

    public bool IsEnabled { get; set; } = true;

    public bool IncludeInDefaultConflicts { get; set; } = true;

    public DateTimeOffset? LastSyncedAtUtc { get; set; }

    public string? LastError { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public User User { get; set; } = null!;
}
