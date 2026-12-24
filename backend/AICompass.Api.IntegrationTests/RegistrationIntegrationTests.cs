using System.Net;
using System.Net.Http.Json;
using AICompass.Api.Authorization;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.DependencyInjection;
using Xunit;

namespace AICompass.Api.IntegrationTests;

[Collection(IntegrationTestCollection.Name)]
public sealed class RegistrationIntegrationTests(IntegrationTestCollectionFixture fixture)
{
    [Fact]
    public async Task Register_AssignsOnlyServerControlledUserRole()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = $"register-{Guid.NewGuid():N}@integration.test";
        using var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            FullName = "Integration Registration",
            Email = email,
            Password = IntegrationTestHelpers.CreateValidPassword(),
            Role = ApplicationRoles.Admin,
            Roles = new[] { ApplicationRoles.Admin },
            IsAdmin = true,
        });

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var responseBody = await response.Content.ReadAsStringAsync();
        var payload = System.Text.Json.JsonSerializer.Deserialize<RegistrationAcceptedBody>(responseBody,
            new System.Text.Json.JsonSerializerOptions(System.Text.Json.JsonSerializerDefaults.Web));
        Assert.Equal(RegistrationMessage, payload?.Message);
        using (var responseJson = System.Text.Json.JsonDocument.Parse(responseBody))
        {
            Assert.DoesNotContain(responseJson.RootElement.EnumerateObject().Select(property => property.Name),
                name => name.Contains("token", StringComparison.OrdinalIgnoreCase));
        }
        var user = await helpers.FindUserByEmailAsync(email);
        Assert.NotNull(user);
        Assert.False(await helpers.GetEmailConfirmedAsync(user.Id));
        Assert.Equal([ApplicationRoles.User], await helpers.GetUserRolesAsync(user.Id));
        Assert.Empty(await helpers.GetRefreshTokenSnapshotsAsync(user.Id));
        await fixture.Factory!.EmailSender.WaitForMessageAsync(email, TimeSpan.FromSeconds(10));
        Assert.Single(fixture.Factory.EmailSender.SentMessages.Where(message => message.To == email));
    }

    [Fact]
    public async Task Register_DuplicateEmailReturnsGenericAcceptedWithoutChangingAccount()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var user = await helpers.CreateUserAsync(ApplicationRoles.User, ApplicationRoles.Admin);
        var body = new
        {
            FullName = "Duplicate Registration",
            Email = user.Email!,
            Password = IntegrationTestHelpers.CreateValidPassword(),
        };
        var rolesBefore = await helpers.GetUserRolesAsync(user.Id);
        using var response = await client.PostAsJsonAsync("/api/auth/register", body);

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        Assert.Equal(RegistrationMessage, (await response.Content.ReadFromJsonAsync<RegistrationAcceptedBody>())?.Message);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        Assert.Equal(user.FullName, (await helpers.FindUserByEmailAsync(user.Email!))?.FullName);
        Assert.Equal(rolesBefore, await helpers.GetUserRolesAsync(user.Id));
        Assert.True(await helpers.GetEmailConfirmedAsync(user.Id));
        Assert.Equal(0, fixture.Factory!.EmailSender.GetSentCount(user.Email!));
        Assert.Empty(await helpers.GetRefreshTokenSnapshotsAsync(user.Id));
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(user.Email!));
    }

    [Fact]
    public async Task Register_InvalidInputReturnsValidationProblem()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        using var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            FullName = " ",
            Email = "not-an-email",
            Password = "short",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemBody>();
        Assert.NotNull(problem);
        Assert.Equal(["Email", "FullName"], problem.Errors.Keys.OrderBy(key => key, StringComparer.Ordinal));
    }

    [Fact]
    public async Task Register_RejectsPasswordBelowIdentityMinimumLengthWithoutCreatingUserOrSession()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = $"short-password-{Guid.NewGuid():N}@integration.test";
        using var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            FullName = "Valid Integration User",
            Email = email,
            Password = "Aa1!",
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var problem = await response.Content.ReadFromJsonAsync<ValidationProblemBody>();
        Assert.NotNull(problem);
        Assert.Contains("Password", problem.Errors.Keys);
        Assert.DoesNotContain("FullName", problem.Errors.Keys);
        Assert.DoesNotContain("Email", problem.Errors.Keys);

        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await users.FindByEmailAsync(email));
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(email));
    }

    [Fact]
    public async Task Register_RejectsOverLimitPasswordWithoutCreatingUserOrSession()
    {
        var helpers = new IntegrationTestHelpers(fixture);
        using var client = helpers.CreateStatelessHttpsClient();
        var email = $"over-limit-password-{Guid.NewGuid():N}@integration.test";
        using var response = await client.PostAsJsonAsync("/api/auth/register", new
        {
            FullName = "Valid Integration User",
            Email = email,
            Password = "Aa1!" + new string('x', 1021),
        });

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        Assert.False(response.Headers.Contains("Set-Cookie"));
        var problem = await response.Content.ReadFromJsonAsync<Microsoft.AspNetCore.Mvc.ValidationProblemDetails>();
        Assert.NotNull(problem);
        Assert.Contains("Password", problem.Errors.Keys);
        Assert.DoesNotContain("FullName", problem.Errors.Keys);
        Assert.DoesNotContain("Email", problem.Errors.Keys);

        using var scope = fixture.Factory!.Services.CreateScope();
        var users = scope.ServiceProvider.GetRequiredService<UserManager<ApplicationUser>>();
        Assert.Null(await users.FindByEmailAsync(email));
        Assert.Empty(await helpers.GetEmailOutboxSnapshotsAsync(email));
    }

    private const string RegistrationMessage = "If the address can receive email, confirmation instructions will be sent.";
    private sealed record RegistrationAcceptedBody(string Message);
    private sealed record ValidationProblemBody(Dictionary<string, string[]> Errors);
}
