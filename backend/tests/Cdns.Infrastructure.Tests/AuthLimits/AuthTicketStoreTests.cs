using Cdns.Infrastructure.Security;

namespace Cdns.Infrastructure.Tests.AuthLimits;

/// <summary>
/// Single-use tickets: the master activation ticket and the signup "OTP verified" grant.
/// Cache and clock only; no database.
/// </summary>
public class AuthTicketStoreTests
{
    private const string Purpose = AuthTicketStore.MasterActivation;
    private static readonly TimeSpan Fifteen = TimeSpan.FromMinutes(15);

    private readonly ManualClock _clock = new();
    private readonly AuthTicketStore _store;

    public AuthTicketStoreTests() => _store = new AuthTicketStore(TestCache.Create(), _clock);

    [Fact]
    public void IssuedTicket_IsRandomAndCarriesItsSubject()
    {
        var a = _store.Issue(Purpose, "42", Fifteen);
        var b = _store.Issue(Purpose, "42", Fifteen);
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 43);

        Assert.True(_store.TryPeek(Purpose, a, out var subject));
        Assert.Equal("42", subject);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("00000000-0000-0000-0000-000000000001")]
    public void UnknownTicket_IsInvalid_FailClosed(string? ticket)
    {
        Assert.False(_store.TryPeek(Purpose, ticket, out _));
        Assert.False(_store.TryClaim(Purpose, ticket, out _));
    }

    [Fact]
    public void Ticket_IsScopedToItsPurpose()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);
        Assert.False(_store.TryClaim(AuthTicketStore.SignupVerified, t, out _));
    }

    [Fact]
    public void Ticket_ExpiresAfterItsLifetime()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);

        _clock.Advance(Fifteen - TimeSpan.FromSeconds(1));
        Assert.True(_store.TryPeek(Purpose, t, out _));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.False(_store.TryPeek(Purpose, t, out _));
        Assert.False(_store.TryClaim(Purpose, t, out _));
    }

    [Fact]
    public void Peek_DoesNotUseTheTicket()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);
        Assert.True(_store.TryPeek(Purpose, t, out _));
        Assert.True(_store.TryPeek(Purpose, t, out _));
        Assert.True(_store.TryClaim(Purpose, t, out _));
    }

    [Fact]
    public void ClaimedTicket_CannotBeClaimedOrPeekedAgain()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);
        Assert.True(_store.TryClaim(Purpose, t, out _));
        Assert.False(_store.TryClaim(Purpose, t, out _));
        Assert.False(_store.TryPeek(Purpose, t, out _));
    }

    [Fact]
    public void ReleasedTicket_CanBeRetried()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);
        Assert.True(_store.TryClaim(Purpose, t, out _));

        _store.Release(Purpose, t);

        Assert.True(_store.TryClaim(Purpose, t, out var subject));
        Assert.Equal("42", subject);
    }

    [Fact]
    public void CompletedTicket_CannotBeReused()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);
        Assert.True(_store.TryClaim(Purpose, t, out _));

        _store.Complete(Purpose, t);
        _store.Release(Purpose, t); // a late release must not bring it back

        Assert.False(_store.TryClaim(Purpose, t, out _));
        Assert.False(_store.TryPeek(Purpose, t, out _));
    }

    [Fact]
    public async Task ParallelClaims_OnlyOneWins()
    {
        var t = _store.Issue(Purpose, "42", Fifteen);

        var results = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(i => Task.Run(() => _store.TryClaim(Purpose, t, out _))));

        Assert.Equal(1, results.Count(r => r));
    }

    [Fact]
    public void SignupVerifiedGrant_GetsAFreshFifteenMinutes_FromVerification()
    {
        // The OTP was issued at t0 and verified 9 minutes later (1 minute of the code's 10 left).
        _clock.Advance(TimeSpan.FromMinutes(9));
        const string token = "temp-signup-token";
        _store.Grant(AuthTicketStore.SignupVerified, token, "new@example.com", Fifteen);

        // 14 minutes after verification (23 after the code) set-password is still open.
        _clock.Advance(TimeSpan.FromMinutes(14));
        Assert.True(_store.TryPeek(AuthTicketStore.SignupVerified, token, out _));

        _clock.Advance(TimeSpan.FromMinutes(1));
        Assert.False(_store.TryClaim(AuthTicketStore.SignupVerified, token, out _));
    }
}
