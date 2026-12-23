namespace AICompass.Api.Models.Enums;

public enum AcquisitionJobType
{
    BulkUrls = 0,
    RssFeed = 1,
    Sitemap = 2,
    GitHubDataset = 3,
}

public enum AcquisitionTriggerType
{
    Manual = 0,
    Scheduled = 1,
}

public enum AcquisitionJobStatus
{
    Pending = 0,
    Processing = 1,
    Completed = 2,
    CompletedWithErrors = 3,
    Failed = 4,
    Cancelled = 5,
}

public enum AcquisitionItemOutcome
{
    Pending = 0,
    Created = 1,
    Duplicate = 2,
    ValidationFailed = 3,
    FetchFailed = 4,
    Skipped = 5,
}
