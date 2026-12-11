using Cdns.Infrastructure.Security;
using Cdns.Infrastructure.Services.Auth;

namespace Cdns.Infrastructure.Tests.AuthLimits;

/// <summary>OTP limits for password reset and signup. Cache and clock only; no database.</summary>
public class OtpChallengeStoreTests
{
    private readonly ManualClock _clock = new();
    private readonly OtpChallengeStore _store;

    public OtpChallengeStoreTests() => _store = new OtpChallengeStore(TestCache.Create(), _clock);

    private static string Wrong(int code) => code == 999_999 ? "100000" : (code + 1).ToString();

    // ── Validity and expiry ──────────────────────────────────────────────

    [Fact]
    public void CorrectCode_IsValid()
    {
        var code = _store.Issue("k");
        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", code.ToString(), consume: true));
    }

    [Fact]
    public void NoEntry_IsInvalid_FailClosed()
    {
        Assert.Equal(OtpCheckResult.Invalid, _store.Check("never-issued", "123456", consume: false));
    }

    [Fact]
    public void Code_ValidJustBeforeTenMinutes_InvalidAtTenMinutes()
    {
        var code = _store.Issue("k").ToString();

        _clock.Advance(TimeSpan.FromMinutes(10) - TimeSpan.FromSeconds(1));
        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", code, consume: false));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code, consume: true));
    }

    [Fact]
    public void NewCode_ReplacesOldOne()
    {
        var first = _store.Issue("k").ToString();
        int second;
        do { second = _store.Issue("k"); } while (second.ToString() == first);

        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", first, consume: false));
        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", second.ToString(), consume: true));
    }

    // ── Attempt limit ────────────────────────────────────────────────────

    [Fact]
    public void FourWrongAttempts_ThenRightCode_IsValid()
    {
        var code = _store.Issue("k");
        for (var i = 0; i < 4; i++)
            Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", Wrong(code), consume: false));

        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", code.ToString(), consume: true));
    }

