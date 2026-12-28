using Cdns.Infrastructure.Security;
using Microsoft.AspNetCore.Http;

namespace Cdns.Infrastructure.Tests.Security;

public class SecretTokenTests
{
    [Fact]
    public void New_Is256RandomBits_SafeInACookie_AndNeverRepeats()
    {
        var tokens = Enumerable.Range(0, 1000).Select(_ => SecretToken.New()).ToList();

        Assert.All(tokens, t => Assert.Matches("^[A-Za-z0-9_-]{43}$", t));
        Assert.Equal(1000, tokens.Distinct().Count());
    }

    [Fact]
    public void Hash_IsSha256()
    {
        // The published SHA-256 of "abc", in Base64Url.
        var expected = Convert.ToBase64String(Convert.FromHexString(
            "ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad")).TrimEnd('=').Replace('+', '-').Replace('/', '_');

        Assert.Equal(expected, SecretToken.Hash("abc"));
        Assert.Equal(SecretToken.HashLength, expected.Length);
    }

    [Fact]
    public void Hash_RefusesMissingAndOversizedValues()
    {
        Assert.Null(SecretToken.Hash(null));
        Assert.Null(SecretToken.Hash(""));
        Assert.NotNull(SecretToken.Hash(new string('a', SecretToken.MaxLength)));
        Assert.Null(SecretToken.Hash(new string('a', SecretToken.MaxLength + 1)));
    }

    [Fact]
    public void HashFromCookie_ReadsOnlyTheSessionCookie()
    {
        var request = new DefaultHttpContext().Request;
        Assert.Null(SecretToken.HashFromCookie(null));
        Assert.Null(SecretToken.HashFromCookie(request));

        request.Headers.Cookie = "other=abc";
        Assert.Null(SecretToken.HashFromCookie(request));

        request.Headers.Cookie = "other=x; session_id=abc";
        Assert.Equal(SecretToken.Hash("abc"), SecretToken.HashFromCookie(request));
    }
}
