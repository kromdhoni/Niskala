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
            object_path   TEXT NOT NULL,
            is_deleted    INTEGER NOT NULL DEFAULT 0
        );
        """;

    /// <summary>Migrasi untuk basis data yang dibuat sebelum kolom trash ada.</summary>
    public const string AddIsDeletedColumn = """
        ALTER TABLE objects ADD COLUMN is_deleted INTEGER NOT NULL DEFAULT 0;
        """;

    public const string CreateIndexes = """
        CREATE INDEX IF NOT EXISTS idx_objects_vault_id ON objects(vault_id);
        CREATE INDEX IF NOT EXISTS idx_objects_created_at ON objects(created_at);
        """;

    public const string CategoryTableName = "categories";

    public const string CreateCategoryTable = """
        CREATE TABLE IF NOT EXISTS categories (
            id         TEXT PRIMARY KEY,
            name       TEXT NOT NULL,
            color_hex  TEXT NOT NULL,
            created_at TEXT NOT NULL,
            is_system  INTEGER NOT NULL DEFAULT 0
        );
        """;

    public const string InsertDefaultCategories = """
        INSERT OR IGNORE INTO categories (id, name, color_hex, created_at, is_system) VALUES
        ('photos', 'Foto', '#2ECC9B', $now, 1),
        ('videos', 'Video', '#10B981', $now, 1),
        ('documents', 'Dokumen', '#3B82F6', $now, 1),
        ('archives', 'Arsip', '#6366F1', $now, 1),
        ('others', 'Lainnya', '#6B7280', $now, 1);
        """;
}
