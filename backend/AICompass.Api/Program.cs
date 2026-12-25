using AICompass.Api.Data;
using AICompass.Api.Models;
using AICompass.Api.Authorization;
using AICompass.Api.Services;
using AICompass.Api.Services.RefreshTokens;
using AICompass.Api.Authentication;
using AICompass.Api.Configuration;
using AICompass.Api.Identity;
using AICompass.Api.Security;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.AspNetCore.Identity;
using Microsoft.OpenApi;
using Microsoft.Extensions.Options;
using AICompass.Api.Email;
using AICompass.Api.Services.Acquisition;
using AICompass.Api.Services.Acquisition.Adapters;
using AICompass.Api.Services.Matching;
using System.Net;
using System.Threading.RateLimiting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.RateLimiting;

var integrationTestConfigurator = Program.IntegrationTestHostConfigurator;
var builder = integrationTestConfigurator is null
    ? WebApplication.CreateBuilder(args)
    : WebApplication.CreateBuilder(new WebApplicationOptions
    {
        Args = args,
        EnvironmentName = "Testing",
    });
integrationTestConfigurator?.Invoke(builder);

builder.Services.AddControllers();
builder.Services.AddEndpointsApiExplorer();
builder.Services.AddProblemDetails();
var registrationPermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:RegistrationPermitLimit") ?? 10;
if (registrationPermitLimit <= 0)
    throw new InvalidOperationException("RateLimiting:RegistrationPermitLimit must be positive.");
var loginPermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:LoginPermitLimit") ?? 15;
if (loginPermitLimit <= 0)
    throw new InvalidOperationException("RateLimiting:LoginPermitLimit must be positive.");
var toolMatchPermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:ToolMatchPermitLimit") ?? 30;
if (toolMatchPermitLimit <= 0)
    throw new InvalidOperationException("RateLimiting:ToolMatchPermitLimit must be positive.");
var confirmEmailPermitLimit = builder.Configuration.GetValue<int?>("RateLimiting:ConfirmEmailPermitLimit") ?? 10;
if (confirmEmailPermitLimit <= 0)
    throw new InvalidOperationException("RateLimiting:ConfirmEmailPermitLimit must be positive.");
builder.Services.AddRateLimiter(options =>
{
    options.RejectionStatusCode = StatusCodes.Status429TooManyRequests;
    AddIpFixedWindowPolicy(options, "RegistrationAttempts", registrationPermitLimit);
    AddIpFixedWindowPolicy(options, "ResendConfirmationAttempts", registrationPermitLimit);
    AddIpFixedWindowPolicy(options, "ConfirmEmailAttempts", confirmEmailPermitLimit);
    AddIpFixedWindowPolicy(options, "PasswordResetAttempts", registrationPermitLimit);
    AddIpFixedWindowPolicy(options, "LoginAttempts", loginPermitLimit);
    AddIpFixedWindowPolicy(options, "ToolMatchAttempts", toolMatchPermitLimit);
});

static void AddIpFixedWindowPolicy(RateLimiterOptions options, string policyName, int permitLimit) =>
    options.AddPolicy(policyName, context => RateLimitPartition.GetFixedWindowLimiter(
        context.Connection.RemoteIpAddress?.ToString() ?? "unknown",
        _ => new FixedWindowRateLimiterOptions
        {
            PermitLimit = permitLimit,
            Window = TimeSpan.FromMinutes(1),
            QueueLimit = 0,
            QueueProcessingOrder = QueueProcessingOrder.OldestFirst,
            AutoReplenishment = true,
        }));
var connectionString = builder.Configuration.GetConnectionString("DefaultConnection");
if (string.IsNullOrWhiteSpace(connectionString))
{
    throw new InvalidOperationException(
        "Connection string 'DefaultConnection' is missing. Configure it with .NET User Secrets for Development.");
}

builder.Services.AddDbContext<AICompassDbContext>(options =>
    options.UseSqlServer(connectionString));
