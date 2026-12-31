using System.Net.Mail;
using Cdns.Application.Email;
using Cdns.Infrastructure.Email;
using Microsoft.Extensions.FileProviders;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Tests.Email;

/// <summary>Records every log line (formatted) so tests can check what was and was not written.</summary>
internal sealed class ListLogger<T> : ILogger<T>
{
    public List<(LogLevel Level, string Text)> Lines { get; } = new();

    public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
    public bool IsEnabled(LogLevel logLevel) => true;

    public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        // The exception object is deliberately not rendered: production sinks may print it,
        // so the tests also assert it is never passed.
        Lines.Add((logLevel, formatter(state, exception) + (exception is null ? "" : " [EXCEPTION ATTACHED]")));
    }

    public string All => string.Join("\n", Lines.Select(l => l.Text));
}

/// <summary>Stands in for SmtpClient. Captures what would have been sent; can be told to fail.</summary>
internal sealed class FakeSmtpTransport : ISmtpTransport
{
    public int Calls { get; private set; }
    public SmtpSendSettings? Settings { get; private set; }
    public Exception? Throw { get; set; }
    public bool HangUntilCancelled { get; set; }
    public Action? OnSend { get; set; }

    // Snapshot of the message (it is disposed after the send).
    public string? From { get; private set; }
    public string? FromDisplayName { get; private set; }
    public List<string> To { get; } = new();
    public List<string> Cc { get; } = new();
    public List<string> Bcc { get; } = new();
    public string? Subject { get; private set; }
    public string? Body { get; private set; }
    public bool IsBodyHtml { get; private set; }
    public List<string> AlternateViewTypes { get; } = new();

    public async Task SendAsync(SmtpSendSettings settings, MailMessage message, CancellationToken ct)
    {
        Calls++;
        OnSend?.Invoke();
        Settings = settings;
        From = message.From?.Address;
        FromDisplayName = message.From?.DisplayName;
        To.AddRange(message.To.Select(a => a.Address));
        Cc.AddRange(message.CC.Select(a => a.Address));
        Bcc.AddRange(message.Bcc.Select(a => a.Address));
        Subject = message.Subject;
        Body = message.Body;
        IsBodyHtml = message.IsBodyHtml;
        AlternateViewTypes.AddRange(message.AlternateViews.Select(v => v.ContentType.MediaType));

        if (HangUntilCancelled)
            await Task.Delay(Timeout.Infinite, ct);
        if (Throw is not null)
            throw Throw;
    }
}

/// <summary>An IMailService that returns a fixed outcome and keeps the messages.</summary>
internal sealed class FakeMailService : IMailService
{
    private readonly MailSendResult _result;

    public FakeMailService(bool result)
        : this(result ? MailSendResult.Delivered() : MailSendResult.Failure("TestFailure"))
    {
    }

    public FakeMailService(MailSendResult result)
    {
        _result = result;
    }

    public List<EmailMessage> Sent { get; } = new();

    /// <summary>The code in the last email, as its reader sees it. The database never holds it.</summary>
    public string Code => EmailCode.In(Sent[^1].TextBody!);
    public Task<MailSendResult> SendEmailAsync(EmailMessage message, CancellationToken ct = default)
    {
        Sent.Add(message);
        return Task.FromResult(_result);
    }
}

internal static class EmailCode
{
    public static string In(string textBody) =>
        System.Text.RegularExpressions.Regex.Match(textBody, @"Code: (\d{6})\b").Groups[1].Value;
}

internal sealed class TestEnvironment(string name) : IHostEnvironment
{
    public string EnvironmentName { get; set; } = name;
    public string ApplicationName { get; set; } = "Cdns.Tests";
    public string ContentRootPath { get; set; } = "/";
    public IFileProvider ContentRootFileProvider { get; set; } = new NullFileProvider();
}
