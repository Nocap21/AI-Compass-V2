using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Contracts;
using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Models.Enums;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class AdminLifecycleWorkflowIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task ReviewActionsEnforceTransitionsAndVerificationRejectionUnpublishesAtomically()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using (var anonymous = await client.PostAsync("/api/admin/tools/1/verification/verify", JsonContent.Create(new { })))
            Assert.Equal(HttpStatusCode.Unauthorized, anonymous.StatusCode);

        var user = await helpers.CreateUserAsync(ApplicationRoles.User);
        var userToken = fixture.Factory!.CreateAccessTokenForTests(user, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.User]);
        using (var request = new HttpRequestMessage(HttpMethod.Post, "/api/admin/tools/1/verification/verify")
               { Content = JsonContent.Create(new { }) })
        {
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", userToken);
            using var forbidden = await client.SendAsync(request);
            Assert.Equal(HttpStatusCode.Forbidden, forbidden.StatusCode);
        }

        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory.CreateAccessTokenForTests(admin, DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5), roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);
        var pending = new AiTool
        {
            Name = $"Lifecycle pending {Guid.NewGuid():N}", Slug = $"lifecycle-pending-{Guid.NewGuid():N}",
            ShortDescription = "Pending review", OfficialUrl = "https://lifecycle.integration.test/pending",
        };
        var published = new AiTool
        {
            Name = $"Lifecycle published {Guid.NewGuid():N}", Slug = $"lifecycle-published-{Guid.NewGuid():N}",
            ShortDescription = "Verified and published", OfficialUrl = "https://lifecycle.integration.test/published",
            VerificationStatus = VerificationStatus.Verified, ApprovalStatus = ApprovalStatus.Approved,
            IsPublished = true, PublishedAt = DateTimeOffset.UtcNow.AddDays(-1),
        };
        var pendingForRejection = new AiTool
        {
            Name = $"Lifecycle reject pending {Guid.NewGuid():N}", Slug = $"lifecycle-reject-pending-{Guid.NewGuid():N}",
            ShortDescription = "Pending verification", OfficialUrl = "https://lifecycle.integration.test/reject-pending",
        };
        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            db.AiTools.AddRange(pending, published, pendingForRejection);
            await db.SaveChangesAsync();
        }

        using (var visibleList = await client.GetAsync($"/api/tools?search={Uri.EscapeDataString(published.Name)}"))
        {
            Assert.Equal(HttpStatusCode.OK, visibleList.StatusCode);
            var visible = await visibleList.Content.ReadFromJsonAsync<PagedResponse<PublicAiToolListItemDto>>();
            Assert.NotNull(visible);
            Assert.Equal(1, visible.TotalCount);
        }
        using (var visibleDetail = await client.GetAsync($"/api/tools/{published.Slug}"))
            Assert.Equal(HttpStatusCode.OK, visibleDetail.StatusCode);

        using (var prematureApproval = await ActionAsync(client, $"/api/admin/tools/{pending.Id}/approval/approve"))
            Assert.Equal(HttpStatusCode.Conflict, prematureApproval.StatusCode);
        var unchanged = await ReadToolAsync(client, pending.Id);
        Assert.Equal("Pending", unchanged.VerificationStatus);
        Assert.Equal("Pending", unchanged.ApprovalStatus);

        var verified = await ActionToolAsync(client, pending.Id, "verification/verify");
        Assert.Equal("Verified", verified.VerificationStatus);
        Assert.Equal("Pending", verified.ApprovalStatus);
        Assert.False(verified.IsPublished);

        var rejectedApproval = await ActionToolAsync(client, pending.Id, "approval/reject");
        Assert.Equal("Rejected", rejectedApproval.ApprovalStatus);
        var reopenedApproval = await ActionToolAsync(client, pending.Id, "approval/reopen");
        Assert.Equal("Pending", reopenedApproval.ApprovalStatus);
        Assert.Equal("Verified", reopenedApproval.VerificationStatus);

        var approved = await ActionToolAsync(client, pending.Id, "approval/approve");
        Assert.Equal("Approved", approved.ApprovalStatus);
        Assert.False(approved.IsPublished);

        var rejectedVerification = await ActionToolAsync(client, published.Id, "verification/reject");
        Assert.Equal("Rejected", rejectedVerification.VerificationStatus);
        Assert.Equal("Pending", rejectedVerification.ApprovalStatus);
        Assert.False(rejectedVerification.IsPublished);
        var reopenedVerification = await ActionToolAsync(client, published.Id, "verification/reopen");
        Assert.Equal("Pending", reopenedVerification.VerificationStatus);
        Assert.Equal("Pending", reopenedVerification.ApprovalStatus);
        Assert.False(reopenedVerification.IsPublished);

        var rejectedPending = await ActionToolAsync(client, pendingForRejection.Id, "verification/reject");
        Assert.Equal("Rejected", rejectedPending.VerificationStatus);
        Assert.Equal("Pending", rejectedPending.ApprovalStatus);
        var reopenedPending = await ActionToolAsync(client, pendingForRejection.Id, "verification/reopen");
        Assert.Equal("Pending", reopenedPending.VerificationStatus);
        Assert.Equal("Pending", reopenedPending.ApprovalStatus);

        using (var scope = fixture.Factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
            var persisted = await db.AiTools.SingleAsync(tool => tool.Id == published.Id);
            Assert.Null(persisted.PublishedAt);
        }

        using var publicList = await client.GetAsync($"/api/tools?search={Uri.EscapeDataString(published.Name)}");
        Assert.Equal(HttpStatusCode.OK, publicList.StatusCode);
        var list = await publicList.Content.ReadFromJsonAsync<PagedResponse<PublicAiToolListItemDto>>();
        Assert.NotNull(list);
        Assert.Equal(0, list.TotalCount);
        using var publicDetail = await client.GetAsync($"/api/tools/{published.Slug}");
        Assert.Equal(HttpStatusCode.NotFound, publicDetail.StatusCode);
    }

    private static Task<HttpResponseMessage> ActionAsync(HttpClient client, string path) =>
        client.PostAsync(path, JsonContent.Create(new { }));

    private static async Task<AdminAiToolDto> ActionToolAsync(HttpClient client, int id, string action)
    {
        using var response = await ActionAsync(client, $"/api/admin/tools/{id}/{action}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AdminAiToolDto>())!;
    }

    private static async Task<AdminAiToolDto> ReadToolAsync(HttpClient client, int id)
    {
        using var response = await client.GetAsync($"/api/admin/tools/{id}");
        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        return (await response.Content.ReadFromJsonAsync<AdminAiToolDto>())!;
    }
}
