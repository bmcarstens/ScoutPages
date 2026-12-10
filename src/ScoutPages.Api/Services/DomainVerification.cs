using System.Security.Cryptography;
using DnsClient;

namespace ScoutPages.Api.Services;

/// <summary>
/// Proves a unit controls the custom domain it asks for: it adds a DNS TXT record "_scoutpages-verify.&lt;domain&gt;" holding
/// "scoutpages-verify=&lt;token&gt;", and the domain reaches the unit only once that record is found. Without it any unit could
/// claim a domain it doesn't own (squatting it, or catching visitors to another host this server answers on).
/// DOMAIN_VERIFICATION=skip (tests only) accepts any pending domain without looking it up.
/// </summary>
public class DomainVerification
{
    public DomainVerification(ILogger<DomainVerification> log)
    {
        if (Skip) log.LogWarning("DOMAIN_VERIFICATION=skip: custom domains are accepted without their DNS TXT record. For tests only.");
    }

    public const string RecordPrefix = "_scoutpages-verify.";
    public const string ValuePrefix = "scoutpages-verify=";

    /// <summary>Test deployments: verify without DNS (DOMAIN_VERIFICATION=skip).</summary>
    public bool Skip { get; } = string.Equals(Environment.GetEnvironmentVariable("DOMAIN_VERIFICATION"), "skip", StringComparison.OrdinalIgnoreCase);

    private readonly LookupClient dns = new(new LookupClientOptions
    {
        UseCache = false,
        Timeout = TimeSpan.FromSeconds(5),
        Retries = 1,
        ThrowDnsErrors = false,
    });

    public static string NewToken() =>
        Convert.ToBase64String(RandomNumberGenerator.GetBytes(16)).Replace('+', '-').Replace('/', '_').TrimEnd('=');

    public static string RecordName(string domain) => RecordPrefix + domain;
    public static string RecordValue(string token) => ValuePrefix + token;

    /// <summary>The domain's TXT record holds the token. Any DNS failure counts as "not found yet".</summary>
    public virtual async Task<bool> HasRecordAsync(string domain, string token, CancellationToken ct = default)
    {
        if (Skip) return true;
        try
        {
            var result = await dns.QueryAsync(RecordName(domain), QueryType.TXT, cancellationToken: ct);
            if (result.HasError) return false;
            var expected = RecordValue(token);
            return result.Answers.TxtRecords().Any(r => string.Equals(string.Concat(r.Text).Trim(), expected, StringComparison.Ordinal));
        }
        catch (Exception) when (!ct.IsCancellationRequested) { return false; }
    }
}
