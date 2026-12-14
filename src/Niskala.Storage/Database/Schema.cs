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
            is_deleted    INTEGER NOT NULL DEFAULT 0,
            folder        TEXT NOT NULL DEFAULT '',
            is_hidden     INTEGER NOT NULL DEFAULT 0
        );
        """;

    /// <summary>Migrasi untuk basis data yang dibuat sebelum kolom trash ada.</summary>
    public const string AddIsDeletedColumn = """
        ALTER TABLE objects ADD COLUMN is_deleted INTEGER NOT NULL DEFAULT 0;
        """;

    /// <summary>Migrasi untuk basis data yang dibuat sebelum folder media ada.</summary>
    public const string AddFolderColumn = """
        ALTER TABLE objects ADD COLUMN folder TEXT NOT NULL DEFAULT '';
        """;

    /// <summary>Migrasi untuk basis data yang dibuat sebelum fitur sembunyikan media ada.</summary>
    public const string AddIsHiddenColumn = """
        ALTER TABLE objects ADD COLUMN is_hidden INTEGER NOT NULL DEFAULT 0;
        """;

    public const string CreateIndexes = """
        CREATE INDEX IF NOT EXISTS idx_objects_vault_id ON objects(vault_id);
        CREATE INDEX IF NOT EXISTS idx_objects_created_at ON objects(created_at);
        CREATE INDEX IF NOT EXISTS idx_objects_folder ON objects(folder);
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
        ('photos', 'Foto', '#2563EB', $now, 1),
        ('videos', 'Video', '#7C3AED', $now, 1),
        ('documents', 'Dokumen', '#475569', $now, 1),
        ('archives', 'Arsip', '#475569', $now, 1),
        ('others', 'Lainnya', '#5D6B7C', $now, 1);
        """;

    /// <summary>
    /// Folder pengguna di dalam dua kategori utama Media (Foto / Video).
    /// Folder hanya mengelompokkan objek; berkas objek tetap di objects/.
    /// </summary>
    public const string FolderTableName = "folders";

    public const string CreateFolderTable = """
        CREATE TABLE IF NOT EXISTS folders (
            id         TEXT PRIMARY KEY,
            name       TEXT NOT NULL,
            kind       TEXT NOT NULL,
            created_at TEXT NOT NULL,
            is_hidden  INTEGER NOT NULL DEFAULT 0
        );
        """;

    public const string CreateFolderIndex = """
        CREATE UNIQUE INDEX IF NOT EXISTS idx_folders_kind_name ON folders(kind, name);
        """;
}
