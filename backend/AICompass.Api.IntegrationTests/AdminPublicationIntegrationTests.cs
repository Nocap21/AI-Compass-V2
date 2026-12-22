using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AdminPublicationIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task PublicationActionsEnforceEligibilityAndPublicVisibility()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using (var anonymous = await PublishAsync(client, 1))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var userToken = fixture.Factory!.CreateAccessTokenForTests(user, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
        using (var forbidden = await PublishAsync(client, 1))
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory.CreateAccessTokenForTests(admin, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var marker = $"Publication {Guid.NewGuid():N}";
        var ready = NewTool(marker + " ready", VerificationStatus.Verified, ApprovalStatus.Approved);
        var pendingVerification = NewTool(marker + " pending verification", VerificationStatus.Pending, ApprovalStatus.Approved);
        var rejectedVerification = NewTool(marker + " rejected verification", VerificationStatus.Rejected, ApprovalStatus.Approved);
        var pendingApproval = NewTool(marker + " pending approval", VerificationStatus.Verified, ApprovalStatus.Pending);
        var rejectedApproval = NewTool(marker + " rejected approval", VerificationStatus.Verified, ApprovalStatus.Rejected);
        var alreadyPublished = NewTool(marker + " published", VerificationStatus.Verified, ApprovalStatus.Approved, true);
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.AiTools.AddRange(ready, pendingVerification, rejectedVerification, pendingApproval, rejectedApproval, alreadyPublished);
            await db.SaveChangesAsync();
        }

        using (var missing = await PublishAsync(client, int.MaxValue))
            Assert.Equal(HttpStatusCode.NotFound, missing.StatusCode);

        var published = await ActionToolAsync(client, ready.Id, "publish");
        Assert.True(published.IsPublished);
        Assert.NotNull(published.PublishedAt);
        Assert.Equal("Verified", published.VerificationStatus);
        Assert.Equal("Approved", published.ApprovalStatus);
        using (var duplicate = await PublishAsync(client, ready.Id))
            Assert.Equal(HttpStatusCode.Conflict, duplicate.StatusCode);
        foreach (var ineligible in new[] { pendingVerification, rejectedVerification, pendingApproval, rejectedApproval })
        {
            using var rejected = await PublishAsync(client, ineligible.Id);
            Assert.Equal(HttpStatusCode.Conflict, rejected.StatusCode);
        }
        using (var duplicateExisting = await PublishAsync(client, alreadyPublished.Id))
            Assert.Equal(HttpStatusCode.Conflict, duplicateExisting.StatusCode);

        var initialTimestamp = published.PublishedAt;
        var unpublished = await ActionToolAsync(client, ready.Id, "unpublish");
        Assert.False(unpublished.IsPublished);
        Assert.Null(unpublished.PublishedAt);
        Assert.Equal("Verified", unpublished.VerificationStatus);
        Assert.Equal("Approved", unpublished.ApprovalStatus);
        var republished = await ActionToolAsync(client, ready.Id, "publish");
        Assert.True(republished.IsPublished);
        Assert.NotNull(republished.PublishedAt);
        Assert.NotEqual(initialTimestamp, republished.PublishedAt);

        using (var listResponse = await client.GetAsync($"/api/tools?search={Uri.EscapeDataString(marker)}"))
        {
            Assert.Equal(HttpStatusCode.OK, listResponse.StatusCode);
            var list = await listResponse.Content.ReadFromJsonAsync<PagedResponse<PublicAiToolListItemDto>>();
            Assert.NotNull(list);
            Assert.Contains(list.Items, item => item.Slug == ready.Slug);
            Assert.Contains(list.Items, item => item.Slug == alreadyPublished.Slug);
            Assert.DoesNotContain(list.Items, item => item.Slug == pendingVerification.Slug);
            Assert.DoesNotContain(list.Items, item => item.Slug == rejectedVerification.Slug);
            Assert.DoesNotContain(list.Items, item => item.Slug == pendingApproval.Slug);
            Assert.DoesNotContain(list.Items, item => item.Slug == rejectedApproval.Slug);
        }
        using var detail = await client.GetAsync($"/api/tools/{ready.Slug}");
        Assert.Equal(HttpStatusCode.OK, detail.StatusCode);
        using var hiddenDetail = await client.GetAsync($"/api/tools/{pendingVerification.Slug}");
        Assert.Equal(HttpStatusCode.NotFound, hiddenDetail.StatusCode);
    }

    private static AiTool NewTool(string name, VerificationStatus verification, ApprovalStatus approval, bool published = false) => new()
    {
        Name = name,
        Slug = $"publication-{Guid.NewGuid():N}",
        ShortDescription = "Publication test tool",
        OfficialUrl = "https://publication.integration.test/tool",
        VerificationStatus = verification,
        ApprovalStatus = approval,
        IsPublished = published,
        PublishedAt = published ? DateTimeOffset.UtcNow.AddDays(-1) : null,
    };

    private static Task<HttpResponseMessage> PublishAsync(HttpClient client, int id) =>
        client.PostAsync($"/api/admin/tools/{id}/publication/publish", JsonContent.Create(new { }));

    private static async Task<AdminAiToolDto> ActionToolAsync(HttpClient client, int id, string action)
    {
        using var response = await client.PostAsync($"/api/admin/tools/{id}/publication/{action}", JsonContent.Create(new { }));
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AdminAiToolDto>())!;
    }
}
