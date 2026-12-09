namespace Niskala.Storage.Database;

/// <summary>
/// Skema dan DDL basis data SQLite untuk metadata objek vault (Phase 2).
/// Semua field sensitif disimpan dalam bentuk terenkripsi; tabel ini hanya
/// menyimpan ciphertext dan metadata non-sensitif (object_id, ukuran, waktu).
/// </summary>
internal static class Schema
{
    public const string TableName = "objects";

    public const string CreateTable = """
        CREATE TABLE IF NOT EXISTS objects (
            object_id     TEXT PRIMARY KEY,
            vault_id      TEXT NOT NULL,
            category      BLOB NOT NULL,
            name          BLOB NOT NULL,
            content_type  BLOB NOT NULL,
            size_bytes    INTEGER NOT NULL,
            created_at    TEXT NOT NULL,
            dek_wrapped   BLOB NOT NULL,
            dek_nonce     BLOB NOT NULL,
            chunk_count   INTEGER NOT NULL,
            manifest_hash BLOB NOT NULL,
            object_path   TEXT NOT NULL
        );
        """;

    public const string CreateIndexes = """
        CREATE INDEX IF NOT EXISTS idx_objects_vault_id ON objects(vault_id);
        CREATE INDEX IF NOT EXISTS idx_objects_created_at ON objects(created_at);
        """;
}
