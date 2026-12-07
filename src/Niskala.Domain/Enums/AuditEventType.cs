namespace Niskala.Domain.Enums;

/// <summary>
/// Audit event categories stored in the hash-chained log.
/// </summary>
public enum AuditEventType
{
    VaultCreated,
    AuthSuccess,
    AuthFailure,
    VaultLocked,
    RecoveryUsed,
    VaultUnlocked,
}
