namespace Niskala.Application.DTOs;

/// <summary>
/// Outcome of an unlock or recovery attempt. Error codes are stable for the UI layer.
/// </summary>
public sealed record UnlockResult(bool Success, string? ErrorCode, TimeSpan? RetryAfter)
{
    public const string InvalidCredentials = "invalid_credentials";
    public const string RetryAfterCode = "retry_after";
    public const string VaultInUse = "vault_in_use";
    public const string InvalidFormat = "invalid_format";

    public static UnlockResult Unlocked() => new(true, null, null);

    public static UnlockResult Failed(string errorCode, TimeSpan? retryAfter = null) =>
        new(false, errorCode, retryAfter);
}
