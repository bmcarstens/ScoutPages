using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Storage;

/// <summary>
/// Stores documents through the configured blob store, encrypted at rest with AES-256-GCM in 64 KB authenticated chunks
/// (a blank key stores them unencrypted, but the server always makes one). Each unit's files are in its own folder, named by
/// its organization id ("12/2026/12/...").
/// <para>
/// Each file is bound to where it's stored: its storage path is part of every chunk's authenticated data, so a file copied
/// or moved to another document or unit (by someone with access to the storage) fails to open. Its header names the key
/// that encrypted it (a key id, not the key), so while the key is being changed (STORAGE_ENCRYPTION_NEW_KEY) files on the
/// old and the new key both open, and the rotation (see KeyRotationService) knows which still need re-encrypting.
/// </para>
/// </summary>
public class DocumentStorage : IDocumentStorage
{
    /// <summary>Format 2: key id and path binding. Files in format 1 ("SPE1", before December 2026) are no longer read.</summary>
    private static readonly byte[] Magic = "SPE2"u8.ToArray();
    private static readonly byte[] OldMagic = "SPE1"u8.ToArray();
    private const int ChunkSize = 64 * 1024;
    private const int TagSize = 16;
    private const int KeyIdSize = 8;
    private const int PrefixSize = 8;
    private const int HeaderSize = 4 + KeyIdSize + PrefixSize;
    private readonly IBlobStore _store;
    /// <summary>The key files are written with: the new key while one is being rotated in, else the current key.</summary>
    private readonly byte[]? _writeKey;
    /// <summary>Keys files can be read with, by key id (current and, while rotating, new).</summary>
    private readonly Dictionary<string, byte[]> _readKeys = new();
    private readonly ITenantProvider? _tenant;

    public bool EncryptionEnabled => _writeKey != null;

    /// <summary>A new key is set and differs from the current one: files on the current key are being re-encrypted.</summary>
    public bool RotationPending { get; }

    public DocumentStorage(IBlobStore store, StorageSettings settings, ILogger<DocumentStorage> log, ITenantProvider? tenant = null)
    {
        _store = store;
        _tenant = tenant;
        var current = ParseKey(settings.EncryptionKey, log);
        var next = string.IsNullOrWhiteSpace(settings.NewEncryptionKey) ? null : ParseNewKey(settings.NewEncryptionKey);
        if (current != null) _readKeys[KeyId(current)] = current;
        if (next != null) _readKeys[KeyId(next)] = next;
        RotationPending = current != null && next != null && !CryptographicOperations.FixedTimeEquals(current, next);
        _writeKey = next ?? current;
    }

    /// <summary>A unit's folder in the storage location: its organization id ("12/").</summary>
    public static string UnitFolder(int organizationId) => $"{organizationId}/";

    /// <summary>Reads the key kept in a file, making a new random one the first time. Returns it as base64.</summary>
    public static string LoadOrCreateKey(string file)
    {
        if (!File.Exists(file))
        {
            Directory.CreateDirectory(Path.GetDirectoryName(file)!);
            File.WriteAllText(file, Convert.ToBase64String(RandomNumberGenerator.GetBytes(32)));
        }
        return File.ReadAllText(file).Trim();
    }

    public static byte[]? ParseKey(string? key, ILogger? log = null)
    {
        if (string.IsNullOrWhiteSpace(key)) return null;
        try
        {
            var bytes = Convert.FromBase64String(key.Trim());
            if (bytes.Length == 32) return bytes;
        }
        catch (FormatException) { }
        log?.LogWarning("STORAGE_ENCRYPTION_KEY is not a base64 32-byte key; deriving a key from it with SHA-256.");
        return SHA256.HashData(Encoding.UTF8.GetBytes(key));
    }

    /// <summary>
    /// STORAGE_ENCRYPTION_NEW_KEY: must be a base64 32-byte key (a passphrase isn't accepted for a new key). Throws with a
    /// message for the operator otherwise; Program checks it at startup so the server doesn't start with a bad one.
    /// </summary>
    public static byte[] ParseNewKey(string key)
    {
        try
        {
            var bytes = Convert.FromBase64String(key.Trim());
            if (bytes.Length == 32) return bytes;
        }
        catch (FormatException) { }
        throw new InvalidOperationException(
            "STORAGE_ENCRYPTION_NEW_KEY must be a base64-encoded 32-byte key (for example the output of: openssl rand -base64 32).");
    }

    /// <summary>A key's id, kept in each file's header: the first 8 bytes of an HMAC of a fixed label (not the key itself).</summary>
    public static string KeyId(byte[] key) => Convert.ToHexString(KeyIdBytes(key));

