using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class ToolMatchIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task MatchEndpoint_IsPublic_ExcludesUnpublishedAndInactiveCategories_AndReturnsUpToThreeExplainedMatches()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        var marker = $"match-it-{Guid.NewGuid():N}";
        var seeded = await SeedCatalogAsync(marker);

        using var client = helpers.CreateStatelessHttpsClient();

        // Personalized recommendations must remain protected.
        using (var personalized = await client.GetAsync("/api/recommendations"))
        {
            Assert.Equal(HttpStatusCode.Unauthorized, personalized.StatusCode);
        }

        // Valid multi-aspect prompt from anonymous caller -> 200 OK, <= 3 results, no score field.
        using var response = await client.PostAsJsonAsync("/api/tools/match", new
        {
            query = $"I need an AI tool to help me write professional emails and summarize documents {marker}.",
        });

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        var rawJson = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("\"score\"", rawJson, StringComparison.OrdinalIgnoreCase);

        var body = JsonSerializer.Deserialize<ToolMatchResponse>(rawJson, new JsonSerializerOptions(JsonSerializerDefaults.Web));
        Assert.NotNull(body);
        Assert.InRange(body.Items.Count, 1, 3);

        // Top match should be the published tool that covers both emails + summarize documents + Writing use case.
        Assert.Equal(seeded.TopMatchSlug, body.Items[0].Slug);
        Assert.NotEmpty(body.Items[0].MatchReasons);

        // Must exclude unpublished, unapproved, and unverified tools.
        Assert.DoesNotContain(body.Items, item =>
            item.Slug == seeded.UnpublishedSlug ||
            item.Slug == seeded.UnapprovedSlug ||
            item.Slug == seeded.UnverifiedSlug);

        // Tool in inactive category can still match on its own description, but inactive category must not appear.
        var inactiveCatMatch = body.Items.FirstOrDefault(item => item.Slug == seeded.InactiveCategoryToolSlug);
        if (inactiveCatMatch is not null)
        {
            Assert.Null(inactiveCatMatch.Category);
            Assert.DoesNotContain(inactiveCatMatch.MatchReasons, r => r.StartsWith("Category:", StringComparison.Ordinal));
        }

        // Unmatched prompt returns empty items (never forced to 3).
        using var emptyResponse = await client.PostAsJsonAsync("/api/tools/match", new
        {
            query = $"quantum underwater basket weaving {Guid.NewGuid():N}",
        });
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        var emptyBody = await emptyResponse.Content.ReadFromJsonAsync<ToolMatchResponse>();
        Assert.NotNull(emptyBody);
        Assert.Empty(emptyBody.Items);
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("ab")]
    [InlineData("  a  ")]
    public async Task MatchEndpoint_RejectsInvalidQueriesWith400(string invalidQuery)
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();
        using var response = await client.PostAsJsonAsync("/api/tools/match", new { query = invalidQuery });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    [Fact]
    public async Task MatchEndpoint_RejectsOverlongQueryWith400()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();
        using var response = await client.PostAsJsonAsync("/api/tools/match", new { query = new string('a', 501) });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
    }

    private async Task<(
        string TopMatchSlug,
        string WithoutUseCasesSlug,
        string InactiveCategoryToolSlug,
        string UnpublishedSlug,
        string UnapprovedSlug,
        string UnverifiedSlug)> SeedCatalogAsync(string marker)
    {
        using var scope = fixture.Factory!.Services.CreateScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();

        var activeWritingCategory = new Category
        {
            Name = $"Writing & Editing {marker}",
            Slug = $"writing-editing-{marker}",
            Description = "Tools for professional emails and document drafting.",
            IsActive = true,
        };
        var inactiveCategory = new Category
        {
            Name = $"Retired Email Category {marker}",
            Slug = $"retired-email-{marker}",
            Description = "Inactive category that must not be used.",
            IsActive = false,
        };

        var topMatch = new AiTool
        {
            Name = $"CompassWriter {marker}",
            Slug = $"compass-writer-{marker}",
            ShortDescription = $"Write professional emails and summarize documents with {marker}.",
            Description = "Drafts clear business emails and summarizes long PDFs and reports.",
            OfficialUrl = $"https://compass-writer-{marker}.integration.test/",
            Category = activeWritingCategory,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
            PublishedAt = DateTimeOffset.UtcNow,
        };

        var withoutUseCases = new AiTool
        {
            Name = $"BriefHelper {marker}",
            Slug = $"brief-helper-{marker}",
            ShortDescription = $"Summarize documents quickly for {marker}.",
            OfficialUrl = $"https://brief-helper-{marker}.integration.test/",
            Category = activeWritingCategory,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
            PublishedAt = DateTimeOffset.UtcNow.AddMinutes(-5),
        };

        var inactiveCategoryTool = new AiTool
        {
            Name = $"SilentMail {marker}",
            Slug = $"silent-mail-{marker}",
            ShortDescription = $"Write emails for {marker}.",
            OfficialUrl = $"https://silent-mail-{marker}.integration.test/",
            Category = inactiveCategory,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true,
            PublishedAt = DateTimeOffset.UtcNow.AddMinutes(-10),
        };

        var unpublished = new AiTool
        {
            Name = $"DraftUnpublished {marker}",
            Slug = $"draft-unpublished-{marker}",
            ShortDescription = $"Write professional emails and summarize documents {marker}.",
            OfficialUrl = $"https://draft-unpublished-{marker}.integration.test/",
            Category = activeWritingCategory,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = false,
        };

        var unapproved = new AiTool
        {
            Name = $"DraftUnapproved {marker}",
            Slug = $"draft-unapproved-{marker}",
            ShortDescription = $"Write professional emails and summarize documents {marker}.",
            OfficialUrl = $"https://draft-unapproved-{marker}.integration.test/",
            Category = activeWritingCategory,
            VerificationStatus = VerificationStatus.Verified,
            ApprovalStatus = ApprovalStatus.Pending,
            IsPublished = false,
        };

        var unverified = new AiTool
        {
            Name = $"DraftUnverified {marker}",
            Slug = $"draft-unverified-{marker}",
            ShortDescription = $"Write professional emails and summarize documents {marker}.",
            OfficialUrl = $"https://draft-unverified-{marker}.integration.test/",
            Category = activeWritingCategory,
            VerificationStatus = VerificationStatus.Pending,
            ApprovalStatus = ApprovalStatus.Pending,
            IsPublished = false,
        };

        db.Categories.AddRange(activeWritingCategory, inactiveCategory);
        db.AiTools.AddRange(topMatch, withoutUseCases, inactiveCategoryTool, unpublished, unapproved, unverified);
        await db.SaveChangesAsync();

        // Associate seeded UseCase 8 ("Writing") with topMatch.
        db.ToolUseCases.Add(new ToolUseCase { AiToolId = topMatch.Id, UseCaseId = 8 });
        await db.SaveChangesAsync();

        return (
            topMatch.Slug,
            withoutUseCases.Slug,
            inactiveCategoryTool.Slug,
            unpublished.Slug,
            unapproved.Slug,
            unverified.Slug);
    }
}
