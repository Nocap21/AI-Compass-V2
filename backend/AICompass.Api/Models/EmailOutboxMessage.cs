namespace AICompass.Api.Models;

public enum EmailOutboxStatus
{
    Pending = 0,
    Processing = 1,
    Sent = 2,
    Failed = 3,
}

public sealed class EmailOutboxMessage
{
    public Guid Id { get; set; }
    public string Recipient { get; set; } = string.Empty;
    public string MessageType { get; set; } = string.Empty;
    public string ProtectedPayload { get; set; } = string.Empty;
    public EmailOutboxStatus Status { get; set; }
    public int AttemptCount { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
    public DateTimeOffset NextAttemptAt { get; set; }
    public string? LastErrorSummary { get; set; }
    public DateTimeOffset? SentAt { get; set; }
    public DateTimeOffset? CompletedAt { get; set; }
    public DateTimeOffset? ProcessingStartedAt { get; set; }
    public Guid? ClaimId { get; set; }
}