    private static byte[] KeyIdBytes(byte[] key) =>
        HMACSHA256.HashData(key, "ScoutPages storage key id"u8)[..KeyIdSize];

    public async Task<(string Path, bool Encrypted)> StoreAsync(Stream content, string fileName, string contentType, CancellationToken ct = default)
    {
        // File names are never part of the storage path, so names (which can be sensitive) don't leak into storage.
        var unit = _tenant?.OrganizationId ?? throw new InvalidOperationException("No unit is chosen, so there's no folder to store the document in.");
        var path = $"{UnitFolder(unit)}{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}";
        if (_writeKey == null)
        {
            await using var plain = TempFile.Create();
            await content.CopyToAsync(plain, ct);
            plain.Position = 0;
            await _store.SaveAsync(path, plain, contentType, ct);
            return (path, false);
        }

        await using var tmp = TempFile.Create();
        await EncryptAsync(content, tmp, _writeKey, path, ct);
        tmp.Position = 0;
        await _store.SaveAsync(path, tmp, "application/octet-stream", ct);
        return (path, true);
    }

    public async Task<Stream> OpenAsync(string path, bool encrypted, CancellationToken ct = default)
    {
        var src = await _store.OpenReadAsync(path, ct);
        if (!encrypted) return src;
        if (_readKeys.Count == 0) { await src.DisposeAsync(); throw new InvalidOperationException("Document is encrypted but no encryption key is configured."); }
        var tmp = TempFile.Create();
        try
        {
            await using (src) await DecryptAsync(src, tmp, _readKeys, path, ct);
        }
        catch { await tmp.DisposeAsync(); throw; }
        tmp.Position = 0;
        return tmp;
    }

    public Task DeleteAsync(string path, CancellationToken ct = default) => _store.DeleteAsync(path, ct);

    /// <summary>Whether an encrypted file still needs re-encrypting: its header names a key other than the one written with.</summary>
    public async Task<bool> NeedsReencryptionAsync(string path, CancellationToken ct = default)
    {
        if (_writeKey == null) return false;
        await using var src = await _store.OpenReadAsync(path, ct);
        var header = new byte[HeaderSize];
        if (await ReadFullAsync(src, header, ct) < HeaderSize) throw new CryptographicException("Encrypted document is truncated.");
        CheckMagic(header);
        return !header.AsSpan(4, KeyIdSize).SequenceEqual(KeyIdBytes(_writeKey));
    }

    /// <summary>
    /// Re-encrypts a file with the key new files are written with, as a new file beside it (same unit folder: the path is
    /// part of the encryption, and stored files are never overwritten). Returns the new path; the caller points the
    /// document records at it, then deletes the old file.
    /// </summary>
    public async Task<string> ReencryptAsync(string path, CancellationToken ct = default)
    {
        if (_writeKey == null) throw new InvalidOperationException("No encryption key is configured.");
        var slash = path.LastIndexOf('/');
        var newPath = (slash >= 0 ? path[..(slash + 1)] : "") + Guid.NewGuid().ToString("N");
        await using var plain = TempFile.Create();
        await using (var src = await _store.OpenReadAsync(path, ct)) await DecryptAsync(src, plain, _readKeys, path, ct);
        plain.Position = 0;
        await using var enc = TempFile.Create();
        await EncryptAsync(plain, enc, _writeKey, newPath, ct);
        enc.Position = 0;
        await _store.SaveAsync(newPath, enc, "application/octet-stream", ct);
        return newPath;
    }

    // Format 2: "SPE2" | 8-byte key id | 8-byte nonce prefix | chunks of [4-byte len][ciphertext][16-byte tag].
    // Nonce = prefix + 4-byte chunk counter. AAD = SHA-256 of the storage path | header (20 bytes) | chunk index | final flag:
    // chunks can't be reordered, truncated or moved to another file, and the header (key id, prefix) can't be altered.
    public static async Task EncryptAsync(Stream input, Stream output, byte[] key, string path, CancellationToken ct)
    {
        using var gcm = new AesGcm(key, TagSize);
        var header = new byte[HeaderSize];
        Magic.CopyTo(header, 0);
        KeyIdBytes(key).CopyTo(header, 4);
        RandomNumberGenerator.Fill(header.AsSpan(4 + KeyIdSize, PrefixSize));
        var prefix = header[(4 + KeyIdSize)..];
        var bound = Bound(path, header);
        await output.WriteAsync(header, ct);

        var buf = new byte[ChunkSize];
        var next = new byte[ChunkSize];
        var n = await ReadFullAsync(input, buf, ct);
        uint index = 0;
        while (true)
        {
            var nextN = n == ChunkSize ? await ReadFullAsync(input, next, ct) : 0;
            var final = nextN == 0;
            var cipher = new byte[n];
            var tag = new byte[TagSize];
            gcm.Encrypt(Nonce(prefix, index), buf.AsSpan(0, n), cipher, tag, Aad(bound, index, final));
            var len = new byte[4];
            BinaryPrimitives.WriteInt32BigEndian(len, n);
            await output.WriteAsync(len, ct);
            await output.WriteAsync(cipher, ct);
            await output.WriteAsync(tag, ct);
            if (final) break;
            (buf, next) = (next, buf);
            n = nextN;
            index++;
        }
    }

