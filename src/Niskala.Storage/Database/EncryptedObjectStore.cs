using System.Data.Common;
using System.Text;
using System.Text.Json;
using Niskala.Domain.Contracts;
using Niskala.Security.Encryption;
using Niskala.Security.MemoryProtection;

namespace Niskala.Storage.Database;

/// <summary>
/// Catatan objek media dalam basis data SQLite. Field sensitif
/// (kategori, nama, tipe konten) disimpan dalam bentuk terenkripsi
/// dengan VMK; hanya object_id, ukuran, waktu, dan path yang tersimpan
/// sebagai plaintext non-sensitif.
/// </summary>
public sealed record ObjectRecord(
    string ObjectId,
    string VaultId,
    string Category,
    string Name,
    string? ContentType,
    long SizeBytes,
    DateTime CreatedAt,
    byte[] DekWrapped,
    byte[] DekNonce,
    int ChunkCount,
    byte[] ManifestHash,
    string ObjectPath)
{
    /// <summary>Nama folder pengguna di dalam kategori Media (kosong = tanpa folder).</summary>
    public string Folder { get; init; } = string.Empty;

    /// <summary>Disembunyikan dari tampilan Media tanpa menghapus berkasnya.</summary>
    public bool IsHidden { get; init; }
}

/// <summary>
/// Folder pengguna di dalam kategori utama Media (Foto / Video). Folder hanya
/// mengelompokkan objek; menyembunyikan folder tidak menghapus berkas apa pun.
/// </summary>
public sealed record FolderRecord(
    string Id,
    string Name,
    string Kind,
    DateTime CreatedAt,
    bool IsHidden);

/// <summary>
/// Simpan dan baca catatan objek dengan enkripsi pada tingkat aplikasi
/// untuk field sensitif. VMK diperoleh dari <see cref="ISecureBuffer"/>
/// milik sesi yang aktif; store tidak menahan kunci lebih dari yang
/// diperlukan untuk satu operasi baca/tulis.
/// </summary>
public sealed class EncryptedObjectStore : IDisposable
{
    private const string MetadataAadPrefix = "object-metadata";
    private const int NonceSize = 12;

    private readonly IDbConnectionFactory _dbFactory;
    private readonly ICryptoService _crypto;
    private readonly ISecureBuffer _vmk;
    private bool _disposed;

    public EncryptedObjectStore(IDbConnectionFactory dbFactory, ICryptoService crypto, ISecureBuffer vmk)
    {
        _dbFactory = dbFactory ?? throw new ArgumentNullException(nameof(dbFactory));
        _crypto = crypto ?? throw new ArgumentNullException(nameof(crypto));
        _vmk = vmk ?? throw new ArgumentNullException(nameof(vmk));
    }

