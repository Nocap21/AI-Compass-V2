using System.Net;
using System.Net.Http.Headers;
using System.Net.Sockets;
using Microsoft.Extensions.Options;

namespace AICompass.Api.Services.Acquisition;

public interface ISafeHttpTransport
{
    Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken);
}

public sealed class SafeSocketsHttpTransport : ISafeHttpTransport, IDisposable
{
    private readonly HttpMessageInvoker invoker;

    public SafeSocketsHttpTransport(ISsrfAddressValidator ssrfValidator, IOptions<AcquisitionOptions> options)
    {
        var handler = new SocketsHttpHandler
        {
            AllowAutoRedirect = false,
            UseCookies = false,
            Credentials = null,
            AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate | DecompressionMethods.Brotli,
            ConnectTimeout = options.Value.HttpRequestTimeout,
            PooledConnectionLifetime = TimeSpan.FromMinutes(2),
            ConnectCallback = async (context, cancellationToken) =>
            {
                var validatedAddresses = await ssrfValidator.ResolveAndValidateHostAsync(
                    context.DnsEndPoint.Host,
                    cancellationToken);

                SocketException? lastException = null;
                foreach (var address in validatedAddresses)
                {
                    var socket = new Socket(address.AddressFamily, SocketType.Stream, ProtocolType.Tcp)
                    {
                        NoDelay = true,
                    };

                    try
                    {
                        await socket.ConnectAsync(new IPEndPoint(address, context.DnsEndPoint.Port), cancellationToken);
                        return new NetworkStream(socket, ownsSocket: true);
                    }
                    catch (SocketException ex)
                    {
                        socket.Dispose();
                        lastException = ex;
                    }
                    catch
                    {
                        socket.Dispose();
                        throw;
                    }
                }

                throw lastException ?? new SocketException((int)SocketError.HostUnreachable);
            },
        };

        invoker = new HttpMessageInvoker(handler, disposeHandler: true);
    }

    public Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
        invoker.SendAsync(request, cancellationToken);

    public void Dispose() => invoker.Dispose();
}

public sealed record SafeHttpFetchRequestOptions(
    IReadOnlyCollection<string> AllowedMediaTypes,
    int MaxResponseBytes,
    string? AcceptHeader = null,
    string? BearerToken = null);

public sealed record SafeHttpFetchResult(
    bool Succeeded,
    string FinalUrl,
    int? StatusCode,
    string? ContentType,
    byte[] Content,
    string? ErrorCode,
    string? ErrorMessage,
    bool IsTransientFailure);

public interface ISafeHttpFetcher
{
    Task<SafeHttpFetchResult> FetchAsync(
        string url,
        SafeHttpFetchRequestOptions requestOptions,
        CancellationToken cancellationToken);
}

