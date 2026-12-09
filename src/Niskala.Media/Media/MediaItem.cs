using System.Text.Json.Serialization;

namespace Niskala.Media.Media;

/// <summary>
/// Entitas media yang disimpan di vault. Semua field sensitif
/// (nama, kategori, tipe konten) di-enkripsi di tingkat aplikasi
/// sebelum disimpan ke basis data (Phase 2).
/// </summary>
public sealed record MediaItem(
    string ObjectId,
    string VaultId,
    string Category,
    string Name,
    MediaType MediaType,
    string? ContentType,
    long SizeBytes,
    DateTime CreatedAt,
    string ObjectPath,
    byte[] DekWrapped,
    byte[] DekNonce,
    int ChunkCount,
    byte[] ManifestHash);
