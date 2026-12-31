namespace Cdns.Api.Endpoints.Auth;

public record LoginRequest(string UserName, string Password);

public record VerifyLoginOtpHttpRequest(string? Ticket, string? Otp);

public record ResendLoginOtpHttpRequest(string? Ticket);

public record CompleteProfileHttpRequest(
    string ActivationToken,
    string FirstName,
    string LastName,
    string Mobile,
    string Nic,
    string Designation);

public record SetActivationPasswordHttpRequest(string ActivationToken, string Password);

public record ForgotPasswordHttpRequest(string UserName);

public record VerifyOtpHttpRequest(string UserName, string Otp);

public record ResetPasswordHttpRequest(string UserName, string Otp, string NewPassword);
