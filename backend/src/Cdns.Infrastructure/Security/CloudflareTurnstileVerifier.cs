using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Cdns.Application.Security;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Security;

public sealed class CloudflareTurnstileVerifier(
    HttpClient httpClient,
    IConfiguration configuration,
    ILogger<CloudflareTurnstileVerifier> logger) : ICloudflareTurnstileVerifier
{
    private const string VerificationUrl = "https://challenges.cloudflare.com/turnstile/v0/siteverify";

    public async Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(token))
        {
            return false;
        }

        var secret = configuration["Turnstile:SecretKey"];
        if (string.IsNullOrWhiteSpace(secret))
        {
            logger.LogError("Turnstile:SecretKey is not configured; rejecting verification.");
            return false;
        }

        var form = new Dictionary<string, string>
        {
            ["secret"] = secret,
            ["response"] = token
        };
        if (!string.IsNullOrWhiteSpace(remoteIp))
        {
            form["remoteip"] = remoteIp;
        }

        using var content = new FormUrlEncodedContent(form);
        HttpResponseMessage response;
        try
        {
            response = await httpClient.PostAsync(VerificationUrl, content, ct);
        }
        catch (HttpRequestException exception)
        {
            logger.LogWarning(exception, "Cloudflare Turnstile verification is unreachable; rejecting request.");
            return false;
        }
        catch (OperationCanceledException exception) when (!ct.IsCancellationRequested)
        {
            logger.LogWarning(exception, "Cloudflare Turnstile verification timed out; rejecting request.");
            return false;
        }

        using (response)
        {
            if (!response.IsSuccessStatusCode)
            {
                logger.LogInformation(
                    "Cloudflare Turnstile verification returned HTTP {StatusCode}; rejecting request.",
                    (int)response.StatusCode);
                return false;
            }

            SiteVerifyResponse? result;
            try
            {
                result = await response.Content.ReadFromJsonAsync<SiteVerifyResponse>(cancellationToken: ct);
            }
            catch (JsonException exception)
            {
                logger.LogWarning(exception, "Cloudflare Turnstile returned an invalid response; rejecting request.");
                return false;
            }

            if (result?.Success == true)
            {
                return true;
            }

            logger.LogInformation(
                "Cloudflare Turnstile verification failed with error codes {ErrorCodes}.",
                JsonSerializer.Serialize(result?.ErrorCodes ?? []));
            return false;
        }
    }

    private sealed class SiteVerifyResponse
    {
        [JsonPropertyName("success")]
        public bool Success { get; init; }

        [JsonPropertyName("error-codes")]
        public string[]? ErrorCodes { get; init; }
    }
}
