using System.Text.Json.Serialization;

namespace Niskala.Media.Media;

/// <summary>
/// Kategori media (PRD §6.3). Default: Photos, Videos, Documents, Archives, Others.
/// </summary>
public sealed record Category(
    string Id,
    string Name,
    string? ColorHex,
    DateTime CreatedAt,
    bool IsSystem);
