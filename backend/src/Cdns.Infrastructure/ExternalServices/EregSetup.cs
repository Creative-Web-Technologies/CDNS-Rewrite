using System.Text.RegularExpressions;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.ExternalServices;

public enum EregMode
{
    /// <summary>eReg is not configured: every check answers "unavailable".</summary>
    Closed,
    /// <summary>Development only.</summary>
    Fake,
    Real
}

/// <summary>
/// Decides, once at startup, which eReg service runs. Development always uses the fake. Every other
/// environment uses the real one when Ereg:ApiUrl and Ereg:Secret are usable, otherwise the closed one.
/// </summary>
public sealed partial class EregSetup
{
    public const string ApiUrlKey = "Ereg:ApiUrl";
    public const string SecretKey = "Ereg:Secret";
    public const string FakePasswordKey = "Ereg:FakeValidPassword";

    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(10);

    public EregMode Mode { get; private init; }

    /// <summary>What to fix, naming settings but never their values. Null when nothing is wrong.</summary>
    public string? Warning { get; private init; }

    internal Uri? ApiUrl { get; private init; }
    internal string? Secret { get; private init; }

    /// <summary>Null when the setting is missing or a placeholder; the fake then accepts nothing.</summary>
    internal string? FakePassword { get; private init; }

    public static EregSetup From(IConfiguration configuration, IHostEnvironment environment)
    {
        if (environment.IsDevelopment())
        {
            var fakePassword = Usable(configuration[FakePasswordKey]);
            return new EregSetup
            {
                Mode = EregMode.Fake,
                FakePassword = fakePassword,
                Warning = fakePassword is not null ? null :
                    $"{FakePasswordKey} is missing or still a placeholder. The fake eReg accepts no password until it is set."
            };
        }

        var problems = new List<string>();

        var url = Usable(configuration[ApiUrlKey]);
        Uri? apiUrl = null;
        if (url is null)
            problems.Add($"{ApiUrlKey} is missing or still a placeholder.");
        else if (!Uri.TryCreate(url, UriKind.Absolute, out apiUrl) || apiUrl.Scheme != Uri.UriSchemeHttps)
            problems.Add($"{ApiUrlKey} must be a full https:// address.");
        else if (IsPlaceholder(apiUrl.Host))
            problems.Add($"{ApiUrlKey} is missing or still a placeholder.");

        var secret = Usable(configuration[SecretKey]);
        if (secret is null)
            problems.Add($"{SecretKey} is missing or still a placeholder.");

        return problems.Count == 0
            ? new EregSetup { Mode = EregMode.Real, ApiUrl = apiUrl, Secret = secret }
            : new EregSetup
            {
                Mode = EregMode.Closed,
                Warning = $"eReg is not configured, so no Master can complete a first login. {string.Join(" ", problems)}"
            };
    }

    public void LogStartupWarning(ILogger logger)
    {
        if (Warning is not null)
            logger.LogWarning("{EregWarning}", Warning);
    }

    private static string? Usable(string? value) =>
        string.IsNullOrWhiteSpace(value) || IsPlaceholder(value) ? null : value;

    private static bool IsPlaceholder(string value) => PlaceholderPattern().IsMatch(value);

    // The styles used in the example files ("your_...", "replace-with-..."), and the usual others.
    [GeneratedRegex(@"^\s*(<.*>|(your|replace|change|insert|enter)[-_ ].*|changeme|todo|x{3,})\s*$|placeholder",
        RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)]
    private static partial Regex PlaceholderPattern();
}
