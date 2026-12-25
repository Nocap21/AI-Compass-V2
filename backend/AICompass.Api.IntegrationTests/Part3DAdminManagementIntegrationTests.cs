using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Data;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class Part3DAdminManagementIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task UpdateSource_AppliesSchedulingRulesAndValidatesIntervals()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        helpers.SkipIfDatabaseFixtureDisabled();

        using var client = helpers.CreateStatelessHttpsClient();
        var admin = await helpers.CreateUserAsync(ApplicationRoles.Admin);
        var adminToken = fixture.Factory!.CreateAccessTokenForTests(
            admin,
            DateTimeOffset.UtcNow.AddMinutes(-1),
            DateTimeOffset.UtcNow.AddMinutes(5),
            roles: [ApplicationRoles.Admin]);
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", adminToken);

        var unique = Guid.NewGuid().ToString("N")[..8];
        var baseUrl = $"https://sched-{unique}.example.test/feed.xml";

        // Create unscheduled active source
        using var createResp = await client.PostAsJsonAsync("/api/admin/acquisition/sources", new
        {
            Name = $"Source {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = false,
            ScheduleIntervalMinutes = (int?)null,
        });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);
        using var createdDoc = JsonDocument.Parse(await createResp.Content.ReadAsStringAsync());
        var sourceId = createdDoc.RootElement.GetProperty("id").GetInt32();
        Assert.Equal(JsonValueKind.Null, createdDoc.RootElement.GetProperty("nextRunAt").ValueKind);

        // Rule 1: Enabling scheduling sets NextRunAt = now + ScheduleIntervalMinutes
        var beforeEnable = DateTimeOffset.UtcNow;
        using var enableResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 30,
        });
        Assert.Equal(HttpStatusCode.OK, enableResp.StatusCode);
        var enabledNextRunAt = await ReadNextRunAtAsync(enableResp);
        Assert.NotNull(enabledNextRunAt);
        Assert.InRange(enabledNextRunAt.Value, beforeEnable.AddMinutes(29), DateTimeOffset.UtcNow.AddMinutes(31));

        // Rule 6: Unrelated field change preserves existing NextRunAt
        using var renameResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 30,
        });
        Assert.Equal(HttpStatusCode.OK, renameResp.StatusCode);
        var renamedNextRunAt = await ReadNextRunAtAsync(renameResp);
        Assert.Equal(enabledNextRunAt, renamedNextRunAt);

        // Rule 2: Changing ScheduleIntervalMinutes while scheduled & active recalculates NextRunAt
        var beforeIntervalChange = DateTimeOffset.UtcNow;
        using var intervalResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 120,
        });
        Assert.Equal(HttpStatusCode.OK, intervalResp.StatusCode);
        var recalculatedNextRunAt = await ReadNextRunAtAsync(intervalResp);
        Assert.NotNull(recalculatedNextRunAt);
        Assert.InRange(recalculatedNextRunAt.Value, beforeIntervalChange.AddMinutes(119), DateTimeOffset.UtcNow.AddMinutes(121));

        // Rule 4: Deactivating clears NextRunAt even when IsScheduled remains true
        using var deactivateResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = false,
            IsScheduled = true,
            ScheduleIntervalMinutes = 120,
        });
        Assert.Equal(HttpStatusCode.OK, deactivateResp.StatusCode);
        Assert.Null(await ReadNextRunAtAsync(deactivateResp));

        // Rule 5: Reactivating while IsScheduled is true sets NextRunAt = now + ScheduleIntervalMinutes
        var beforeReactivate = DateTimeOffset.UtcNow;
        using var reactivateResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 120,
        });
        Assert.Equal(HttpStatusCode.OK, reactivateResp.StatusCode);
        var reactivatedNextRunAt = await ReadNextRunAtAsync(reactivateResp);
        Assert.NotNull(reactivatedNextRunAt);
        Assert.InRange(reactivatedNextRunAt.Value, beforeReactivate.AddMinutes(119), DateTimeOffset.UtcNow.AddMinutes(121));

        // Rule 3: Disabling scheduling clears NextRunAt
        using var disableResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = false,
            ScheduleIntervalMinutes = 120,
        });
        Assert.Equal(HttpStatusCode.OK, disableResp.StatusCode);
        Assert.Null(await ReadNextRunAtAsync(disableResp));

        // Invalid interval behavior: scheduled without interval or <= 0 returns 400
        using var missingIntervalResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = (int?)null,
        });
        Assert.Equal(HttpStatusCode.BadRequest, missingIntervalResp.StatusCode);

        using var zeroIntervalResp = await client.PutAsJsonAsync($"/api/admin/acquisition/sources/{sourceId}", new
        {
            Name = $"Source Renamed {unique}",
            SourceType = "Rss",
            BaseUrl = baseUrl,
            IsActive = true,
            IsScheduled = true,
            ScheduleIntervalMinutes = 0,
        });
        Assert.Equal(HttpStatusCode.BadRequest, zeroIntervalResp.StatusCode);

        // Verify persisted DB state still has NextRunAt == null after invalid attempts
        await using var scope = fixture.Factory.Services.CreateAsyncScope();
        var db = scope.ServiceProvider.GetRequiredService<AICompassDbContext>();
        var saved = await db.ToolSources.AsNoTracking().SingleAsync(s => s.Id == sourceId);
        Assert.False(saved.IsScheduled);
        Assert.Null(saved.NextRunAt);
    }

    private static async Task<DateTimeOffset?> ReadNextRunAtAsync(HttpResponseMessage response)
    {
        using var doc = JsonDocument.Parse(await response.Content.ReadAsStringAsync());
        var prop = doc.RootElement.GetProperty("nextRunAt");
        return prop.ValueKind == JsonValueKind.Null ? null : prop.GetDateTimeOffset();
    }
}
