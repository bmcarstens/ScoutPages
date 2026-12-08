using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.Logging;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Storage;

/// <summary>
/// Stores documents through the configured blob store. When an encryption key is configured,
/// content is encrypted at rest with AES-256-GCM in 64 KB authenticated chunks. A blank key stores
/// documents unencrypted (as required by configuration). Each unit's files are in its own folder, named by its
/// organization id ("12/2026/12/...").
/// </summary>
public class DocumentStorage : IDocumentStorage
{
    private static readonly byte[] Magic = "SPE1"u8.ToArray();
    private const int ChunkSize = 64 * 1024;
    private const int TagSize = 16;
    private readonly IBlobStore _store;
    private readonly byte[]? _key;
    private readonly ITenantProvider? _tenant;

    public bool EncryptionEnabled => _key != null;

    public DocumentStorage(IBlobStore store, StorageSettings settings, ILogger<DocumentStorage> log, ITenantProvider? tenant = null)
    {
        _store = store;
        _key = ParseKey(settings.EncryptionKey, log);
        _tenant = tenant;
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

    public async Task<(string Path, bool Encrypted)> StoreAsync(Stream content, string fileName, string contentType, CancellationToken ct = default)
    {
        // File names are never part of the storage path, so names (which can be sensitive) don't leak into storage.
        var unit = _tenant?.OrganizationId ?? throw new InvalidOperationException("No unit is chosen, so there's no folder to store the document in.");
        var path = $"{UnitFolder(unit)}{DateTime.UtcNow:yyyy/MM}/{Guid.NewGuid():N}";
        if (_key == null)
        {
            await using var plain = TempFile.Create();
            await content.CopyToAsync(plain, ct);
            plain.Position = 0;
            await _store.SaveAsync(path, plain, contentType, ct);
            return (path, false);
        }

        await using var tmp = TempFile.Create();
        await EncryptAsync(content, tmp, _key, ct);
        tmp.Position = 0;
        await _store.SaveAsync(path, tmp, "application/octet-stream", ct);
        return (path, true);
    }

    public async Task<Stream> OpenAsync(string path, bool encrypted, CancellationToken ct = default)
    {
        var src = await _store.OpenReadAsync(path, ct);
        if (!encrypted) return src;
        if (_key == null) { await src.DisposeAsync(); throw new InvalidOperationException("Document is encrypted but no encryption key is configured."); }
        var tmp = TempFile.Create();
        await using (src) await DecryptAsync(src, tmp, _key, ct);
        tmp.Position = 0;
        return tmp;
    }

    public Task DeleteAsync(string path, CancellationToken ct = default) => _store.DeleteAsync(path, ct);

    // Format: "SPE1" | 8-byte nonce prefix | chunks of [4-byte len][ciphertext][16-byte tag].
    // Nonce = prefix + 4-byte chunk counter. AAD = chunk index + final flag, so chunks can't be reordered or truncated.
    public static async Task EncryptAsync(Stream input, Stream output, byte[] key, CancellationToken ct)
    {
        using var gcm = new AesGcm(key, TagSize);
        var prefix = RandomNumberGenerator.GetBytes(8);
        await output.WriteAsync(Magic, ct);
        await output.WriteAsync(prefix, ct);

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
            gcm.Encrypt(Nonce(prefix, index), buf.AsSpan(0, n), cipher, tag, Aad(index, final));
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

    public static async Task DecryptAsync(Stream input, Stream output, byte[] key, CancellationToken ct)
    {
        using var gcm = new AesGcm(key, TagSize);
        var header = new byte[12];
        await input.ReadExactlyAsync(header, ct);
        if (!header.AsSpan(0, 4).SequenceEqual(Magic)) throw new CryptographicException("Unknown encrypted document format.");
        var prefix = header[4..12];
        var lenBuf = new byte[4];
        uint index = 0;
        var pendingLen = await ReadFullAsync(input, lenBuf, ct) == 4 ? BinaryPrimitives.ReadInt32BigEndian(lenBuf) : -1;
        if (pendingLen < 0) throw new CryptographicException("Encrypted document is truncated.");
        while (pendingLen >= 0)
        {
            if (pendingLen > ChunkSize) throw new CryptographicException("Invalid chunk.");
            var cipher = new byte[pendingLen];
            var tag = new byte[TagSize];
            await input.ReadExactlyAsync(cipher, ct);
            await input.ReadExactlyAsync(tag, ct);
            var more = await ReadFullAsync(input, lenBuf, ct) == 4;
            var plain = new byte[pendingLen];
            gcm.Decrypt(Nonce(prefix, index), cipher, tag, plain, Aad(index, !more));
            await output.WriteAsync(plain, ct);
            pendingLen = more ? BinaryPrimitives.ReadInt32BigEndian(lenBuf) : -1;
            index++;
        }
    }

    private static byte[] Nonce(byte[] prefix, uint index)
    {
        var nonce = new byte[12];
        prefix.CopyTo(nonce, 0);
        BinaryPrimitives.WriteUInt32BigEndian(nonce.AsSpan(8), index);
        return nonce;
    }

    private static byte[] Aad(uint index, bool final)
    {
        var aad = new byte[5];
        BinaryPrimitives.WriteUInt32BigEndian(aad, index);
        aad[4] = final ? (byte)1 : (byte)0;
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
