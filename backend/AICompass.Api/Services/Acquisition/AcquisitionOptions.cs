namespace AICompass.Api.Services.Acquisition;

public sealed class AcquisitionOptions
{
    public const string SectionName = "Acquisition";

    public TimeSpan PollInterval { get; set; } = TimeSpan.FromSeconds(10);

    public int MaxConcurrentJobs { get; set; } = 2;

    public int MaxConcurrentUrlsPerJob { get; set; } = 4;

    public TimeSpan PerHostMinDelay { get; set; } = TimeSpan.FromMilliseconds(250);

    public TimeSpan ProcessingLease { get; set; } = TimeSpan.FromMinutes(5);

    public int MaximumAttempts { get; set; } = 3;

    public TimeSpan InitialRetryDelay { get; set; } = TimeSpan.FromSeconds(15);

    public TimeSpan MaximumRetryDelay { get; set; } = TimeSpan.FromMinutes(5);

    public TimeSpan HttpRequestTimeout { get; set; } = TimeSpan.FromSeconds(15);

    public int MaxRedirects { get; set; } = 5;

    public int MaxHtmlResponseBytes { get; set; } = 2 * 1024 * 1024;

    public int MaxFeedOrDatasetResponseBytes { get; set; } = 5 * 1024 * 1024;

    public int MaxUrlsPerJob { get; set; } = 500;

    public int MaxBulkSubmitUrls { get; set; } = 200;

    public string UserAgent { get; set; } = "AICompassBot/1.0 (+https://aicompass.local)";

    public string? GitHubApiToken { get; set; }
}
