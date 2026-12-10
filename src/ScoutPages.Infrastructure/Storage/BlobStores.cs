using Amazon;
using Amazon.Runtime;
using Amazon.S3;
using Amazon.S3.Model;
using Azure.Storage.Blobs;
using Azure.Storage.Blobs.Models;
using Google.Apis.Auth.OAuth2;
using Google.Cloud.Storage.V1;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Storage;

public class LocalBlobStore : IBlobStore
{
    private readonly string _root;
    public string Name => "local";

    public LocalBlobStore(StorageSettings s)
    {
        _root = Path.GetFullPath(s.LocalPath);
        Directory.CreateDirectory(_root);
    }

    private string Resolve(string path)
    {
        var full = Path.GetFullPath(Path.Combine(_root, path.Replace('/', Path.DirectorySeparatorChar)));
        if (!full.StartsWith(_root + Path.DirectorySeparatorChar, StringComparison.Ordinal))
            throw new UnauthorizedAccessException("Invalid storage path.");
        return full;
    }

    public async Task SaveAsync(string path, Stream content, string contentType, CancellationToken ct = default)
    {
        var full = Resolve(path);
        Directory.CreateDirectory(Path.GetDirectoryName(full)!);
        // CreateNew: stored documents are immutable and never overwritten.
        await using var fs = new FileStream(full, FileMode.CreateNew, FileAccess.Write);
        await content.CopyToAsync(fs, ct);
    }

    public Task<Stream> OpenReadAsync(string path, CancellationToken ct = default) =>
        Task.FromResult<Stream>(new FileStream(Resolve(path), FileMode.Open, FileAccess.Read, FileShare.Read, 81920, true));

    public Task<bool> ExistsAsync(string path, CancellationToken ct = default) => Task.FromResult(File.Exists(Resolve(path)));

    /// <summary>Removes the file, then any folders it leaves empty (never the storage root).</summary>
    public Task DeleteAsync(string path, CancellationToken ct = default)
    {
        var full = Resolve(path);
        File.Delete(full);
        for (var dir = Path.GetDirectoryName(full); dir != null && dir.Length > _root.Length; dir = Path.GetDirectoryName(dir))
        {
            try
            {
                if (Directory.EnumerateFileSystemEntries(dir).Any()) break;
                Directory.Delete(dir);
            }
            catch (IOException) { break; } // in use or just refilled: leave it
        }
        return Task.CompletedTask;
    }

    public Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var dir = Resolve(prefix.TrimEnd('/') + "/x");
        dir = Path.GetDirectoryName(dir)!;
        IReadOnlyList<string> files = Directory.Exists(dir)
            ? Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)
                .Select(f => Path.GetRelativePath(_root, f).Replace(Path.DirectorySeparatorChar, '/')).Order(StringComparer.Ordinal).ToList()
            : [];
        return Task.FromResult(files);
    }
}

public class AzureBlobStore : IBlobStore
{
    private readonly BlobContainerClient _container;
    public string Name => "azure";

    public AzureBlobStore(StorageSettings s)
    {
        _container = new BlobContainerClient(s.AzureConnectionString, s.AzureContainer);
        _container.CreateIfNotExists(PublicAccessType.None);
    }

    public async Task SaveAsync(string path, Stream content, string contentType, CancellationToken ct = default) =>
        await _container.GetBlobClient(path).UploadAsync(content,
            new BlobUploadOptions { HttpHeaders = new BlobHttpHeaders { ContentType = contentType } }, ct);

    public async Task<Stream> OpenReadAsync(string path, CancellationToken ct = default) =>
        await _container.GetBlobClient(path).OpenReadAsync(cancellationToken: ct);

    public async Task<bool> ExistsAsync(string path, CancellationToken ct = default) =>
        (await _container.GetBlobClient(path).ExistsAsync(ct)).Value;

    public async Task DeleteAsync(string path, CancellationToken ct = default) =>
        await _container.GetBlobClient(path).DeleteIfExistsAsync(cancellationToken: ct);

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var list = new List<string>();
        await foreach (var b in _container.GetBlobsAsync(BlobTraits.None, BlobStates.None, prefix, ct)) list.Add(b.Name);
        return list;
    }
}

public class S3BlobStore : IBlobStore
{
    private readonly IAmazonS3 _s3;
    private readonly string _bucket;
    public string Name => "s3";