builder.Services.AddDataProtection();
builder.Services.AddOptions<EmailOutboxOptions>()
    .Bind(builder.Configuration.GetSection(EmailOutboxOptions.SectionName))
    .Validate(options => options.PollInterval > TimeSpan.Zero &&
                          options.BatchSize is > 0 and <= 100 &&
                          options.MaximumAttempts > 0 &&
                          options.InitialRetryDelay > TimeSpan.Zero &&
                          options.MaximumRetryDelay >= options.InitialRetryDelay &&
                          options.ProcessingLease > TimeSpan.Zero &&
                          options.DeliveryTimeout > TimeSpan.Zero &&
                          options.DeliveryTimeout < options.ProcessingLease,
        "Email outbox polling, batch, retry, and lease settings are invalid.")
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<SmtpOptions>, SmtpOptionsValidator>();
builder.Services.AddOptions<SmtpOptions>()
    .Bind(builder.Configuration.GetSection(SmtpOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddScoped<IEmailSender, SmtpEmailSender>();
builder.Services.AddScoped<EmailOutboxStore>();
builder.Services.AddScoped<EmailOutboxQueue>();
builder.Services.AddScoped<IEmailOutboxQueue>(provider => provider.GetRequiredService<EmailOutboxQueue>());
builder.Services.AddScoped<EmailConfirmationMessageFactory>();
builder.Services.AddScoped<IEmailConfirmationMessageFactory>(provider =>
    provider.GetRequiredService<EmailConfirmationMessageFactory>());
builder.Services.AddScoped<IRegistrationService, RegistrationService>();
builder.Services.AddScoped<IEmailConfirmationResendService, EmailConfirmationResendService>();
builder.Services.AddScoped<IPasswordResetMessageFactory, PasswordResetMessageFactory>();
builder.Services.AddScoped<IPasswordResetService, PasswordResetService>();
builder.Services.AddScoped<EmailOutboxProcessor>();
builder.Services.AddHostedService<EmailOutboxWorker>();
builder.Services.AddOptions<AcquisitionOptions>()
    .Bind(builder.Configuration.GetSection(AcquisitionOptions.SectionName))
    .Validate(options => options.PollInterval > TimeSpan.Zero &&
                          options.MaxConcurrentJobs is > 0 and <= 16 &&
                          options.MaxConcurrentUrlsPerJob is > 0 and <= 32 &&
                          options.ProcessingLease > TimeSpan.Zero &&
                          options.MaximumAttempts > 0 &&
                          options.InitialRetryDelay > TimeSpan.Zero &&
                          options.MaximumRetryDelay >= options.InitialRetryDelay &&
                          options.HttpRequestTimeout > TimeSpan.Zero &&
                          options.MaxRedirects is >= 0 and <= 10 &&
                          options.MaxHtmlResponseBytes > 0 &&
                          options.MaxFeedOrDatasetResponseBytes > 0 &&
                          options.MaxUrlsPerJob > 0 &&
                          options.MaxBulkSubmitUrls > 0,
        "Acquisition pipeline settings are invalid.")
    .ValidateOnStart();
builder.Services.AddSingleton<IDnsResolver, SystemDnsResolver>();
builder.Services.AddSingleton<ISsrfAddressValidator, SsrfAddressValidator>();
builder.Services.AddSingleton<IUrlNormalizer, UrlNormalizer>();
builder.Services.AddSingleton<ISafeHttpTransport, SafeSocketsHttpTransport>();
builder.Services.AddSingleton<ISafeHttpFetcher, SafeHttpFetcher>();
builder.Services.AddSingleton<IHtmlMetadataExtractor, HtmlMetadataExtractor>();
builder.Services.AddSingleton<ICandidateValidator, BalancedMetadataValidator>();
builder.Services.AddSingleton<IToolDuplicateDetector, ToolDuplicateDetector>();
builder.Services.AddSingleton<HostRateLimiter>();
builder.Services.AddScoped<ICategoryMapper, CategoryMapper>();
builder.Services.AddScoped<AcquisitionJobStore>();
builder.Services.AddSingleton<IAcquisitionSourceAdapter, BulkUrlSourceAdapter>();
builder.Services.AddSingleton<IAcquisitionSourceAdapter, RssAtomSourceAdapter>();
builder.Services.AddSingleton<IAcquisitionSourceAdapter, SitemapSourceAdapter>();
builder.Services.AddSingleton<IAcquisitionSourceAdapter, GitHubDatasetSourceAdapter>();
builder.Services.AddSingleton<AcquisitionPipelineService>();
builder.Services.AddSingleton<AcquisitionWorker>();
builder.Services.AddHostedService(provider => provider.GetRequiredService<AcquisitionWorker>());
builder.Services.AddSingleton<IValidateOptions<JwtOptions>, JwtOptionsValidator>();
builder.Services.AddOptions<JwtOptions>()
    .Bind(builder.Configuration.GetSection(JwtOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddOptions<RefreshTokenCookieOptions>()
    .Bind(builder.Configuration.GetSection(RefreshTokenCookieOptions.SectionName));
builder.Services.AddSingleton<IValidateOptions<AllowedOriginsOptions>, AllowedOriginsOptionsValidator>();
builder.Services.AddSingleton<AllowedOriginValidator>();
builder.Services.AddOptions<AllowedOriginsOptions>()
    .Bind(builder.Configuration.GetSection(AllowedOriginsOptions.SectionName))
    .ValidateOnStart();
builder.Services.AddSingleton<IValidateOptions<TrustedProxyOptions>, TrustedProxyOptionsValidator>();
builder.Services.AddOptions<TrustedProxyOptions>()
    .Bind(builder.Configuration.GetSection(TrustedProxyOptions.SectionName))
    .ValidateOnStart();
var configuredOrigins = builder.Configuration
    .GetSection(AllowedOriginsOptions.SectionName)
    .Get<AllowedOriginsOptions>()?.Origins ?? [];
builder.Services.AddCors(options => options.AddPolicy(AllowedOriginsOptions.CorsPolicyName, policy => policy
    .WithOrigins(configuredOrigins)
    .WithMethods("GET", "POST", "PUT", "DELETE")
    .WithHeaders("Content-Type", "X-CSRF-TOKEN", "Authorization")
    .AllowCredentials()));
builder.Services.AddAntiforgery(options =>
{
    options.HeaderName = "X-CSRF-TOKEN";
    options.Cookie.Name = "AICompass.Antiforgery";
    options.Cookie.HttpOnly = true;
    options.Cookie.SecurePolicy = builder.Environment.IsDevelopment()
        ? CookieSecurePolicy.SameAsRequest
        : CookieSecurePolicy.Always;
    options.Cookie.SameSite = SameSiteMode.Strict;
    options.Cookie.Path = "/api/auth";
});
builder.Services.AddSingleton<TimeProvider>(TimeProvider.System);
builder.Services.AddSingleton<IToolMatcherService, ToolMatcherService>();
builder.Services.AddScoped<IToolMatchCatalogService, ToolMatchCatalogService>();
builder.Services.AddScoped<IAccessTokenIssuer, AccessTokenIssuer>();
builder.Services.AddSingleton<IRefreshTokenCodec, RefreshTokenCodec>();
builder.Services.AddScoped<IRefreshTokenStore, EfRefreshTokenStore>();
builder.Services.AddScoped<IRefreshTokenService, RefreshTokenService>();
builder.Services.AddSingleton<IConfigureOptions<JwtBearerOptions>, JwtBearerOptionsSetup>();
builder.Services.AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();
builder.Services.AddApplicationAuthorization();
builder.Services.AddApplicationIdentity();
builder.Services.AddScoped<IUserValidator<ApplicationUser>, ApplicationUserValidator>();
builder.Services.AddScoped<ILoginCredentialValidationService, LoginCredentialValidationService>();
builder.Services.AddSwaggerGen(options =>
{
    options.SwaggerDoc("v1", new OpenApiInfo
    {
        Title = "AI Compass V2 API",
        Version = "v1",
    });
});

var app = builder.Build();

if (DevBootstrapCli.TryParseCommand(args, out var bootstrapCommand))
{
    await using (app)
    {
        Environment.ExitCode = await DevBootstrapCli.ExecuteAsync(
            bootstrapCommand,
            app.Services,
            app.Environment.IsDevelopment(),
            Console.Out,
            Console.Error);
    }

    return;
}

var trustedProxyOptions = app.Services.GetRequiredService<IOptions<TrustedProxyOptions>>().Value;
if (trustedProxyOptions.Enabled)
{
    var forwardedHeadersOptions = new ForwardedHeadersOptions
    {
        ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto,
        ForwardLimit = trustedProxyOptions.ForwardLimit,
    };
    forwardedHeadersOptions.KnownProxies.Clear();
    forwardedHeadersOptions.KnownIPNetworks.Clear();
    foreach (var proxy in trustedProxyOptions.KnownProxies)
    {
        forwardedHeadersOptions.KnownProxies.Add(IPAddress.Parse(proxy.Trim()));
    }

    foreach (var network in trustedProxyOptions.KnownNetworks)
    {
        forwardedHeadersOptions.KnownIPNetworks.Add(System.Net.IPNetwork.Parse(network.Trim()));
    }

    app.UseWhen(
        context => context.Connection.RemoteIpAddress is not null,
        branch => branch.UseForwardedHeaders(forwardedHeadersOptions));
}

app.UseExceptionHandler();
app.UseApplicationSecurityHeaders(app.Environment);

if (app.Environment.IsDevelopment())
{
    app.UseSwagger();
    app.UseSwaggerUI(options =>
    {
        options.SwaggerEndpoint("/swagger/v1/swagger.json", "AI Compass V2 API v1");
    });
}

app.UseHttpsRedirection();
app.UseRouting();
app.UseCors(AllowedOriginsOptions.CorsPolicyName);
app.UseRateLimiter();
app.UseAuthentication();
app.UseAuthorization();
app.MapControllers();

await ApplicationRoleInitializer.EnsureRolesAsync(app.Services);

app.Run();

public partial class Program
{
    // Installed only while the integration factory creates the minimal host.
    internal static Action<WebApplicationBuilder>? IntegrationTestHostConfigurator { get; set; }
}
