using System.Resources;

namespace Niskala.Desktop.Properties;

/// <summary>
/// Strongly-typed accessor for Resources/Strings.resx (Bahasa Indonesia UI strings).
/// </summary>
internal static class Strings
{
    private static readonly ResourceManager Manager =
        new("Niskala.Desktop.Resources.Strings", typeof(Strings).Assembly);

    public static string AppName => Get("AppName");
    public static string CreateVaultTitle => Get("CreateVaultTitle");
    public static string CreateVaultInstruction => Get("CreateVaultInstruction");
    public static string PasswordLabel => Get("PasswordLabel");
    public static string ConfirmPasswordLabel => Get("ConfirmPasswordLabel");
    public static string GenerateButton => Get("GenerateButton");
    public static string RecoveryKeyTitle => Get("RecoveryKeyTitle");
    public static string RecoveryKeyShownOnce => Get("RecoveryKeyShownOnce");
    public static string CopyButton => Get("CopyButton");
    public static string TypeGroupsInstruction => Get("TypeGroupsInstruction");
    public static string AcknowledgeLabel => Get("AcknowledgeLabel");
    public static string CommitButton => Get("CommitButton");
    public static string CancelButton => Get("CancelButton");
    public static string UnlockTitle => Get("UnlockTitle");
    public static string UnlockInstruction => Get("UnlockInstruction");
    public static string UnlockButton => Get("UnlockButton");
    public static string RecoveryLink => Get("RecoveryLink");
    public static string WrongPassword => Get("WrongPassword");
    public static string WrongRecoveryKey => Get("WrongRecoveryKey");
    public static string VaultInUse => Get("VaultInUse");
    public static string InvalidVaultFormat => Get("InvalidVaultFormat");
    public static string RetryAfterFormat => Get("RetryAfterFormat");
    public static string RecoveryTitle => Get("RecoveryTitle");
    public static string RecoveryInstruction => Get("RecoveryInstruction");
    public static string RecoverButton => Get("RecoverButton");
    public static string ShellStatusUnlocked => Get("ShellStatusUnlocked");
    public static string LockButton => Get("LockButton");
    public static string NavDashboard => Get("NavDashboard");
    public static string NavMyMedia => Get("NavMyMedia");
    public static string NavSecurity => Get("NavSecurity");
    public static string ComingSoon => Get("ComingSoon");
    public static string VaultUnavailable => Get("VaultUnavailable");
    public static string VaultPickerTitle => Get("VaultPickerTitle");
    public static string PickButton => Get("PickButton");
    public static string GroupPlaceholder => Get("GroupPlaceholder");
    public static string PasswordTooShort => Get("PasswordTooShort");
    public static string PasswordMismatch => Get("PasswordMismatch");

    private static string Get(string name)
    {
        var value = Manager.GetString(name);
        return value ?? name;
    }
}
