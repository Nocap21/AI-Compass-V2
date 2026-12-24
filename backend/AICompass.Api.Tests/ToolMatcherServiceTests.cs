using System.Text.Json;
using AICompass.Api.Contracts;
using AICompass.Api.Controllers;
using AICompass.Api.Data;
using AICompass.Api.Services.Matching;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.RateLimiting;
using Microsoft.EntityFrameworkCore;
using Xunit;

namespace AICompass.Api.Tests;

public sealed class ToolMatcherServiceTests
{
    private readonly ToolMatcherService matcher = new();

    private static ToolMatchCandidate CreateCandidate(
        int id,
        string name,
        string shortDescription,
        string? description = null,
        PublicCategoryDto? category = null,
        IReadOnlyList<ToolMatchUseCaseInfo>? useCases = null,
        DateTimeOffset? publishedAt = null,
        DateTimeOffset? createdAt = null) =>
        new(
            id,
            name,
            name.ToLowerInvariant().Replace(' ', '-'),
            shortDescription,
            description,
            $"https://{name.ToLowerInvariant().Replace(' ', '-')}.example.test/",
            null,
            category,
            useCases ?? [],
            publishedAt,
            createdAt ?? new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));

    [Fact]
    public void Match_NormalizesCasePunctuationDiacriticsAndStopwords()
    {
        var candidates = new[]
        {
            CreateCandidate(
                1,
                "Resume Polisher",
                "Write professional emails and polish resume drafts quickly."),
        };

        var response = matcher.Match(
            "  I NEED an AI tool to help me WRITE professional e-mails & résumé drafts!! ",
            candidates);

        var item = Assert.Single(response.Items);
        Assert.Equal("Resume Polisher", item.Name);
        Assert.Contains(item.MatchReasons, reason => reason.Contains("Description highlights:", StringComparison.Ordinal));
    }

    [Fact]
    public void Match_RejectsGenericOrConversationalOnlyQueries()
    {
        var candidates = new[]
        {
            CreateCandidate(1, "General Assistant", "AI tool platform to help solve problems and tasks."),
        };

        var response = matcher.Match("I need an AI tool to help me solve problems and tasks", candidates);

        Assert.Empty(response.Items);
    }

    [Fact]
    public void Match_RejectsWeakSingleStemDescriptionOnlyHitBelowThreshold()
    {
        var candidates = new[]
        {
            CreateCandidate(
                1,
                "Video Studio",
                "Create studio-quality videos with timelines.",
                "Includes a basic script exporter."),
        };

        // "scripting" -> stem "script" only matches once in Description (weight 2 < threshold 6)
        var response = matcher.Match("scripting", candidates);

        Assert.Empty(response.Items);
    }

    [Fact]
    public void Match_WeightsToolUseCasesHigherThanDescriptionOnlyMatch()
    {
        var writingUseCase = new ToolMatchUseCaseInfo("Writing", "writing", "Draft, edit, and polish text.");
        var useCaseTool = CreateCandidate(
            1,
            "Alpha Writer",
            "Drafts clear communications for teams.",
            useCases: [writingUseCase]);
        var descriptionOnlyTool = CreateCandidate(
            2,
            "Beta Notes",
            "A general assistant for writing.",
            description: "Supports writing workflows.");

        var response = matcher.Match("writing", [descriptionOnlyTool, useCaseTool]);

        Assert.Equal(2, response.Items.Count);
        Assert.Equal("Alpha Writer", response.Items[0].Name);
        Assert.Contains("Writing", response.Items[0].MatchedUseCases);
        Assert.Contains("Matches use case: Writing", response.Items[0].MatchReasons);
    }

    [Fact]
    public void Match_MatchesShortDescriptionAndDescriptionWithoutUseCases()
    {
        var candidates = new[]
        {
            CreateCandidate(
                1,
                "DocuBrief",
                "Summarize documents and extract key takeaways in seconds.",
                "Designed for long PDFs, meeting notes, and executive briefs."),
        };

        var response = matcher.Match("summarize documents", candidates);

        var item = Assert.Single(response.Items);
        Assert.Equal("DocuBrief", item.Name);
        Assert.Empty(item.MatchedUseCases);
        Assert.Contains(item.MatchReasons, r => r.StartsWith("Description highlights:", StringComparison.Ordinal));
    }

    [Fact]
    public void Match_MatchesActiveCategoryNameAndDescription()
    {
        var codingCategory = new PublicCategoryDto(5, "Coding Assistants", "coding-assistants", "Software engineering and debugging.");
        var candidates = new[]
        {
            CreateCandidate(1, "DevMate", "Editor companion.", category: codingCategory),
        };

        var response = matcher.Match("debugging software", candidates);

        var item = Assert.Single(response.Items);
        Assert.Equal("DevMate", item.Name);
        Assert.Contains("Category: Coding Assistants", item.MatchReasons);
    }

    [Fact]
    public void Match_RewardsMultiAspectCoverageOverSingleKeywordMatch()
    {
        var multiAspectTool = CreateCandidate(
            1,
            "InboxBrief",
            "Write professional emails and summarize documents effortlessly.");
        var singleAspectTool = CreateCandidate(
            2,
            "MailCraft",
            "Write professional emails with templates and tone controls.");

        var response = matcher.Match(
            "I need an AI tool to help me write professional emails and summarize documents.",
            [singleAspectTool, multiAspectTool]);

        Assert.Equal(2, response.Items.Count);
        Assert.Equal("InboxBrief", response.Items[0].Name);
        Assert.Equal("MailCraft", response.Items[1].Name);
    }

    [Fact]
    public void Match_DoesNotInflateScoreFromRepeatedKeywords()
    {
        var spammyTool = CreateCandidate(
            1,
            "Email Spam",
            "Manage inbox.",
            "email email email email email email email email email email");
        var balancedTool = CreateCandidate(
            2,
            "ClearMail",
            "Write professional emails and summarize documents.");

        var response = matcher.Match("write emails and summarize documents", [spammyTool, balancedTool]);

        Assert.Equal(2, response.Items.Count);
        Assert.Equal("ClearMail", response.Items[0].Name);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(5)]
    public void Match_ReturnsAtMostThreeQualifyingToolsWithoutPadding(int qualifyingCount)
    {
        var candidates = new List<ToolMatchCandidate>();
        for (var i = 1; i <= qualifyingCount; i++)
        {
            candidates.Add(CreateCandidate(
                i,
                $"Email Tool {i}",
                "Write professional emails fast.",
                publishedAt: new DateTimeOffset(2026, 12, i, 0, 0, 0, TimeSpan.Zero)));
        }

        // Unrelated tools that must never be pulled in to pad results to 3.
        candidates.Add(CreateCandidate(100, "PixelMaker", "Generate 3D art and textures."));
        candidates.Add(CreateCandidate(101, "AudioMix", "Master podcasts and music tracks."));

        var response = matcher.Match("write professional emails", candidates);

        var expectedCount = Math.Min(3, qualifyingCount);
        Assert.Equal(expectedCount, response.Items.Count);
        Assert.DoesNotContain(response.Items, item => item.Id >= 100);
    }

    [Fact]
    public void Match_AppliesDeterministicTieBreaking()
    {
        var older = CreateCandidate(
            1,
            "Beta Mail",
            "Write emails.",
            publishedAt: new DateTimeOffset(2026, 12, 1, 0, 0, 0, TimeSpan.Zero));
        var newer = CreateCandidate(
            2,
            "Zeta Mail",
            "Write emails.",
            publishedAt: new DateTimeOffset(2026, 12, 10, 0, 0, 0, TimeSpan.Zero));

        var response = matcher.Match("write emails", [older, newer]);

        Assert.Equal(2, response.Items.Count);
        Assert.Equal("Zeta Mail", response.Items[0].Name);
        Assert.Equal("Beta Mail", response.Items[1].Name);
    }

    [Fact]
    public void MatchResponse_DoesNotExposeAnyScorePropertyInTypeOrJson()
    {
        Assert.Null(typeof(MatchedAiToolDto).GetProperty("Score"));
        Assert.Null(typeof(ToolMatchResponse).GetProperty("Score"));

        var response = matcher.Match(
            "write emails",
            [CreateCandidate(1, "MailPro", "Write professional emails.")]);

        var json = JsonSerializer.Serialize(response, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.DoesNotContain("\"score\"", json, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ToolsController_Match_IsAnonymousRateLimitedAndValidatesInput()
    {
        var method = typeof(ToolsController).GetMethod(nameof(ToolsController.Match))!;
        Assert.NotNull(method.GetCustomAttributes(typeof(AllowAnonymousAttribute), inherit: true).SingleOrDefault());
        var rateLimitAttr = Assert.Single(method.GetCustomAttributes(typeof(EnableRateLimitingAttribute), inherit: true)
            .Cast<EnableRateLimitingAttribute>());
        Assert.Equal("ToolMatchAttempts", rateLimitAttr.PolicyName);

        var options = new DbContextOptionsBuilder<AICompassDbContext>()
            .UseSqlServer("Server=.;Database=Unused;Trusted_Connection=True;")
            .Options;
        await using var dbContext = new AICompassDbContext(options);
        var controller = new ToolsController(dbContext, new ToolMatchCatalogService(dbContext, matcher))
        {
            ControllerContext = new ControllerContext
            {
                HttpContext = new DefaultHttpContext(),
            },
        };

        var shortResult = await controller.Match(new ToolMatchRequest { Query = "  ab  " }, CancellationToken.None);
        var objectResult = Assert.IsType<ObjectResult>(shortResult.Result);
        var problem = Assert.IsType<ValidationProblemDetails>(objectResult.Value);
        Assert.True(problem.Errors.ContainsKey(nameof(ToolMatchRequest.Query)));
    }
}
