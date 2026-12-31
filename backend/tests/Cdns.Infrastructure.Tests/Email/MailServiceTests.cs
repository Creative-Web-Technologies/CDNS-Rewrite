using System.Net.Mail;
using Cdns.Application.Email;
using Cdns.Infrastructure.Email;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Cdns.Infrastructure.Tests.Email;

/// <summary>MailService with a fake transport: no network, no SMTP server.</summary>
public class MailServiceTests
{
    private const string Password = "s3cret-Pa55word";

    private readonly FakeSmtpTransport _transport = new();
    private readonly ListLogger<MailService> _log = new();

    private static SmtpOptions Enabled(Action<SmtpOptions>? change = null)
    {
        var o = new SmtpOptions
        {
            Enabled = true,
            Host = "smtp.example.test",
            Port = 25,
            FromAddress = "noreply@example.test",
            FromName = "CDNS",
            TimeoutSeconds = 15
        };
        change?.Invoke(o);
        return o;
    }

    private MailService Service(SmtpOptions options, string environment = "Production") =>
        new(Options.Create(options), _transport, new TestEnvironment(environment), _log, new SmtpOptionsValidator());

    private static EmailMessage Message(
        IReadOnlyList<string>? to = null, IReadOnlyList<string>? cc = null, IReadOnlyList<string>? bcc = null,
        string subject = "Hello", string? text = null) => new()
    {
        Type = "Test",
        To = to ?? ["member@example.com"],
        Cc = cc,
        Bcc = bcc,
        Subject = subject,
        HtmlBody = "<p>body</p>",
        TextBody = text
    };

    // ── Enabled = false ──────────────────────────────────────────────────

    [Theory]
    [InlineData("Production")]
    [InlineData("Staging")]
    public async Task Disabled_OutsideDevelopment_ReturnsFailure_SendsNothing_LogsNoCode(string environment)
    {
        var result = await Service(new SmtpOptions { Enabled = false }, environment)
            .SendEmailAsync(AuthEmailTemplates.SignupOtp("member@example.com", 123456, 10));

        Assert.Equal(MailSendStatus.Failed, result.Status);
        Assert.Equal("Disabled", result.FailureReason);
        Assert.Equal(0, _transport.Calls);
        var line = Assert.Single(_log.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains("Outcome=Failed:Disabled", line.Text);
        Assert.DoesNotContain("123456", line.Text);
    }

    // ── Code emails: printed in Development only, whatever SMTP does ─────

    private SmtpOptions Smtp(string smtp)
    {
        if (smtp == "failing")
            _transport.Throw = new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, "member@example.com");
        return smtp == "off" ? new SmtpOptions { Enabled = false } : Enabled();
    }

    private static EmailMessage CodeEmail(bool signup) => signup
        ? AuthEmailTemplates.SignupOtp("member@example.com", 123456, 10)
        : AuthEmailTemplates.PasswordResetOtp("member@example.com", 123456, 10);

    [Theory]
    [InlineData("off", true)]
    [InlineData("off", false)]
    [InlineData("on", true)]
    [InlineData("on", false)]
    [InlineData("failing", true)]
    [InlineData("failing", false)]
    public async Task CodeEmail_InDevelopment_PrintsTheCodeBeforeSending_AndIsNeverAFailure(string smtp, bool signup)
    {
        var options = Smtp(smtp);
        var printedBeforeSend = false;
        _transport.OnSend = () => printedBeforeSend = _log.All.Contains("123456");

        var result = await Service(options, Environments.Development).SendEmailAsync(CodeEmail(signup));

        Assert.Equal(smtp == "on" ? MailSendStatus.Sent : MailSendStatus.SkippedDisabled, result.Status);
        Assert.Equal(smtp == "off" ? 0 : 1, _transport.Calls);
        Assert.Equal(smtp != "off", printedBeforeSend);
        Assert.Single(_log.Lines, l => l.Text.Contains("123456"));
        Assert.Contains("m***@example.com", _log.Lines[0].Text);
        Assert.DoesNotContain("member@example.com", _log.All);
        // A send that failed still leaves its warning; SMTP being off in Development is only information.
        Assert.Equal(smtp == "failing", _log.Lines.Any(l => l.Level == LogLevel.Warning));
    }

    [Theory]
    [InlineData("off", true)]
    [InlineData("off", false)]
    [InlineData("on", true)]
    [InlineData("on", false)]
    [InlineData("failing", true)]
    [InlineData("failing", false)]
    public async Task CodeEmail_OutsideDevelopment_NeverPrintsTheCode_AndAFailureIsAFailure(string smtp, bool signup)
    {
        foreach (var environment in new[] { "Production", "Staging", "Testing" })
        {
            var result = await Service(Smtp(smtp), environment).SendEmailAsync(CodeEmail(signup));

            Assert.Equal(smtp == "on" ? MailSendStatus.Sent : MailSendStatus.Failed, result.Status);
        }

        Assert.DoesNotContain("123456", _log.All);
    }