    /// <summary>Decrypts a file stored at <paramref name="path"/> with whichever of the keys (by key id) encrypted it.</summary>
    public static async Task DecryptAsync(Stream input, Stream output, IReadOnlyDictionary<string, byte[]> keys, string path, CancellationToken ct)
    {
        var header = new byte[HeaderSize];
        if (await ReadFullAsync(input, header, ct) < HeaderSize) throw new CryptographicException("Encrypted document is truncated.");
        CheckMagic(header);
        if (!keys.TryGetValue(Convert.ToHexString(header, 4, KeyIdSize), out var key))
            throw new CryptographicException("This document was encrypted with a key the server doesn't have (check STORAGE_ENCRYPTION_KEY and STORAGE_ENCRYPTION_NEW_KEY).");
        using var gcm = new AesGcm(key, TagSize);
        var prefix = header[(4 + KeyIdSize)..];
        var bound = Bound(path, header);
        var lenBuf = new byte[4];
        uint index = 0;
        var pendingLen = await ReadFullAsync(input, lenBuf, ct) == 4 ? BinaryPrimitives.ReadInt32BigEndian(lenBuf) : -1;
        if (pendingLen < 0) throw new CryptographicException("Encrypted document is truncated.");
        while (true)
        {
            // A length is only read when another chunk follows, so it must be a real one: a negative length here (not
            // written by EncryptAsync) would otherwise end the loop after a chunk that isn't the final one (truncation).
            if (pendingLen < 0 || pendingLen > ChunkSize) throw new CryptographicException("Invalid chunk.");
            var cipher = new byte[pendingLen];
            var tag = new byte[TagSize];
            await input.ReadExactlyAsync(cipher, ct);
            await input.ReadExactlyAsync(tag, ct);
            var more = await ReadFullAsync(input, lenBuf, ct) == 4;
            var plain = new byte[pendingLen];
            gcm.Decrypt(Nonce(prefix, index), cipher, tag, plain, Aad(bound, index, !more));
            await output.WriteAsync(plain, ct);
            // The chunk just checked was authenticated as the final one: the document is complete.
            if (!more) break;
            pendingLen = BinaryPrimitives.ReadInt32BigEndian(lenBuf);
            index++;
        }
    }

    private static void CheckMagic(byte[] header)
    {
        if (header.AsSpan(0, 4).SequenceEqual(OldMagic))
            throw new CryptographicException("This document was stored in the old encryption format (before December 2026), which is no longer read. Upload it again.");
        if (!header.AsSpan(0, 4).SequenceEqual(Magic)) throw new CryptographicException("Unknown encrypted document format.");
    }

    /// <summary>What every chunk's authenticated data starts with: the file's storage path (hashed) and its header.</summary>
    private static byte[] Bound(string path, byte[] header)
    {
        var bound = new byte[32 + HeaderSize];
        SHA256.HashData(Encoding.UTF8.GetBytes(path), bound);
        header.CopyTo(bound, 32);
        return bound;
    }

    private static byte[] Nonce(byte[] prefix, uint index)
    {
        var nonce = new byte[12];
        prefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), index);
        return nonce;
    }

    private static byte[] Aad(byte[] bound, uint index, bool final)
    {
        var aad = new byte[bound.Length + 5];
        bound.CopyTo(aad, 0);
        BinaryPrimitives.WriteUInt32BigEndian(aad.AsSpan(bound.Length), index);
        aad[^1] = final ? (byte)1 : (byte)0;
        return aad;
    }

    private static async Task<int> ReadFullAsync(Stream s, byte[] buf, CancellationToken ct)
    {
        var total = 0;
        while (total < buf.Length)
        {
            var r = await s.ReadAsync(buf.AsMemory(total), ct);
            if (r == 0) break;
            total += r;
        }
        return total;
    }
}
