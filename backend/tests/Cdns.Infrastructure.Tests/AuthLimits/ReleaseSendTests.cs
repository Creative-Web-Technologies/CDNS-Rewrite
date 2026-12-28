using Cdns.Infrastructure.Security;

namespace Cdns.Infrastructure.Tests.AuthLimits;

/// <summary>ReleaseSend: an undelivered email gives back both the cooldown and the hourly slot.</summary>
public class ReleaseSendTests
{
    private readonly ManualClock _clock = new();
    private readonly OtpChallengeStore _store;

    public ReleaseSendTests() => _store = new OtpChallengeStore(TestCache.Create(), _clock);

    [Fact]
    public void Release_FreesCooldown_AtOnce()
    {
        var permit = _store.TryRecordSend("s");
        Assert.False(_store.TryRecordSend("s").Allowed); // cooldown running

        _store.ReleaseSend("s", permit);

        Assert.True(_store.TryRecordSend("s").Allowed);
    }

    [Fact]
    public void FiveFailedSends_DoNotUseUpHourlyCap()
    {
        for (var i = 0; i < OtpChallengeStore.MaxSendsPerHour; i++)
        {
            var permit = _store.TryRecordSend("s");
            Assert.True(permit.Allowed);
            _store.ReleaseSend("s", permit);
        }

        // All five hourly sends are still available, spaced past the cooldown.
        for (var i = 0; i < OtpChallengeStore.MaxSendsPerHour; i++)
        {
            Assert.True(_store.TryRecordSend("s").Allowed);
            _clock.Advance(OtpChallengeStore.ResendCooldown);
        }

        Assert.False(_store.TryRecordSend("s").Allowed); // the sixth real send is over the cap
    }

    [Fact]
    public void Release_RemovesOnlyItsOwnSend()
    {
        var first = _store.TryRecordSend("s");
        _clock.Advance(OtpChallengeStore.ResendCooldown);
        Assert.True(_store.TryRecordSend("s").Allowed); // second send, now in cooldown

        _store.ReleaseSend("s", first);

        Assert.False(_store.TryRecordSend("s").Allowed); // the second send's cooldown still holds
    }

    [Fact]
    public void RefusedPermit_OrSecondRelease_ChangesNothing()
    {
        var granted = _store.TryRecordSend("s");
        var refused = _store.TryRecordSend("s");
        Assert.False(refused.Allowed);

        _store.ReleaseSend("s", refused);
        Assert.False(_store.TryRecordSend("s").Allowed);

        _store.ReleaseSend("s", granted);
        _store.ReleaseSend("s", granted);
        Assert.True(_store.TryRecordSend("s").Allowed);
    }

    [Fact]
    public void Release_OtherKey_ChangesNothing()
    {
        var a = _store.TryRecordSend("a");
        _clock.Advance(TimeSpan.FromSeconds(1));
        _store.TryRecordSend("b");

        _store.ReleaseSend("b", a);

        Assert.False(_store.TryRecordSend("b").Allowed);
    }
}
