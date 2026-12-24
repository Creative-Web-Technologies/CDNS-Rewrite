using System.Net.Http.Headers;
using System.Security.Cryptography;
using System.Text;
using Cdns.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// The real eReg check: one signed POST, never retried. Only the literal answers true and false
/// judge the credentials; everything else is <see cref="EregUnavailableException"/>. Logs hold the
/// status code at most, never the username, password, secret, signature or a body.
/// </summary>
internal sealed class EregService(HttpClient http, EregSetup setup, ILogger<EregService> logger) : IEregService
{
    public async Task<bool> ValidateMasterActivation(string username, string password)
    {
        var body = Encoding.UTF8.GetBytes(BuildBody(username, password));

        using var request = new HttpRequestMessage(HttpMethod.Post, setup.ApiUrl);
        request.Content = new ByteArrayContent(body);
        request.Content.Headers.ContentType = new MediaTypeHeaderValue("application/json", "utf-8");
        request.Headers.Add("SIGNATURE", Sign(body, setup.Secret!));

        try
        {
            // The whole response is buffered here, so the client timeout covers the body too.
            using var response = await http.SendAsync(request);
            var status = (int)response.StatusCode;
            if (!response.IsSuccessStatusCode)
            {
                logger.LogWarning("eReg answered HTTP {StatusCode}; the check is unavailable.", status);
                throw new EregUnavailableException($"eReg answered HTTP {status}.");
            }

            var answer = await response.Content.ReadAsByteArrayAsync();
            switch (Encoding.UTF8.GetString(answer).Trim())
            {
                case "true": return true;
                case "false": return false;
            }

            logger.LogWarning("eReg answered HTTP {StatusCode} with an unexpected body; the check is unavailable.", status);
            throw new EregUnavailableException("eReg gave an unexpected answer.");
        }
        catch (OperationCanceledException)
        {
            logger.LogWarning("eReg did not answer in time; the check is unavailable.");
            throw new EregUnavailableException("eReg did not answer in time.");
        }
        catch (HttpRequestException)
        {
            logger.LogWarning("eReg could not be reached; the check is unavailable.");
            throw new EregUnavailableException("eReg could not be reached.");
        }
    }

    /// <summary>
    /// The exact text legacy sent: CRLF line breaks, 4-space indent, no trailing newline. eReg signs
    /// these bytes too, so a JSON serializer must not be used: it would change them.
    /// </summary>
    internal static string BuildBody(string username, string password) =>
        "{\r\n    \"username\": \"" + Escape(username) + "\",\r\n    \"password\": \"" + Escape(password) + "\"\r\n}";

    internal static string Sign(byte[] body, string secret) =>
        Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));

    /// <summary>
    /// Escapes only what JSON does not allow inside a string: quotes, backslashes and U+0000 to
    /// U+001F. Legacy escaped nothing; every other character is sent exactly as legacy sent it.
    /// </summary>
    private static string Escape(string value)
    {
        var text = new StringBuilder(value.Length);
        foreach (var c in value)
        {
            if (c is '"' or '\\')
                text.Append('\\').Append(c);
            else if (c < ' ')
                text.Append("\\u").Append(((int)c).ToString("x4"));
            else
                text.Append(c);
        }
        return text.ToString();
    }
}
