using ScoutPages.Core.Enums;

namespace ScoutPages.Core.Models;

public class AppSettings
{
    public string PublicUrl { get; set; } = "http://localhost:8080";
    /// <summary>
    /// single | multi. Single: the site is one unit (as before). Multi: it hosts many units, each with its own slug
    /// (/troop-12/… or troop-12.example.org), a public list of units, and a System Admin unit.
    /// </summary>
    public string DeploymentMode { get; set; } = "single";
    public bool MultiUnit => DeploymentMode.Trim().Equals("multi", StringComparison.OrdinalIgnoreCase);
    /// <summary>Single-unit deployments: the unit's name when it's first set up (then it's the unit's own setting).</summary>
    public string SiteName { get; set; } = "ScoutPages";
    /// <summary>troop | pack. Single-unit deployments: the unit's type when it's first set up (then it's the unit's own setting).</summary>
    public string UnitType { get; set; } = "troop";
    public OrgType OrgType => UnitType.Trim().ToLowerInvariant() switch { "pack" => OrgType.Pack, "custom" => OrgType.Custom, "district" => OrgType.District, _ => OrgType.Troop };
    public DatabaseSettings Database { get; set; } = new();
    public StorageSettings Storage { get; set; } = new();
    public EmailSettings Email { get; set; } = new();
    public AuthSettings Auth { get; set; } = new();
}

public class DatabaseSettings
{
    /// <summary>sqlite | sqlserver | mysql | postgres</summary>
    public string Provider { get; set; } = "sqlite";
    public string ConnectionString { get; set; } = "Data Source=./data/db/scoutpages.db";
    /// <summary>MySQL only, e.g. 8.0.36. Used when the server can't be auto-detected.</summary>
    public string? MySqlServerVersion { get; set; }
}

public class StorageSettings
{
    /// <summary>local | azure | s3 | gcs</summary>
    public string Provider { get; set; } = "local";
    /// <summary>Base64 32-byte key (or any passphrase, hashed to 256 bits). Blank = a key is made and kept in the data protection key folder (storage.key).</summary>
    public string EncryptionKey { get; set; } = string.Empty;
    /// <summary>
    /// Changing the key: a base64 32-byte key to move to. While set (and different from EncryptionKey), new files use it and
    /// existing ones are re-encrypted with it in the background; afterwards it becomes EncryptionKey and this is cleared.
    /// </summary>
    public string NewEncryptionKey { get; set; } = string.Empty;
    /// <summary>Set when STORAGE_ENCRYPTION_KEY is blank: the file holding the key made for this server.</summary>
    public string? GeneratedKeyFile { get; set; }
    public string LocalPath { get; set; } = "./data/storage";

    public string AzureConnectionString { get; set; } = string.Empty;
    public string AzureContainer { get; set; } = "scoutpages";

    public string S3Bucket { get; set; } = string.Empty;
    public string S3Region { get; set; } = "us-east-1";
    public string S3AccessKey { get; set; } = string.Empty;
    public string S3SecretKey { get; set; } = string.Empty;
    /// <summary>Optional custom endpoint for S3-compatible stores (MinIO, R2, Wasabi).</summary>
    public string S3ServiceUrl { get; set; } = string.Empty;

    public string GcsBucket { get; set; } = string.Empty;
    /// <summary>Service account JSON (inline). Blank = Application Default Credentials.</summary>
    public string GcsCredentialsJson { get; set; } = string.Empty;
}

public class EmailSettings
{
    /// <summary>none | smtp | sendgrid | mailgun</summary>
    public string Provider { get; set; } = "none";
    public string FromAddress { get; set; } = "noreply@scoutpages.local";
    public string FromName { get; set; } = "ScoutPages";
    public string SmtpHost { get; set; } = string.Empty;
    public int SmtpPort { get; set; } = 587;
    /// <summary>auto | ssl | starttls | none</summary>
    public string SmtpSecurity { get; set; } = "auto";
    public string SmtpUsername { get; set; } = string.Empty;
    public string SmtpPassword { get; set; } = string.Empty;
    public string ApiKey { get; set; } = string.Empty;
    /// <summary>Mailgun sending domain.</summary>
    public string ApiDomain { get; set; } = string.Empty;
    /// <summary>Mailgun API base (https://api.mailgun.net or https://api.eu.mailgun.net).</summary>
    public string ApiBaseUrl { get; set; } = string.Empty;
    /// <summary>
    /// SMTP_BACKUP_SERVERS: a JSON list of SMTP servers tried in order when the provider above fails:
    /// [{ "host": "smtp.example.org", "port": 587, "security": "starttls", "username": "…", "password": "…" }].
    /// </summary>
    public string SmtpBackups { get; set; } = string.Empty;

    /// <summary>The backup SMTP servers (SmtpBackups); an error when it isn't a JSON list of servers with a host.</summary>
    public List<SmtpServer> BackupServers()
    {
        if (string.IsNullOrWhiteSpace(SmtpBackups)) return [];
        var list = System.Text.Json.JsonSerializer.Deserialize<List<SmtpServer>>(SmtpBackups,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? [];
        if (list.Any(s => string.IsNullOrWhiteSpace(s.Host)))
            throw new FormatException("Every backup SMTP server needs a host.");
        return list;
    }

    /// <summary>The primary SMTP server (Provider smtp).</summary>
    public SmtpServer PrimarySmtp() => new() { Host = SmtpHost, Port = SmtpPort, Security = SmtpSecurity, Username = SmtpUsername, Password = SmtpPassword };
}

/// <summary>An SMTP relay and its sign-in (none when Username is blank).</summary>
public class SmtpServer
{
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    /// <summary>auto | ssl | starttls | none</summary>
    public string Security { get; set; } = "auto";
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
}

public class AuthSettings
{
    public string JwtSecret { get; set; } = string.Empty;
    public int JwtExpirationMinutes { get; set; } = 720;
    /// <summary>Allow email + password accounts alongside social login.</summary>
    public bool AllowLocalLogin { get; set; } = true;
    public string MicrosoftClientId { get; set; } = string.Empty;
    public string MicrosoftClientSecret { get; set; } = string.Empty;
    /// <summary>common | consumers | organizations | tenant id</summary>
    public string MicrosoftTenant { get; set; } = "common";
    public string GoogleClientId { get; set; } = string.Empty;
    public string GoogleClientSecret { get; set; } = string.Empty;
    public string FacebookAppId { get; set; } = string.Empty;
    public string FacebookAppSecret { get; set; } = string.Empty;
    /// <summary>Sign in with Apple: the Services ID (e.g. org.example.scoutpages.signin).</summary>
    public string AppleClientId { get; set; } = string.Empty;
    /// <summary>Sign in with Apple: the Apple Developer team id (10 characters).</summary>
    public string AppleTeamId { get; set; } = string.Empty;
    /// <summary>Sign in with Apple: the id of the Sign in with Apple key.</summary>
    public string AppleKeyId { get; set; } = string.Empty;
    /// <summary>Sign in with Apple: the key's .p8 contents (PEM; "\n" for line breaks on one line works too).</summary>
    public string ApplePrivateKey { get; set; } = string.Empty;
}
