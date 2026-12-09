using Cdns.Application.Interfaces;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Cdns.Infrastructure.Notifications;

// Stub until a real SMTP/SendGrid implementation is wired.
// The code itself is written to the log only in Development; elsewhere only the fact of a send.
public class LoggingEmailService : IEmailService
{
    private readonly ILogger<LoggingEmailService> _logger;
    private readonly bool _logCodes;

    public LoggingEmailService(ILogger<LoggingEmailService> logger, IHostEnvironment environment)
    {
        _logger = logger;
        _logCodes = environment.IsDevelopment();
    }

    public Task SendOtpAsync(string toEmail, int otp, CancellationToken ct = default)
    {
        if (_logCodes)
            _logger.LogInformation("[EMAIL STUB] OTP {Otp} → {Email}", otp, toEmail);
        else
            _logger.LogInformation("[EMAIL STUB] OTP email requested for {Email} (code not logged outside Development)", toEmail);
        return Task.CompletedTask;
    }
}