    [Theory]
    [InlineData("off", MailSendStatus.SkippedDisabled)]
    [InlineData("on", MailSendStatus.Sent)]
    [InlineData("failing", MailSendStatus.Failed)]
    public async Task OtherEmail_InDevelopment_CountsAsSentOnlyWhenItWasSent(string smtp, MailSendStatus expected)
    {
        var result = await Service(Smtp(smtp), Environments.Development).SendEmailAsync(Message());

        Assert.Equal(expected, result.Status);
        Assert.DoesNotContain("Development only", _log.All);
    }

    // ── Credentials ──────────────────────────────────────────────────────

    [Theory]
    [InlineData(null, null)]
    [InlineData("", "")]
    public async Task NoUsernameOrPassword_SendsWithoutCredentials(string? username, string? password)
    {
        var result = await Service(Enabled(o => { o.Username = username; o.Password = password; }))
            .SendEmailAsync(Message());

        Assert.Equal(MailSendStatus.Sent, result.Status);
        Assert.Null(_transport.Settings!.Credentials);
    }

    [Fact]
    public async Task PasswordOnly_LogsInAsFromAddress()
    {
        await Service(Enabled(o => o.Password = Password)).SendEmailAsync(Message());

        var credentials = _transport.Settings!.Credentials!;
        Assert.Equal("noreply@example.test", credentials.UserName);
        Assert.Equal(Password, credentials.Password);
    }

    [Fact]
    public async Task UsernameAndPassword_LogsInAsUsername()
    {
        await Service(Enabled(o => { o.Username = "relay-user"; o.Password = Password; })).SendEmailAsync(Message());

        var credentials = _transport.Settings!.Credentials!;
        Assert.Equal("relay-user", credentials.UserName);
        Assert.Equal(Password, credentials.Password);
    }

    [Fact]
    public async Task UsernameOnly_LogsInWithEmptyPassword()
    {
        await Service(Enabled(o => o.Username = "relay-user")).SendEmailAsync(Message());

        Assert.Equal("relay-user", _transport.Settings!.Credentials!.UserName);
        Assert.Equal(string.Empty, _transport.Settings.Credentials.Password);
    }

    // ── Client settings ──────────────────────────────────────────────────

    [Theory]
    [InlineData(SmtpTlsMode.None, false)]
    [InlineData(SmtpTlsMode.StartTls, true)]
    public async Task TlsMode_MapsToEnableSsl(SmtpTlsMode mode, bool enableSsl)
    {
        await Service(Enabled(o => o.TlsMode = mode)).SendEmailAsync(Message());

        Assert.Equal(enableSsl, _transport.Settings!.EnableSsl);
    }

    [Fact]
    public async Task HostPortAndTimeout_ComeFromOptions()
    {
        await Service(Enabled(o => { o.Host = "mail.internal"; o.Port = 587; o.TimeoutSeconds = 20; }))
            .SendEmailAsync(Message());

        Assert.Equal("mail.internal", _transport.Settings!.Host);
        Assert.Equal(587, _transport.Settings.Port);
        Assert.Equal(20_000, _transport.Settings.TimeoutMilliseconds);
    }

    // ── Message ──────────────────────────────────────────────────────────

    [Fact]
    public async Task SubjectPrefix_PrependedAsConfigured_NoSeparatorAdded()
    {
        await Service(Enabled(o => o.SubjectPrefix = "[CDNS]")).SendEmailAsync(Message(subject: "Code"));

        Assert.Equal("[CDNS]Code", _transport.Subject);
    }

    [Fact]
    public async Task CrAndLf_RemovedFromSubjectAndDisplayName()
    {
        await Service(Enabled(o => { o.SubjectPrefix = "A\r\n"; o.FromName = "CDNS\r\nBcc: evil@example.com"; }))
            .SendEmailAsync(Message(subject: "B\nC\rD"));

        Assert.Equal("ABCD", _transport.Subject);
        Assert.Equal("CDNSBcc: evil@example.com", _transport.FromDisplayName);
        Assert.Empty(_transport.Bcc);
    }

    [Fact]
    public async Task FromAddress_IsTheFromHeader()
    {
        await Service(Enabled()).SendEmailAsync(Message());

        Assert.Equal("noreply@example.test", _transport.From);
        Assert.Equal("CDNS", _transport.FromDisplayName);
    }

    [Fact]
    public async Task NullCcAndBcc_AreSkipped()
    {
        var result = await Service(Enabled()).SendEmailAsync(Message(cc: null, bcc: null));

        Assert.Equal(MailSendStatus.Sent, result.Status);
        Assert.Equal(["member@example.com"], _transport.To);
        Assert.Empty(_transport.Cc);
        Assert.Empty(_transport.Bcc);
    }

