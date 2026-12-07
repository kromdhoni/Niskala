namespace Niskala.Security.Authentication;

/// <summary>
/// Password acceptance policy.
/// </summary>
public static class PasswordPolicy
{
    public const int MinimumLength = 12;

    /// <summary>
    /// Returns <see langword="true"/> when <paramref name="password"/> is at least
    /// <see cref="MinimumLength"/> characters. Input is counted as-is and never trimmed.
    /// </summary>
    public static bool IsAcceptable(string password)
    {
        return !string.IsNullOrEmpty(password) && password.Length >= MinimumLength;
    }
}