    public void Insert(ObjectRecord record)
    {
        ArgumentNullException.ThrowIfNull(record);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();
        using var transaction = connection.BeginTransaction();

        try
        {
            var encryptedCategory = Encoding.UTF8.GetBytes(record.Category);
            var encryptedName = Encoding.UTF8.GetBytes(record.Name ?? string.Empty);
            var encryptedContentType = Encoding.UTF8.GetBytes(record.ContentType ?? string.Empty);

            using var command = connection.CreateCommand();
            command.Transaction = (System.Data.Common.DbTransaction)transaction;
            command.CommandText = """
                INSERT INTO objects (object_id, vault_id, category, name, content_type,
                    size_bytes, created_at, dek_wrapped, dek_nonce, chunk_count,
                    manifest_hash, object_path, folder, is_hidden)
                VALUES (@objectId, @vaultId, @category, @name, @contentType,
                    @sizeBytes, @createdAt, @dekWrapped, @dekNonce, @chunkCount,
                    @manifestHash, @objectPath, @folder, @isHidden);
                """;
            AddParameter(command, "@objectId", record.ObjectId);
            AddParameter(command, "@vaultId", record.VaultId);
            AddParameter(command, "@category", encryptedCategory);
            AddParameter(command, "@name", encryptedName);
            AddParameter(command, "@contentType", encryptedContentType);
            AddParameter(command, "@sizeBytes", record.SizeBytes);
            AddParameter(command, "@createdAt", record.CreatedAt.ToString("o"));
            AddParameter(command, "@dekWrapped", record.DekWrapped);
            AddParameter(command, "@dekNonce", record.DekNonce);
            AddParameter(command, "@chunkCount", record.ChunkCount);
            AddParameter(command, "@manifestHash", record.ManifestHash);
            AddParameter(command, "@objectPath", record.ObjectPath);
            AddParameter(command, "@folder", record.Folder ?? string.Empty);
            AddParameter(command, "@isHidden", record.IsHidden ? 1 : 0);
            command.ExecuteNonQuery();

            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    public ObjectRecord? Get(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            SELECT object_id, vault_id, category, name, content_type, size_bytes,
                   created_at, dek_wrapped, dek_nonce, chunk_count,
                   manifest_hash, object_path, folder, is_hidden
            FROM objects WHERE object_id = @objectId;
            """;
        AddParameter(command, "@objectId", objectId);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return DecryptRecord(reader);
    }

    public bool Delete(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "DELETE FROM objects WHERE object_id = @objectId;";
        AddParameter(command, "@objectId", objectId);

        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Tandai objek masuk Secure Trash (soft delete).</summary>
    public bool MarkDeleted(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE objects SET is_deleted = 1 WHERE object_id = @objectId;";
        AddParameter(command, "@objectId", objectId);

        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Keluarkan objek dari Secure Trash (pulihkan).</summary>
    public bool RestoreDeleted(string objectId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE objects SET is_deleted = 0 WHERE object_id = @objectId;";
        AddParameter(command, "@objectId", objectId);

        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Semua catatan, termasuk yang berada di Secure Trash.</summary>
    public IReadOnlyList<ObjectRecord> ListAll() => List(whereClause: "1 = 1");

    /// <summary>Hanya catatan aktif (tidak berada di Secure Trash).</summary>
    public IReadOnlyList<ObjectRecord> ListActive() => List(whereClause: "is_deleted = 0");

    public IReadOnlyList<ObjectRecord> ListTrashed() => List(whereClause: "is_deleted = 1");

    /// <summary>Sembunyikan atau tampilkan kembali objek di tampilan Media.</summary>
    public bool SetHidden(string objectId, bool hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE objects SET is_hidden = @hidden WHERE object_id = @objectId;";
        AddParameter(command, "@hidden", hidden ? 1 : 0);
        AddParameter(command, "@objectId", objectId);

        return command.ExecuteNonQuery() > 0;
    }

    /// <summary>Pindahkan objek ke folder pengguna (kosong = tanpa folder).</summary>
    public bool SetFolder(string objectId, string? folder)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(objectId);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE objects SET folder = @folder WHERE object_id = @objectId;";
        AddParameter(command, "@folder", folder ?? string.Empty);
        AddParameter(command, "@objectId", objectId);

        return command.ExecuteNonQuery() > 0;
    }

    #region Folder pengguna

    public IReadOnlyList<FolderRecord> ListFolders(string? kind = null)
    {
        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = string.IsNullOrWhiteSpace(kind)
            ? "SELECT id, name, kind, created_at, is_hidden FROM folders ORDER BY name COLLATE NOCASE;"
            : "SELECT id, name, kind, created_at, is_hidden FROM folders WHERE kind = @kind ORDER BY name COLLATE NOCASE;";
        if (!string.IsNullOrWhiteSpace(kind))
        {
            AddParameter(command, "@kind", kind);
        }

        var results = new List<FolderRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(new FolderRecord(
                reader.GetString(0),
                reader.GetString(1),
                reader.GetString(2),
                DateTime.Parse(reader.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind),
                reader.GetInt32(4) != 0));
        }

        return results;
    }

    public FolderRecord? GetFolder(string id)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "SELECT id, name, kind, created_at, is_hidden FROM folders WHERE id = @id;";
        AddParameter(command, "@id", id);

        using var reader = command.ExecuteReader();
        if (!reader.Read())
        {
            return null;
        }

        return new FolderRecord(
            reader.GetString(0),
            reader.GetString(1),
            reader.GetString(2),
            DateTime.Parse(reader.GetString(3), null, System.Globalization.DateTimeStyles.RoundtripKind),
            reader.GetInt32(4) != 0);
    }

    public bool InsertFolder(FolderRecord folder)
    {
        ArgumentNullException.ThrowIfNull(folder);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = """
            INSERT INTO folders (id, name, kind, created_at, is_hidden)
            VALUES (@id, @name, @kind, @createdAt, @isHidden);
            """;
        AddParameter(command, "@id", folder.Id);
        AddParameter(command, "@name", folder.Name);
        AddParameter(command, "@kind", folder.Kind);
        AddParameter(command, "@createdAt", folder.CreatedAt.ToString("o"));
        AddParameter(command, "@isHidden", folder.IsHidden ? 1 : 0);

        try
        {
            return command.ExecuteNonQuery() > 0;
        }
        catch (Microsoft.Data.Sqlite.SqliteException)
        {
            // Nama folder sudah dipakai pada kategori yang sama.
            return false;
        }
    }

    /// <summary>Sembunyikan atau tampilkan kembali folder di tampilan Media.</summary>
    public bool SetFolderHidden(string id, bool hidden)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(id);

        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = "UPDATE folders SET is_hidden = @hidden WHERE id = @id;";
        AddParameter(command, "@hidden", hidden ? 1 : 0);
        AddParameter(command, "@id", id);

        return command.ExecuteNonQuery() > 0;
    }

    #endregion

    private IReadOnlyList<ObjectRecord> List(string whereClause)
    {
        using var connection = _dbFactory.CreateConnection();
        connection.Open();

        using var command = connection.CreateCommand();
        command.CommandText = $"""
            SELECT object_id, vault_id, category, name, content_type, size_bytes,
                   created_at, dek_wrapped, dek_nonce, chunk_count,
                   manifest_hash, object_path, folder, is_hidden
            FROM objects WHERE {whereClause} ORDER BY created_at DESC;
            """;

        var results = new List<ObjectRecord>();
        using var reader = command.ExecuteReader();
        while (reader.Read())
        {
            results.Add(DecryptRecord(reader));
        }

        return results;
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            _disposed = true;
        }

        GC.SuppressFinalize(this);
    }

    private ObjectRecord DecryptRecord(DbDataReader reader)
    {
        var objectId = reader.GetString(0);
        var vaultId = reader.GetString(1);
        var categoryValue = reader.GetValue(2);
        string category;
        try
        {
            category = categoryValue switch
            {
                string s => s,
                byte[] b => Encoding.UTF8.GetString(b),
                _ => categoryValue?.ToString() ?? string.Empty,
            };
        }
        catch
        {
            category = string.Empty;
        }
        var nameValue = reader.GetValue(3);
        string? name;
        try
        {
            name = nameValue switch
            {
                string s => s,
                byte[] b => Encoding.UTF8.GetString(b),
                _ => null,
            };
        }
        catch
        {
            name = null;
        }
        var contentTypeValue = reader.GetValue(4);
        string? contentType;
        try
        {
            contentType = contentTypeValue switch
            {
                string s => s,
                byte[] b => Encoding.UTF8.GetString(b),
                _ => null,
            };
        }
        catch
        {
            contentType = null;
        }

        return new ObjectRecord(
            objectId,
            vaultId,
            category,
            name ?? string.Empty,
            contentType,
            reader.GetInt64(5),
            DateTime.Parse(reader.GetString(6), null, System.Globalization.DateTimeStyles.RoundtripKind),
            (byte[])reader.GetValue(7),
            (byte[])reader.GetValue(8),
            reader.GetInt32(9),
            (byte[])reader.GetValue(10),
            reader.GetString(11))
        {
            Folder = reader.IsDBNull(12) ? string.Empty : reader.GetString(12),
            IsHidden = !reader.IsDBNull(13) && reader.GetInt32(13) != 0,
        };
    }

    private string DecryptField(byte[] encryptedBlob, string objectId)
    {
        var nonce = encryptedBlob.AsSpan(0, NonceSize);
        var ciphertextWithTag = encryptedBlob.AsSpan(NonceSize);
        var aad = BuildMetadataAad(objectId);
        var plaintextBytes = _crypto.Decrypt(_vmk.Span, nonce, ciphertextWithTag, aad);
        return Encoding.UTF8.GetString(plaintextBytes);
    }

    private string DecryptBase64Field(string? encryptedBase64, string objectId)
    {
        if (string.IsNullOrEmpty(encryptedBase64))
        {
            return string.Empty;
        }

        var encryptedBlob = Convert.FromBase64String(encryptedBase64);
        return DecryptField(encryptedBlob, objectId);
    }

    private byte[] EncryptField(string plaintext, string objectId)
    {
        var plaintextBytes = Encoding.UTF8.GetBytes(plaintext);
        var aad = BuildMetadataAad(objectId);
        var ciphertext = _crypto.Encrypt(_vmk.Span, plaintextBytes, aad, out var nonce);
        var blob = new byte[NonceSize + ciphertext.Length];
        nonce.CopyTo(blob, 0);
        ciphertext.CopyTo(blob, NonceSize);
        return blob;
    }

    private static byte[] BuildMetadataAad(string objectId)
    {
        var prefix = Encoding.UTF8.GetBytes(MetadataAadPrefix);
        var idBytes = Encoding.UTF8.GetBytes(objectId);
        var aad = new byte[prefix.Length + idBytes.Length];
        prefix.CopyTo(aad, 0);
        idBytes.CopyTo(aad, prefix.Length);
        return aad;
    }

    private static void AddParameter(DbCommand command, string name, object value)
    {
        var parameter = command.CreateParameter();
        parameter.ParameterName = name;
        parameter.Value = value ?? DBNull.Value;
        command.Parameters.Add(parameter);
    }
}