    [Fact]
    public async Task EachAddress_AddedOnce()
    {
        await Service(Enabled()).SendEmailAsync(Message(
            to: ["a@example.com", "A@example.com"],
            cc: ["c@example.com"],
            bcc: ["b@example.com", "a@example.com", "b@example.com"]));

        Assert.Equal(["a@example.com"], _transport.To);
        Assert.Equal(["c@example.com"], _transport.Cc);
        Assert.Equal(["b@example.com"], _transport.Bcc);
    }

    [Fact]
    public async Task HtmlOnly_IsTheHtmlBody()
    {
        await Service(Enabled()).SendEmailAsync(Message());

        Assert.True(_transport.IsBodyHtml);
        Assert.Equal("<p>body</p>", _transport.Body);
        Assert.Empty(_transport.AlternateViewTypes);
    }

    [Fact]
    public async Task TextBody_AddsAlternateViews_HtmlLast()
    {
        await Service(Enabled()).SendEmailAsync(Message(text: "body"));

        Assert.Equal(["text/plain", "text/html"], _transport.AlternateViewTypes);
    }

    [Theory]
    [InlineData("not-an-address")]
    [InlineData("")]
    [InlineData("Bob <bob@example.com>")]
    [InlineData("a@example.com, b@example.com")]
    [InlineData("victim@example.com\r\nBcc: evil@example.com")]
    public async Task InvalidRecipient_ReturnsFalse_NothingSent(string address)
    {
        var result = await Service(Enabled()).SendEmailAsync(Message(to: [address]));

        Assert.Equal(MailSendStatus.Failed, result.Status);
        Assert.Equal(0, _transport.Calls);
    }

    [Fact]
    public async Task NoRecipients_ReturnsFalse()
    {
        var message = new EmailMessage { Type = "Test", To = null, Subject = "s", HtmlBody = "b" };

        Assert.Equal(MailSendStatus.Failed, (await Service(Enabled()).SendEmailAsync(message)).Status);
        Assert.Equal(0, _transport.Calls);
    }

    // ── Failures ─────────────────────────────────────────────────────────

    [Fact]
    public async Task SmtpFailure_ReturnsFalse_LogsTypeAndStatus_NoBodyCodeOrPassword()
    {
        _transport.Throw = new SmtpFailedRecipientException(SmtpStatusCode.MailboxUnavailable, "member@example.com");

        var result = await Service(Enabled(o => o.Password = Password))
            .SendEmailAsync(AuthEmailTemplates.PasswordResetOtp("member@example.com", 654321, 10));

        Assert.Equal(MailSendStatus.Failed, result.Status);
        var line = Assert.Single(_log.Lines);
        Assert.Equal(LogLevel.Warning, line.Level);
        Assert.Contains("EmailType=PasswordResetOtp", line.Text);
        Assert.Contains("Outcome=Failed:SmtpFailedRecipientException:MailboxUnavailable", line.Text);
        Assert.Contains("m***@example.com", line.Text);
        Assert.DoesNotContain("654321", _log.All);
        Assert.DoesNotContain(Password, _log.All);
        Assert.DoesNotContain("<p", _log.All);
        Assert.DoesNotContain("member@example.com", _log.All);
        Assert.DoesNotContain("[EXCEPTION ATTACHED]", _log.All);
    }

    [Fact]
    public async Task AnyException_ReturnsFalse_NeverThrows()
    {
        _transport.Throw = new InvalidOperationException("boom");

        Assert.Equal(MailSendStatus.Failed, (await Service(Enabled()).SendEmailAsync(Message())).Status);
        Assert.Contains(nameof(InvalidOperationException), _log.All);
    }

    [Fact]
    public async Task HangingServer_StopsAtTimeout_ReturnsFalse()
    {
        _transport.HangUntilCancelled = true;

        var result = await Service(Enabled(o => o.TimeoutSeconds = 1)).SendEmailAsync(Message());

        Assert.Equal(MailSendStatus.Failed, result.Status);
    }

    [Fact]
    public async Task Success_LogsNoCode()
    {
        var result = await Service(Enabled())
            .SendEmailAsync(AuthEmailTemplates.SignupOtp("member@example.com", 112233, 10));

        Assert.Equal(MailSendStatus.Sent, result.Status);
        Assert.DoesNotContain("112233", _log.All);
        Assert.Contains("Outcome=Sent", _log.All);
        Assert.Contains("Host=smtp.example.test", _log.All);
        Assert.Contains("Port=25", _log.All);
        Assert.Contains("TlsMode=None", _log.All);
        Assert.Contains("From=noreply@example.test", _log.All);
        Assert.Contains("To=m***@example.com", _log.All);
        Assert.DoesNotContain(Password, _log.All);
    }
}
