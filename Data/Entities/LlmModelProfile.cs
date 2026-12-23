namespace App.Data.Entities;

public sealed class LlmModelProfile : IAuditable
{
    public Guid Id { get; set; } = Guid.NewGuid();

    public Guid ModelConfigurationId { get; set; }

    public string Name { get; set; } = string.Empty;

    public string Summary { get; set; } = string.Empty;

    public bool EnableThinking { get; set; }

    public double? Temperature { get; set; }

    public double? TopP { get; set; }

    public int? TopK { get; set; }

    public int ContextWindowTokens { get; set; } = 8192;

    public int RequestTimeoutSeconds { get; set; } = 120;

    public string NotesJson { get; set; } = "[]";

    public bool IsDefault { get; set; }

    public DateTimeOffset CreatedAt { get; set; }

    public string CreatedBy { get; set; } = "System";

    public DateTimeOffset ModifiedAt { get; set; }

    public string ModifiedBy { get; set; } = "System";

    public LlmModelConfiguration ModelConfiguration { get; set; } = null!;
}
