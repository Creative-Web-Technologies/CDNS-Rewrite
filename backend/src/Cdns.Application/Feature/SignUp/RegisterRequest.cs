namespace Cdns.Application.Features.Signup;

public class RegisterRequest
{
    public string Tin { get; set; } = string.Empty;
    public string FirstName { get; set; } = string.Empty;
    public string LastName { get; set; } = string.Empty;
    public string Email { get; set; } = string.Empty;
    public string Mobile { get; set; } = string.Empty;
    public string Nic { get; set; } = string.Empty;
    public string Designation { get; set; } = string.Empty;
    public bool AgreeToTerms { get; set; }
    /// <summary>The pass returned by verify-tin; required on every register (and resend) call.</summary>
    public string? SignupPass { get; set; }
}