using System.Net;

namespace Cdns.Application.Email;

/// <summary>Emails sent by the sign-in flows. Bodies carry the code and are never logged.</summary>
public static class AuthEmailTemplates
{
    public const string SignupOtpType = "SignupOtp";
    public const string PasswordResetOtpType = "PasswordResetOtp";
    public const string LoginOtpType = "LoginOtp";
    public const string LoginOtpSetupType = "LoginOtpSetup";

    private const string IgnoreNote =
        "If you did not ask for this code, you can ignore this email. Do not share the code with anyone.";

    // These two codes are only sent after a correct password, so an unexpected one is never harmless.
    private const string PasswordKnownNote =
        "If this was not you, someone knows your password: change it now. Do not share the code with anyone.";

    public static EmailMessage SignupOtp(string toEmail, int otp, int validMinutes) =>
        Build(
            SignupOtpType,
            toEmail,
            otp,
            validMinutes,
            subject: "Your CDNS verification code",
            heading: "Verify your email address",
            intro: "Use this code to finish creating your CDNS account.");

    public static EmailMessage PasswordResetOtp(string toEmail, int otp, int validMinutes) =>
        Build(
            PasswordResetOtpType,
            toEmail,
            otp,
            validMinutes,
            subject: "Your CDNS password reset code",
            heading: "Reset your password",
            intro: "Use this code to reset your CDNS password.");

    public static EmailMessage LoginOtp(string toEmail, int otp, int validMinutes) =>
        Build(
            LoginOtpType,
            toEmail,
            otp,
            validMinutes,
            subject: "Your CDNS sign-in code",
            heading: "Finish signing in",
            intro: "Use this code to finish signing in to CDNS.",
            note: PasswordKnownNote);

    public static EmailMessage LoginOtpSetup(string toEmail, int otp, int validMinutes) =>
        Build(
            LoginOtpSetupType,
            toEmail,
            otp,
            validMinutes,
            subject: "Turn on CDNS sign-in codes",
            heading: "Turn on sign-in codes",
            intro: "Use this code in Settings to turn on sign-in codes for your CDNS account.",
            note: PasswordKnownNote);

    private static EmailMessage Build(
        string type, string toEmail, int otp, int validMinutes, string subject, string heading, string intro,
        string note = IgnoreNote)
    {
        var code = otp.ToString("D6", System.Globalization.CultureInfo.InvariantCulture);
        Func<string?, string?> e = WebUtility.HtmlEncode;

        var html =
            "<!DOCTYPE html><html><body style=\"font-family:Arial,Helvetica,sans-serif;color:#1f2937;\">" +
            $"<h2 style=\"margin:0 0 12px\">{e(heading)}</h2>" +
            $"<p>{e(intro)}</p>" +
            $"<p style=\"font-size:28px;font-weight:bold;letter-spacing:6px;margin:16px 0\">{e(code)}</p>" +
            $"<p>The code expires in {validMinutes} minutes.</p>" +
            $"<p style=\"color:#6b7280;font-size:13px\">{e(note)}</p>" +
            "</body></html>";

        var text =
            $"{heading}\n\n{intro}\n\nCode: {code}\n\nThe code expires in {validMinutes} minutes.\n\n{note}\n";

        return new EmailMessage
        {
            Type = type,
            To = [toEmail],
            Subject = subject,
            HtmlBody = html,
            TextBody = text,
            OneTimeCode = code
        };
    }
}
