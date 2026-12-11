using Cdns.Infrastructure.Security;

namespace Cdns.Infrastructure.Tests.AuthLimits;

/// <summary>The signup pass issued by verify-tin. Cache and clock only; no database.</summary>
public class SignupPassStoreTests
{
    private const string Tin = "123456789";
    private readonly ManualClock _clock = new();
    private readonly SignupPassStore _store;

    public SignupPassStoreTests() => _store = new SignupPassStore(TestCache.Create(), _clock);

    [Fact]
    public void Pass_ForItsOwnTin_IsAccepted()
    {
        var pass = _store.Issue(Tin);
        Assert.Equal(SignupPassCheck.Ok, _store.TryUse(pass, Tin));
    }

    [Fact]
    public void Pass_IsRandomAndLong()
    {
        var a = _store.Issue(Tin);
        var b = _store.Issue(Tin);
        Assert.NotEqual(a, b);
        Assert.True(a.Length >= 43); // 32 random bytes, base64url
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("not-a-pass-that-was-issued")]
    public void MissingOrUnknownPass_IsRejected(string? pass)
    {
        Assert.Equal(SignupPassCheck.Missing, _store.TryUse(pass, Tin));
    }

    [Fact]
    public void OversizedPass_IsRejected()
    {
        Assert.Equal(SignupPassCheck.Missing, _store.TryUse(new string('a', 10_000), Tin));
    }

    [Fact]
    public void Pass_ForAnotherTin_IsRejected()
    {
        var pass = _store.Issue(Tin);
        Assert.Equal(SignupPassCheck.WrongTin, _store.TryUse(pass, "987654321"));
    }

    [Fact]
    public void WrongTinCalls_SpendUses()
    {
        var pass = _store.Issue(Tin);
        for (var i = 0; i < SignupPassStore.MaxUses; i++)
            _store.TryUse(pass, "987654321");

        Assert.Equal(SignupPassCheck.UsedUp, _store.TryUse(pass, Tin));
    }

    [Fact]
    public void SixthRegisterCall_IsRejected_AsUsedUp()
    {
        var pass = _store.Issue(Tin);
        for (var i = 0; i < SignupPassStore.MaxUses; i++)
            Assert.Equal(SignupPassCheck.Ok, _store.TryUse(pass, Tin));

        Assert.Equal(SignupPassCheck.UsedUp, _store.TryUse(pass, Tin));
    }

    [Fact]
    public void Pass_ExpiresAfterFifteenMinutes()
    {
        var pass = _store.Issue(Tin);

        _clock.Advance(TimeSpan.FromMinutes(15) - TimeSpan.FromSeconds(1));
        Assert.Equal(SignupPassCheck.Ok, _store.TryUse(pass, Tin));

        _clock.Advance(TimeSpan.FromSeconds(1));
        Assert.Equal(SignupPassCheck.Expired, _store.TryUse(pass, Tin));
        Assert.Equal(SignupPassCheck.Missing, _store.TryUse(pass, Tin));
    }

    [Fact]
    public async Task ParallelRegisterCalls_GetAtMostFiveUses()
    {
        var pass = _store.Issue(Tin);

        var results = await Task.WhenAll(Enumerable.Range(0, 100)
            .Select(_ => Task.Run(() => _store.TryUse(pass, Tin))));

        Assert.Equal(SignupPassStore.MaxUses, results.Count(r => r == SignupPassCheck.Ok));
        Assert.All(results.Where(r => r != SignupPassCheck.Ok), r => Assert.Equal(SignupPassCheck.UsedUp, r));
    }
}
