namespace Cdns.Application.Features.Signup;

public class VerifyTinResponse
{
    public int StatusCode { get; set; }
    public string? Code { get; set; }
    public string Message { get; set; } = string.Empty;
    public string? TempSignupToken { get; set; }
    /// <summary>Returned only on success: bound to the TIN, 15 minutes, 5 register calls.</summary>
    public string? SignupPass { get; set; }
}