namespace Cdns.Application.Feature.EmployeeAccounts;

public sealed record EmployeeAccountActionResult(
    bool Success,
    string Title,
    string Message,
    string AlertType,
    string Code)
{
    public static EmployeeAccountActionResult Succeeded(string title, string message) =>
        new(true, title, message, "success", "Success");

    public static EmployeeAccountActionResult Warning(string code, string title, string message) =>
        new(true, title, message, "warning", code);

    public static EmployeeAccountActionResult Failed(string code, string title, string message) =>
        new(false, title, message, "error", code);
}
