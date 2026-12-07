using Niskala.Domain.Enums;

namespace Niskala.Domain.Contracts;

/// <summary>
/// Append-only, hash-chained audit trail. Entries must never contain secrets or filesystem paths.
/// </summary>
public interface IAuditLog
{
    /// <summary>
    /// Appends one entry whose detail is non-secret metadata only.
    /// </summary>
    void Append(AuditEventType type, string detail);

    /// <summary>
    /// Re-reads the log and validates the whole hash chain.
    /// </summary>
    /// <returns><see langword="false"/> on any malformed line, break, or truncation.</returns>
    bool VerifyChain();
}