public sealed class SafeHttpFetcher(
    ISafeHttpTransport transport,
    IUrlNormalizer urlNormalizer,
    ISsrfAddressValidator ssrfValidator,
    IOptions<AcquisitionOptions> options,
    ILogger<SafeHttpFetcher> logger,
    HostRateLimiter? hostRateLimiter = null) : ISafeHttpFetcher
{
    public async Task<SafeHttpFetchResult> FetchAsync(
        string url,
        SafeHttpFetchRequestOptions requestOptions,
        CancellationToken cancellationToken)
    {
        var settings = options.Value;
        if (!urlNormalizer.TryNormalizePublicHttpUrl(url, out var currentUrl, out var urlError))
        {
            return Failure(url, null, urlError ?? "INVALID_URL", "URL is not a valid public HTTP/HTTPS address.", false);
        }

        var initialUri = new Uri(currentUrl);
        var allowBearerToken = !string.IsNullOrWhiteSpace(requestOptions.BearerToken);

        for (var redirectCount = 0; redirectCount <= settings.MaxRedirects; redirectCount++)
        {
            var currentUri = new Uri(currentUrl);
            if (hostRateLimiter is not null)
            {
                await hostRateLimiter.WaitAsync(currentUri.IdnHost, settings.PerHostMinDelay, cancellationToken);
            }

            using var hopTimeoutCts = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            hopTimeoutCts.CancelAfter(settings.HttpRequestTimeout);
            var token = hopTimeoutCts.Token;
            try
            {
                await ssrfValidator.ResolveAndValidateHostAsync(currentUri.IdnHost, token);
            }
            catch (SsrfBlockedException)
            {
                logger.LogWarning("Blocked unsafe acquisition target host for URL {Url}", currentUrl);
                return Failure(currentUrl, null, "SSRF_BLOCKED", "Target URL is blocked by network security policy.", false);
            }

            using var request = new HttpRequestMessage(HttpMethod.Get, currentUri);
            request.Headers.UserAgent.ParseAdd(settings.UserAgent);
            if (!string.IsNullOrWhiteSpace(requestOptions.AcceptHeader))
            {
                request.Headers.Accept.ParseAdd(requestOptions.AcceptHeader);
            }

            if (allowBearerToken)
            {
                request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", requestOptions.BearerToken);
            }

            HttpResponseMessage response;
            try
            {
                response = await transport.SendAsync(request, token);
            }
            catch (SsrfBlockedException)
            {
                return Failure(currentUrl, null, "SSRF_BLOCKED", "Target URL is blocked by network security policy.", false);
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                return Failure(currentUrl, null, "TIMEOUT", "HTTP request timed out.", true);
            }
            catch (HttpRequestException ex) when (ex.InnerException is SsrfBlockedException)
            {
                return Failure(currentUrl, null, "SSRF_BLOCKED", "Target URL is blocked by network security policy.", false);
            }
            catch (HttpRequestException)
            {
                return Failure(currentUrl, null, "NETWORK_ERROR", "Network error occurred while fetching target URL.", true);
            }

            using (response)
            {
                var statusCode = (int)response.StatusCode;

                if (IsRedirectStatusCode(response.StatusCode))
                {
                    if (redirectCount >= settings.MaxRedirects)
                    {
                        return Failure(currentUrl, statusCode, "TOO_MANY_REDIRECTS", "Target URL exceeded maximum redirect hops.", false);
                    }

                    var location = response.Headers.Location;
                    if (location is null)
                    {
                        return Failure(currentUrl, statusCode, "INVALID_REDIRECT", "Redirect response did not specify a destination.", false);
                    }

                    string resolvedLocation;
                    try
                    {
                        resolvedLocation = location.IsAbsoluteUri
                            ? location.AbsoluteUri
                            : new Uri(currentUri, location).AbsoluteUri;
                    }
                    catch (UriFormatException)
                    {
                        return Failure(currentUrl, statusCode, "INVALID_REDIRECT", "Redirect destination is not a valid URI.", false);
                    }

                    if (!urlNormalizer.TryNormalizePublicHttpUrl(resolvedLocation, out var nextUrl, out var redirectUrlError))
                    {
                        return Failure(currentUrl, statusCode, redirectUrlError ?? "UNSAFE_REDIRECT", "Redirect destination is not a valid public HTTP/HTTPS URL.", false);
                    }

                    // Latch BearerToken off after any cross-origin redirect so it cannot be re-sent later.
                    if (allowBearerToken && !IsSameOrigin(initialUri, new Uri(nextUrl)))
                    {
                        allowBearerToken = false;
                    }

                    currentUrl = nextUrl;
                    continue;
                }

                if (!response.IsSuccessStatusCode)
                {
                    var transient = statusCode == StatusCodes.Status429TooManyRequests || statusCode >= 500;
                    return Failure(currentUrl, statusCode, "HTTP_ERROR", $"Target returned HTTP {statusCode}.", transient);
                }

                var mediaType = response.Content.Headers.ContentType?.MediaType;
                if (requestOptions.AllowedMediaTypes.Count > 0 &&
                    (string.IsNullOrWhiteSpace(mediaType) ||
                     !requestOptions.AllowedMediaTypes.Contains(mediaType, StringComparer.OrdinalIgnoreCase)))
                {
                    return Failure(currentUrl, statusCode, "UNSUPPORTED_CONTENT_TYPE", "Target returned an unsupported content type.", false);
                }

                if (response.Content.Headers.ContentLength is long contentLength &&
                    contentLength > requestOptions.MaxResponseBytes)
                {
                    return Failure(currentUrl, statusCode, "RESPONSE_TOO_LARGE", "Target response exceeded maximum allowed size.", false);
                }

                try
                {
                    await using var stream = await response.Content.ReadAsStreamAsync(token);
                    var buffer = new byte[8192];
                    using var memory = new MemoryStream();
                    int bytesRead;
                    while ((bytesRead = await stream.ReadAsync(buffer, token)) > 0)
                    {
                        if (memory.Length + bytesRead > requestOptions.MaxResponseBytes)
                        {
                            return Failure(currentUrl, statusCode, "RESPONSE_TOO_LARGE", "Target response exceeded maximum allowed size.", false);
                        }

                        memory.Write(buffer, 0, bytesRead);
                    }

                    return new SafeHttpFetchResult(
                        true,
                        currentUrl,
                        statusCode,
                        mediaType,
                        memory.ToArray(),
                        null,
                        null,
                        false);
                }
                catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
                {
                    return Failure(currentUrl, statusCode, "TIMEOUT", "HTTP response timed out while reading body.", true);
                }
                catch (HttpRequestException)
                {
                    return Failure(currentUrl, statusCode, "NETWORK_ERROR", "HTTP error occurred while reading response.", true);
                }
                catch (IOException)
                {
                    return Failure(currentUrl, statusCode, "NETWORK_ERROR", "Stream error occurred while reading response.", true);
                }
            }
        }

        return Failure(currentUrl, null, "TOO_MANY_REDIRECTS", "Target URL exceeded maximum redirect hops.", false);
    }

    private static bool IsSameOrigin(Uri left, Uri right) =>
        string.Equals(left.Scheme, right.Scheme, StringComparison.OrdinalIgnoreCase) &&
        string.Equals(left.IdnHost, right.IdnHost, StringComparison.OrdinalIgnoreCase) &&
        GetEffectivePort(left) == GetEffectivePort(right);

    private static int GetEffectivePort(Uri uri)
    {
        if (!uri.IsDefaultPort)
        {
            return uri.Port;
        }

        return uri.Scheme.Equals(Uri.UriSchemeHttps, StringComparison.OrdinalIgnoreCase) ? 443 : 80;
    }

    private static bool IsRedirectStatusCode(HttpStatusCode statusCode) =>
        statusCode is HttpStatusCode.MovedPermanently
            or HttpStatusCode.Found
            or HttpStatusCode.SeeOther
            or HttpStatusCode.TemporaryRedirect
            or HttpStatusCode.PermanentRedirect;

    private static SafeHttpFetchResult Failure(
        string finalUrl,
        int? statusCode,
        string errorCode,
        string message,
        bool isTransient) =>
        new(false, finalUrl, statusCode, null, [], errorCode, message, isTransient);
}
