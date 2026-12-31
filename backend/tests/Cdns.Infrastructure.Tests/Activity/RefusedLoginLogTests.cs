using System.Net;
using System.Text.RegularExpressions;
using Cdns.Domain.Enums;
using Cdns.Infrastructure.Services.Activity;
using Cdns.Infrastructure.Tests.AuthLimits;
using Cdns.Infrastructure.Tests.Email;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Tests.Activity;

/// <summary>The application log line for a failed login on an unknown or inactive account.</summary>
public class RefusedLoginLogTests
{
    private readonly ManualClock _clock = new();
    private readonly ListLogger<RefusedLoginLog> _lines = new();

    private RefusedLoginLog NewLog(HttpContext? context = null) =>
        new(new HttpContextAccessor { HttpContext = context }, _lines, _clock);

    private string[] Listed => _lines.Lines.Select(l => l.Text).Where(t => t.StartsWith("Login refused")).ToArray();

    private static string TagIn(string line) => Regex.Match(line, "name tag ([0-9a-f]{8})$").Groups[1].Value;

    [Fact]
    public void Line_HoldsReasonMemberIpAndTag_ButNeverTheNameOrTheBrowser()
    {
        var context = new DefaultHttpContext();
        context.Connection.RemoteIpAddress = IPAddress.Parse("10.1.2.3");
        context.Request.Headers.UserAgent = "Browser-Text/1.0";
        var log = NewLog(context);

        log.Record("MyTypedPassw0rd!", memberId: null, status: null);
        log.Record("someone@x.lk", memberId: 42, status: UserStatusType.Suspended);

        Assert.Equal(2, _lines.Lines.Count);
        Assert.Matches("^Login refused: UnknownUser, member none, IP 10.1.2.3, name tag [0-9a-f]{8}$", _lines.Lines[0].Text);
        Assert.Matches("^Login refused: Suspended, member 42, IP 10.1.2.3, name tag [0-9a-f]{8}$", _lines.Lines[1].Text);
        Assert.All(_lines.Lines, l => Assert.Equal(LogLevel.Warning, l.Level));
        foreach (var hidden in new[] { "MyTypedPassw0rd!", "mytypedpassw0rd!", "someone", "x.lk", "Browser-Text" })
            Assert.DoesNotContain(hidden, _lines.All);
    }

    [Fact]
    public void Tag_IsTheSameForOneName_AndDiffersByNameAndByProcess()
    {
        var log = NewLog();
        foreach (var name in new[] { "Someone@X.lk", "  someone@x.lk\t", "other@x.lk" })
            log.Record(name, null, null);
        NewLog().Record("someone@x.lk", null, null); // another process: another key

        var tags = Listed.Select(TagIn).ToArray();
        Assert.Equal(tags[0], tags[1]);
        Assert.NotEqual(tags[0], tags[2]);
        Assert.NotEqual(tags[0], tags[3]);
    }

    [Fact]
    public void After60InAMinute_TheRestAreCounted_AndTheNextMinuteSaysHowMany()
    {
        var log = NewLog();
        for (var i = 0; i < 100; i++) log.Record($"user{i}@x.lk", null, null);

        Assert.Equal(60, Listed.Length);
        Assert.Equal(61, _lines.Lines.Count); // and one line saying the limit was reached
        Assert.Contains("limit of 60 lines a minute reached", _lines.Lines[^1].Text);

        _clock.Advance(TimeSpan.FromSeconds(59));
        log.Record("late@x.lk", null, null);
        Assert.Equal(61, _lines.Lines.Count);

        _clock.Advance(TimeSpan.FromSeconds(1));
        log.Record("next@x.lk", null, null);
        Assert.Contains("41 more were not listed", _lines.Lines[^2].Text);
        Assert.Equal(61, Listed.Length);

        // Said once: a quiet minute has nothing to report.
        _clock.Advance(TimeSpan.FromMinutes(1));
        log.Record("quiet@x.lk", null, null);
        Assert.Equal(64, _lines.Lines.Count);
    }

    [Fact]
    public void Exactly60InAMinute_SkipsNothing()
    {
        var log = NewLog();
        for (var i = 0; i < 60; i++) log.Record("a@x.lk", null, null);
        _clock.Advance(TimeSpan.FromMinutes(1));
        log.Record("a@x.lk", null, null);

        Assert.Equal(61, _lines.Lines.Count);
        Assert.Equal(61, Listed.Length);
    }

    [Fact]
    public void ClockSetBack_StartsANewMinute_InsteadOfStayingSilent()
    {
        var log = NewLog();
        for (var i = 0; i < 61; i++) log.Record("a@x.lk", null, null);
        _clock.Advance(TimeSpan.FromHours(-1));

        log.Record("a@x.lk", null, null);

        Assert.Equal(61, Listed.Length);
    }

    [Fact]
    public void ParallelFailures_NeverPassTheLimit()
    {
        var counting = new CountingLogger();
        var log = new RefusedLoginLog(new HttpContextAccessor(), counting, _clock);

        Parallel.For(0, 1000, i => log.Record($"user{i}@x.lk", null, null));

        Assert.Equal(RefusedLoginLog.MaxLinesPerMinute + 1, counting.Count);
    }

    [Theory]
    [InlineData("")]
    [InlineData("\uD83D")] // half of an emoji
    public void OddNames_AreStillTagged(string name)
    {
        NewLog().Record(name, null, null);
        NewLog().Record(new string('x', 100_000), null, null);

        Assert.All(Listed, line => Assert.NotEmpty(TagIn(line)));
        Assert.Equal(2, Listed.Length);
        Assert.True(_lines.All.Length < 300);
    }

    [Fact]
    public void WhenTheLogFails_DoesNotThrow()
    {
        var log = new RefusedLoginLog(new HttpContextAccessor(), new ThrowingLogger<RefusedLoginLog>(), _clock);

        Assert.Null(Record.Exception(() => log.Record("a@x.lk", null, null)));
    }

    private sealed class CountingLogger : ILogger<RefusedLoginLog>
    {
        private int _count;
        public int Count => _count;
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) => Interlocked.Increment(ref _count);
    }
}

/// <summary>A log that always fails, for example because its disk is full.</summary>
internal sealed class ThrowingLogger<T> : ILogger<T>
{
    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;
    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter) => throw new IOException("log unavailable");
}
