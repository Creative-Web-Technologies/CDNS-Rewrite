using Cdns.Application.Interfaces;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.ExternalServices;

/// <summary>
/// Development only (see <see cref="EregSetup"/>). Accepts one shared password, from
/// Ereg:FakeValidPassword. There is no default: when it is missing or a placeholder, the check is
/// unavailable and nothing is accepted.
/// </summary>
internal sealed class FakeEregService(EregSetup setup) : IEregService
{
    public Task<bool> ValidateMasterActivation(string username, string password) =>
        setup.FakePassword is null
            ? throw new EregUnavailableException($"{EregSetup.FakePasswordKey} is not set.")
            : Task.FromResult(password == setup.FakePassword);
}

/// <summary>
/// Runs outside Development while eReg is not configured. It cannot judge a password, so it answers
/// "unavailable" and not "wrong": no login attempt is used, and nobody is locked out by it.
/// </summary>
internal sealed class ClosedEregService(ILogger<ClosedEregService> logger) : IEregService
{
    public Task<bool> ValidateMasterActivation(string username, string password)
    {
        logger.LogError(
            "A Master tried to complete a first login, but eReg is not configured. Set {ApiUrlKey} and {SecretKey}.",
            EregSetup.ApiUrlKey, EregSetup.SecretKey);
        throw new EregUnavailableException("eReg is not configured.");
    }
}
