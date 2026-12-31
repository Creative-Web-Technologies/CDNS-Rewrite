namespace Cdns.Application.Interfaces;

public interface IEregService
{
    /// <summary>
    /// True when eReg accepts the credentials, false when it rejects them. Throws
    /// <see cref="EregUnavailableException"/> when eReg could not give an answer.
    /// </summary>
    Task<bool> ValidateMasterActivation(string username, string password);
}

/// <summary>
/// eReg could not be reached or did not give an answer, so the credentials were not judged. Login
/// gives the reserved attempt back only for this exception. An implementation must never throw it
/// for rejected credentials: that would allow unlimited guesses.
/// </summary>
public sealed class EregUnavailableException(string message, Exception? innerException = null)
    : Exception(message, innerException);
