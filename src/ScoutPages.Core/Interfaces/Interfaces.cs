namespace ScoutPages.Core.Interfaces;

/// <summary>Raw blob storage. Encryption is applied by a wrapper, not by providers.</summary>
public interface IBlobStore
{
    string Name { get; }
    Task SaveAsync(string path, Stream content, string contentType, CancellationToken ct = default);
    Task<Stream> OpenReadAsync(string path, CancellationToken ct = default);
    Task<bool> ExistsAsync(string path, CancellationToken ct = default);
    /// <summary>Only used by a site reset; documents are otherwise never removed. Missing blobs are ignored.</summary>
    Task DeleteAsync(string path, CancellationToken ct = default);
}

/// <summary>Document storage with optional at-rest encryption.</summary>
public interface IDocumentStorage
{
    bool EncryptionEnabled { get; }
    Task<(string Path, bool Encrypted)> StoreAsync(Stream content, string fileName, string contentType, CancellationToken ct = default);
    Task<Stream> OpenAsync(string path, bool encrypted, CancellationToken ct = default);
    Task DeleteAsync(string path, CancellationToken ct = default);
}

/// <summary>
/// An email to send. FromAddress / FromName replace EMAIL_FROM / EMAIL_FROM_NAME when given (a unit's own sender).
/// Without Cc, each recipient gets their own copy and can't see the others. With Cc (a youth member's guardians), it's one
/// email: the To and Cc addresses are visible to everyone on it.
/// </summary>
public record EmailMessage(IReadOnlyList<string> To, string Subject, string HtmlBody, string? TextBody = null,
    string? FromAddress = null, string? FromName = null, IReadOnlyList<string>? Cc = null)
{
    public bool HasCc => Cc is { Count: > 0 };
}

public interface IEmailSender
{
    Task SendAsync(EmailMessage message, CancellationToken ct = default);
}

/// <summary>
/// The organization (unit) the current request works in. The database context filters every query by it and stamps
/// it on new rows; null means no unit is chosen, so tenant queries return nothing.
/// </summary>
public interface ITenantProvider
{
    int? OrganizationId { get; }
}
