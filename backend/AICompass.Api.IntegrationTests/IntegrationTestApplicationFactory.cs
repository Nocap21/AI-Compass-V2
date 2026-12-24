using System.Security.Cryptography;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using AICompass.Api.Authentication;
using AICompass.Api.Configuration;
using AICompass.Api.Models;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.AspNetCore.Identity;
using Microsoft.IdentityModel.Tokens;
using AICompass.Api.Email;
using AICompass.Api.Services;
using AICompass.Api.Services.Acquisition;
using System.Net;

namespace AICompass.Api.IntegrationTests;

public sealed class IntegrationTestApplicationFactory : WebApplicationFactory<Program>
{
    public const string AllowedOrigin = "https://frontend.integration.test";
    public RecordingEmailSender EmailSender { get; } = new();

    private readonly SqlServerIntegrationFixture database;
    private readonly string signingKey = Convert.ToBase64String(RandomNumberGenerator.GetBytes(JwtOptionsValidator.MinimumSigningKeyBytes));
    private readonly IReadOnlyDictionary<string, string?> testSettings;
    private readonly Action<IServiceCollection>? configureTestServices;
    private readonly Action<WebApplicationBuilder> startupConfigurator;
    private bool startupConfigurationApplied;

    public IntegrationTestApplicationFactory(
        SqlServerIntegrationFixture database,
        IReadOnlyDictionary<string, string?>? settingOverrides = null,
        Action<IServiceCollection>? configureTestServices = null)
    {
        this.database = database ?? throw new ArgumentNullException(nameof(database));
        this.configureTestServices = configureTestServices;
        SqlServerIntegrationFixture.ValidateOwnedDatabase(database.ConnectionString, database.DatabaseName,
            database.Endpoint ?? throw new InvalidOperationException("The fixture endpoint was not validated."));
        var settings = new Dictionary<string, string?>(CreateTestSettings(database.ConnectionString, signingKey), StringComparer.OrdinalIgnoreCase);
        if (settingOverrides is not null)
        {
            foreach (var entry in settingOverrides)
            {
                settings[entry.Key] = entry.Value;
            }
        }
        testSettings = settings;
        startupConfigurator = builder =>
        {
            ApplyTestConfiguration(builder.Configuration, testSettings);
            startupConfigurationApplied = true;
        };

        ClientOptions.BaseAddress = new Uri("https://localhost");
        ClientOptions.AllowAutoRedirect = false;
        ClientOptions.HandleCookies = true;
    }

    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        builder.UseEnvironment("Testing");
        builder.ConfigureTestServices(services =>
        {
            services.RemoveAll<IEmailSender>();
            services.AddSingleton(EmailSender);
            services.AddSingleton<IEmailSender>(provider => provider.GetRequiredService<RecordingEmailSender>());
            services.AddSingleton<RegistrationMessageFactoryFailureSwitch>();
            services.RemoveAll<IEmailConfirmationMessageFactory>();
            services.AddScoped<IEmailConfirmationMessageFactory, IntegrationTestEmailConfirmationMessageFactory>();
            services.AddSingleton<OutboxPersistenceFailureSwitch>();
            services.RemoveAll<IEmailOutboxQueue>();
            services.AddScoped<IEmailOutboxQueue, IntegrationTestEmailOutboxQueue>();
            services.Configure<EmailOutboxOptions>(options =>
            {
                options.PollInterval = TimeSpan.FromMilliseconds(100);
                options.MaximumAttempts = 3;
                options.InitialRetryDelay = TimeSpan.FromMilliseconds(100);
                options.MaximumRetryDelay = TimeSpan.FromMilliseconds(250);
                options.ProcessingLease = TimeSpan.FromSeconds(2);
                options.DeliveryTimeout = TimeSpan.FromSeconds(1);
                options.BatchSize = 10;
            });
            services.Configure<DataProtectionTokenProviderOptions>(options => options.TokenLifespan = TimeSpan.FromSeconds(15));
            services.AddSingleton<IntegrationTestDnsSwitch>();
            services.RemoveAll<IDnsResolver>();
            services.AddSingleton<IDnsResolver>(provider => provider.GetRequiredService<IntegrationTestDnsSwitch>());
            services.AddSingleton<IntegrationTestAcquisitionTransportSwitch>();
            services.RemoveAll<ISafeHttpTransport>();
            services.AddSingleton<ISafeHttpTransport>(provider => provider.GetRequiredService<IntegrationTestAcquisitionTransportSwitch>());
            configureTestServices?.Invoke(services);
        });
    }

    public void StartHostWithIsolatedConfiguration()
    {
        if (Program.IntegrationTestHostConfigurator is not null)
            throw new InvalidOperationException("An integration-test host configuration is already being applied.");

        startupConfigurationApplied = false;
        Program.IntegrationTestHostConfigurator = startupConfigurator;
        try
        {
            _ = Services;
            if (!startupConfigurationApplied)
                throw new InvalidOperationException("The isolated integration-test configuration was not applied during application startup.");
        }
        finally
        {
            if (ReferenceEquals(Program.IntegrationTestHostConfigurator, startupConfigurator))
                Program.IntegrationTestHostConfigurator = null;
        }
    }

    internal static IReadOnlyDictionary<string, string?> CreateTestSettings(string connectionString, string signingKey) =>
        new Dictionary<string, string?>
        {
            ["ConnectionStrings:DefaultConnection"] = connectionString,
            ["Jwt:Issuer"] = JwtOptionsValidator.ApprovedIssuer,
            ["Jwt:Audience"] = JwtOptionsValidator.ApprovedAudience,
            ["Jwt:AccessTokenLifetimeMinutes"] = JwtOptionsValidator.ApprovedAccessTokenLifetimeMinutes.ToString(System.Globalization.CultureInfo.InvariantCulture),
            ["Jwt:SigningKey"] = signingKey,
            ["AllowedOrigins:Origins:0"] = AllowedOrigin,
            ["RefreshTokenCookie:SecureInDevelopment"] = "true",
            ["RateLimiting:RegistrationPermitLimit"] = "1000",
            ["RateLimiting:LoginPermitLimit"] = "1000",
        };

    internal static void ApplyTestConfiguration(
        IConfigurationBuilder configuration,
        IReadOnlyDictionary<string, string?> testSettings)
    {
        ArgumentNullException.ThrowIfNull(configuration);
        ArgumentNullException.ThrowIfNull(testSettings);

        // The app's CORS policy binds the origins array directly from IConfiguration.
        // Clearing all lower-priority providers prevents inherited indexed origins,
        // settings, or User Secrets from leaking into the integration-test host.
        configuration.Sources.Clear();
        configuration.AddInMemoryCollection(testSettings);
    }

    public HttpClient CreatePersistentCookieClient() => CreateClient(new WebApplicationFactoryClientOptions
    {
        BaseAddress = new Uri("https://localhost"),
        AllowAutoRedirect = false,
        HandleCookies = true,
    });

    internal string CreateAccessTokenForTests(
        ApplicationUser user,
        DateTimeOffset notBefore,
        DateTimeOffset expiresAt,
        string? signingKeyOverride = null,
        string? issuerOverride = null,
        string? audienceOverride = null,
        params string[] roles)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.Id),
            new(JwtRegisteredClaimNames.Email, user.Email!),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };
        claims.AddRange(roles.Select(role => new Claim(JwtClaimTypes.Role, role)));
        var key = new SymmetricSecurityKey(Convert.FromBase64String(signingKeyOverride ?? signingKey));
        var token = new JwtSecurityToken(
            issuer: issuerOverride ?? JwtOptionsValidator.ApprovedIssuer,
            audience: audienceOverride ?? JwtOptionsValidator.ApprovedAudience,
            claims: claims,
            notBefore: notBefore.UtcDateTime,
            expires: expiresAt.UtcDateTime,
            signingCredentials: new SigningCredentials(key, SecurityAlgorithms.HmacSha256));
        return new JwtSecurityTokenHandler().WriteToken(token);
    }
}

public sealed class IntegrationTestDnsSwitch : IDnsResolver
{
    private readonly SystemDnsResolver inner = new();
    public Func<string, IPAddress[]>? OverrideResolver { get; set; }

    public Task<IPAddress[]> ResolveHostAddressesAsync(string host, CancellationToken cancellationToken) =>
        OverrideResolver is not null
            ? Task.FromResult(OverrideResolver(host))
            : inner.ResolveHostAddressesAsync(host, cancellationToken);
}

public sealed class IntegrationTestAcquisitionTransportSwitch : ISafeHttpTransport
{
    public Func<HttpRequestMessage, HttpResponseMessage>? OverrideHandler { get; set; }

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
    {
        if (OverrideHandler is not null)
        {
            return Task.FromResult(OverrideHandler(request));
        }

        throw new HttpRequestException("External HTTP requests are disabled in integration tests unless OverrideHandler is configured.");
    }
}
