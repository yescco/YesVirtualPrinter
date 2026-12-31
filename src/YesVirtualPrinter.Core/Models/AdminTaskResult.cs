namespace YesVirtualPrinter.Core.Models;

/// <summary>
/// Outcome returned by Windows printer administrative operations.
/// </summary>
/// <param name="Success">Whether the operation succeeded.</param>
/// <param name="ErrorCode">Optional machine-readable error code.</param>
/// <param name="Message">Human-readable status or diagnostic message.</param>
/// <param name="RegistrationState">Resulting printer registration state.</param>
public sealed record AdminTaskResult(
    bool Success,
    string? ErrorCode,
    string Message,
    PrinterRegistrationState RegistrationState);
