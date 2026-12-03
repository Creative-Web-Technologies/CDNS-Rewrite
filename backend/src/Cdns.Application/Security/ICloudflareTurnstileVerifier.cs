namespace Cdns.Application.Security;

public interface ICloudflareTurnstileVerifier
{
    Task<bool> VerifyAsync(string token, string? remoteIp, CancellationToken ct);
}