    public S3BlobStore(StorageSettings s)
    {
        var cfg = new AmazonS3Config();
        if (!string.IsNullOrWhiteSpace(s.S3ServiceUrl)) { cfg.ServiceURL = s.S3ServiceUrl; cfg.ForcePathStyle = true; }
        else cfg.RegionEndpoint = RegionEndpoint.GetBySystemName(s.S3Region);
        _s3 = string.IsNullOrWhiteSpace(s.S3AccessKey)
            ? new AmazonS3Client(cfg) // instance role / default credential chain
            : new AmazonS3Client(new BasicAWSCredentials(s.S3AccessKey, s.S3SecretKey), cfg);
        _bucket = s.S3Bucket;
    }

    public async Task SaveAsync(string path, Stream content, string contentType, CancellationToken ct = default) =>
        await _s3.PutObjectAsync(new PutObjectRequest
        {
            BucketName = _bucket, Key = path, InputStream = content, ContentType = contentType, AutoCloseStream = false
        }, ct);

    public async Task<Stream> OpenReadAsync(string path, CancellationToken ct = default)
    {
        var resp = await _s3.GetObjectAsync(_bucket, path, ct);
        return resp.ResponseStream;
    }

    public async Task<bool> ExistsAsync(string path, CancellationToken ct = default)
    {
        try { await _s3.GetObjectMetadataAsync(_bucket, path, ct); return true; }
        catch (AmazonS3Exception e) when (e.StatusCode == System.Net.HttpStatusCode.NotFound) { return false; }
    }

    public async Task DeleteAsync(string path, CancellationToken ct = default) => await _s3.DeleteObjectAsync(_bucket, path, ct);

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var list = new List<string>();
        var req = new ListObjectsV2Request { BucketName = _bucket, Prefix = prefix };
        while (true)
        {
            var resp = await _s3.ListObjectsV2Async(req, ct);
            list.AddRange((resp.S3Objects ?? []).Select(o => o.Key));
            if (resp.IsTruncated != true) break;
            req.ContinuationToken = resp.NextContinuationToken;
        }
        return list;
    }
}

public class GcsBlobStore : IBlobStore
{
    private readonly StorageClient _client;
    private readonly string _bucket;
    public string Name => "gcs";

    public GcsBlobStore(StorageSettings s)
    {
        _client = string.IsNullOrWhiteSpace(s.GcsCredentialsJson)
            ? StorageClient.Create()
            : StorageClient.Create(CredentialFactory.FromJson<ServiceAccountCredential>(s.GcsCredentialsJson).ToGoogleCredential());
        _bucket = s.GcsBucket;
    }

    public async Task SaveAsync(string path, Stream content, string contentType, CancellationToken ct = default) =>
        await _client.UploadObjectAsync(_bucket, path, contentType, content, cancellationToken: ct);

    public async Task<Stream> OpenReadAsync(string path, CancellationToken ct = default)
    {
        var tmp = TempFile.Create();
        await _client.DownloadObjectAsync(_bucket, path, tmp, cancellationToken: ct);
        tmp.Position = 0;
        return tmp;
    }

    public async Task<bool> ExistsAsync(string path, CancellationToken ct = default)
    {
        try { await _client.GetObjectAsync(_bucket, path, cancellationToken: ct); return true; }
        catch (Google.GoogleApiException e) when (e.HttpStatusCode == System.Net.HttpStatusCode.NotFound) { return false; }
    }

    public async Task DeleteAsync(string path, CancellationToken ct = default)
    {
        try { await _client.DeleteObjectAsync(_bucket, path, cancellationToken: ct); }
        catch (Google.GoogleApiException e) when (e.HttpStatusCode == System.Net.HttpStatusCode.NotFound) { }
    }

    public async Task<IReadOnlyList<string>> ListAsync(string prefix, CancellationToken ct = default)
    {
        var list = new List<string>();
        await foreach (var o in _client.ListObjectsAsync(_bucket, prefix).WithCancellation(ct)) list.Add(o.Name);
        return list;
    }
}

internal static class TempFile
{
    public static FileStream Create() => new(Path.Combine(Path.GetTempPath(), "sp-" + Guid.NewGuid().ToString("N")),
        FileMode.CreateNew, FileAccess.ReadWrite, FileShare.None, 81920, FileOptions.DeleteOnClose | FileOptions.Asynchronous);
}
