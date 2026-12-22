namespace AICompass.Api.Email;

public sealed class EmailOutboxOptions
{
    public const string SectionName = "EmailOutbox";
    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(5);
    public int BatchSize { get; set; } = 10;
    public int MaximumAttempts { get; set; } = 5;
    public TimeSpan InitialRetryDelay { get; set; } = TimeSpan.FromSeconds(30);
    public TimeSpan MaximumRetryDelay { get; set; } = TimeSpan.FromHours(1);
    public TimeSpan ProcessingLease { get; set; } = TimeSpan.FromMinutes(5);
    public TimeSpan DeliveryTimeout { get; set; } = TimeSpan.FromMinutes(2);
}