    [Fact]
    public void SixthAttempt_IsRefused_EvenWithRightCode()
    {
        var code = _store.Issue("k");
        for (var i = 0; i < OtpChallengeStore.MaxWrongAttempts; i++)
            Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", Wrong(code), consume: false));

        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code.ToString(), consume: true));
    }

    [Theory]
    [InlineData("")]
    [InlineData("12345")]
    [InlineData("abcdef")]
    [InlineData(null)]
    public void MalformedCodes_CountAsAttempts(string? malformed)
    {
        var code = _store.Issue("k");
        for (var i = 0; i < OtpChallengeStore.MaxWrongAttempts; i++)
            _store.Check("k", malformed, consume: false);

        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code.ToString(), consume: true));
    }

    [Fact]
    public void VerifyOtpAndResetPassword_ShareOneAttemptCount()
    {
        // verify-otp checks without consuming, reset-password consumes; both use ResetOtp(user).
        var key = AuthCacheKeys.ResetOtp("member@example.com");
        var code = _store.Issue(key);

        for (var i = 0; i < 3; i++) _store.Check(key, Wrong(code), consume: false); // verify-otp
        for (var i = 0; i < 2; i++) _store.Check(key, Wrong(code), consume: true);  // reset-password

        Assert.Equal(OtpCheckResult.Invalid, _store.Check(key, code.ToString(), consume: false));
        Assert.Equal(OtpCheckResult.Invalid, _store.Check(key, code.ToString(), consume: true));
    }

    // ── Single use ───────────────────────────────────────────────────────

    [Fact]
    public void ConsumedCode_CannotBeReused()
    {
        var code = _store.Issue("k").ToString();
        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", code, consume: true));
        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code, consume: true));
        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code, consume: false));
    }

    [Fact]
    public void CheckWithoutConsume_LeavesCodeUsable()
    {
        var code = _store.Issue("k").ToString();
        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", code, consume: false));
        Assert.Equal(OtpCheckResult.Valid, _store.Check("k", code, consume: true));
    }

    [Fact]
    public void RevokedCode_IsInvalid()
    {
        var code = _store.Issue("k").ToString();
        _store.Revoke("k");
        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code, consume: true));
    }

    // ── Parallel requests ────────────────────────────────────────────────

    [Fact]
    public async Task ParallelWrongGuesses_StillKillTheCodeAtFive()
    {
        var code = _store.Issue("k");
        var wrong = Wrong(code);

        await Task.WhenAll(Enumerable.Range(0, 200)
            .Select(_ => Task.Run(() => _store.Check("k", wrong, consume: false))));

        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code.ToString(), consume: true));
    }

    [Fact]
    public async Task ParallelGuessesAcrossManyCodes_AtMostFiveWrongBeforeDeath()
    {
        // 100 parallel guesses mixing wrong codes and the right one: the right code can only
        // succeed if fewer than five wrong guesses were counted before it.
        var code = _store.Issue("k");
        var guesses = Enumerable.Range(0, 100)
            .Select(i => i == 50 ? code.ToString() : Wrong(code))
            .ToArray();

        var results = await Task.WhenAll(guesses
            .Select(g => Task.Run(() => (Guess: g, Result: _store.Check("k", g, consume: true)))));

        Assert.All(results.Where(r => r.Guess != code.ToString()),
            r => Assert.Equal(OtpCheckResult.Invalid, r.Result));
        Assert.True(results.Count(r => r.Result == OtpCheckResult.Valid) <= 1);
        Assert.Equal(OtpCheckResult.Invalid, _store.Check("k", code.ToString(), consume: true));
    }

    [Fact]
    public async Task ParallelCorrectGuesses_OnlyOneConsumes()
    {
        var code = _store.Issue("k").ToString();

        var results = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => Task.Run(() => _store.Check("k", code, consume: true))));

        Assert.Equal(1, results.Count(r => r == OtpCheckResult.Valid));
    }

    // ── Send limits ──────────────────────────────────────────────────────

    [Fact]
    public void Resend_WithinSixtySeconds_IsRefused_WithRetryAfter()
    {
        Assert.True(_store.TryRecordSend("s").Allowed);

        _clock.Advance(TimeSpan.FromSeconds(20));
        var refused = _store.TryRecordSend("s");
        Assert.False(refused.Allowed);
        Assert.Equal(40, refused.RetryAfterSeconds);

        _clock.Advance(TimeSpan.FromSeconds(40));
        Assert.True(_store.TryRecordSend("s").Allowed);
    }

    [Fact]
    public void SixthSendInAnHour_IsRefused_UntilTheWindowMoves()
    {
        for (var i = 0; i < OtpChallengeStore.MaxSendsPerHour; i++)
        {
            Assert.True(_store.TryRecordSend("s").Allowed);
            _clock.Advance(TimeSpan.FromSeconds(61));
        }

        // 5 sends spread over ~5 minutes: the cooldown has passed but the hourly cap has not.
        var refused = _store.TryRecordSend("s");
        Assert.False(refused.Allowed);
        Assert.True(refused.RetryAfterSeconds > 60);

        // The first send leaves the window one hour after it was made.
        _clock.Advance(TimeSpan.FromHours(1) - TimeSpan.FromSeconds(61 * 5) + TimeSpan.FromSeconds(1));
        Assert.True(_store.TryRecordSend("s").Allowed);
    }

    [Fact]
    public void RefusedSends_DoNotCountTowardTheCap()
    {
        Assert.True(_store.TryRecordSend("s").Allowed);
        for (var i = 0; i < 10; i++) Assert.False(_store.TryRecordSend("s").Allowed);

        for (var i = 0; i < OtpChallengeStore.MaxSendsPerHour - 1; i++)
        {
            _clock.Advance(TimeSpan.FromSeconds(61));
            Assert.True(_store.TryRecordSend("s").Allowed);
        }
    }

    [Fact]
    public async Task ParallelSends_OnlyOneGetsThrough()
    {
        var permits = await Task.WhenAll(Enumerable.Range(0, 50)
            .Select(_ => Task.Run(() => _store.TryRecordSend("s"))));

        Assert.Equal(1, permits.Count(p => p.Allowed));
    }

    [Fact]
    public void SendLimits_AreSeparatePerKey()
    {
        Assert.True(_store.TryRecordSend("a").Allowed);
        Assert.True(_store.TryRecordSend("b").Allowed);
    }

    // ── Key normalization ────────────────────────────────────────────────

    [Fact]
    public void EmailKeys_AreNormalized()
    {
        Assert.Equal(AuthCacheKeys.ResetOtp("member@example.com"), AuthCacheKeys.ResetOtp("  Member@Example.COM "));
        Assert.Equal(AuthCacheKeys.ResetSends("member@example.com"), AuthCacheKeys.ResetSends("MEMBER@example.com"));
        Assert.Equal(AuthCacheKeys.SignupSends("new@example.com"), AuthCacheKeys.SignupSends(" New@Example.com"));
    }

    [Fact]
    public void CooldownApplies_AcrossEmailCasing()
    {
        Assert.True(_store.TryRecordSend(AuthCacheKeys.ResetSends("member@example.com")).Allowed);
        Assert.False(_store.TryRecordSend(AuthCacheKeys.ResetSends("MEMBER@Example.com ")).Allowed);
    }
}
