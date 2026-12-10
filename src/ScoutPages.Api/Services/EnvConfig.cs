namespace ScoutPages.Api.Services;

/// <summary>
/// Maps flat container-friendly environment variables (DATABASE_PROVIDER, SMTP_HOST, ...) onto the
/// hierarchical AppSettings configuration. Standard ASP.NET keys (e.g. Storage__Provider) also work.
/// </summary>
public static class EnvConfig
{
    /// <summary>Variable, configuration key, and what it does (shown on Admin > Environment, never with its value).</summary>
    public static readonly (string Env, string Key, string Description)[] Map =
    [
        ("PUBLIC_URL", "PublicUrl", "The address people use to reach the site (for example https://scouts.example.org). Used for links in emails and as the base of the social sign-in redirect addresses."),
        ("SITE_NAME", "SiteName", "Single-unit deployments: the unit's name when the site is first set up. After that it's the unit's own setting (Admin > Appearance)."),
        ("UNIT_TYPE", "UnitType", "troop, pack or custom (your own ranks and positions). Single-unit deployments: the unit's type when the site is first set up; after that it's the unit's own setting (Admin > Unit). Multi-unit deployments choose it when each unit is created."),
        ("DEPLOYMENT_MODE", "DeploymentMode", "single (default) or multi. Multi hosts many units, each with its own slug (/troop-12/... or troop-12.example.org), a public list of units with a Create a unit page, and a System Admin unit (the first one created)."),
        ("DATABASE_PROVIDER", "Database:Provider", "Which database to use: sqlite (a file, no server), sqlserver, mysql or postgres."),
        ("DATABASE_CONNECTION_STRING", "Database:ConnectionString", "How to connect to the database (server, database name, user, password, or the SQLite file path)."),
        ("DATABASE_MYSQL_VERSION", "Database:MySqlServerVersion", "MySQL only, optional: the server version (for example 8.0.36), so it isn't detected at start-up."),
        ("STORAGE_PROVIDER", "Storage:Provider", "Where documents, photos and site images are kept: local (a folder), azure, s3 or gcs."),
        ("STORAGE_ENCRYPTION_KEY", "Storage:EncryptionKey", "Base64 32-byte key that encrypts documents (including health forms) at rest. Blank = a key is made once and kept in the data protection key folder as storage.key (back it up). Keep a backup; changing or losing it makes stored documents unreadable."),
        ("STORAGE_ENCRYPTION_NEW_KEY", "Storage:NewEncryptionKey", "Changing the document encryption key: a new base64 32-byte key. On start-up, files are re-encrypted with it in the background (progress on Admin > Environment). When it's complete, move this key into STORAGE_ENCRYPTION_KEY, clear this one and restart. Blank = no change in progress."),
        ("STORAGE_LOCAL_PATH", "Storage:LocalPath", "The folder used when STORAGE_PROVIDER is local."),
        ("AZURE_STORAGE_CONNECTION_STRING", "Storage:AzureConnectionString", "Azure Blob Storage account connection string (STORAGE_PROVIDER=azure)."),
        ("AZURE_STORAGE_CONTAINER", "Storage:AzureContainer", "Azure Blob Storage container the files go in."),
        ("S3_BUCKET", "Storage:S3Bucket", "Amazon S3 (or S3-compatible) bucket the files go in (STORAGE_PROVIDER=s3)."),
        ("S3_REGION", "Storage:S3Region", "The S3 bucket's region, for example us-east-1."),
        ("S3_ACCESS_KEY", "Storage:S3AccessKey", "S3 access key id. Blank = the default AWS credentials (instance role, environment, profile)."),
        ("S3_SECRET_KEY", "Storage:S3SecretKey", "S3 secret access key that goes with S3_ACCESS_KEY."),
        ("S3_SERVICE_URL", "Storage:S3ServiceUrl", "Endpoint of an S3-compatible service (MinIO, Cloudflare R2, Wasabi). Blank for Amazon S3."),
        ("GCS_BUCKET", "Storage:GcsBucket", "Google Cloud Storage bucket the files go in (STORAGE_PROVIDER=gcs)."),
        ("GCS_CREDENTIALS_JSON", "Storage:GcsCredentialsJson", "Google service-account key JSON on one line. Blank = Application Default Credentials."),
        ("EMAIL_PROVIDER", "Email:Provider", "How email is sent: none (no email), smtp, sendgrid or mailgun."),
        ("EMAIL_FROM", "Email:FromAddress", "The address emails come from."),
        ("EMAIL_FROM_NAME", "Email:FromName", "The sender name shown on emails."),
        ("SMTP_HOST", "Email:SmtpHost", "SMTP relay server name (EMAIL_PROVIDER=smtp)."),
        ("SMTP_PORT", "Email:SmtpPort", "SMTP port, usually 587 (STARTTLS) or 465 (SSL)."),
        ("SMTP_SECURITY", "Email:SmtpSecurity", "SMTP encryption: auto, ssl, starttls or none."),
        ("SMTP_USERNAME", "Email:SmtpUsername", "User name for the SMTP relay. Blank = no sign-in."),
        ("SMTP_PASSWORD", "Email:SmtpPassword", "Password for the SMTP relay."),
        ("SMTP_BACKUP_SERVERS", "Email:SmtpBackups", "Optional: backup SMTP relays tried in order when the email provider fails, as a JSON list: [{\"host\": \"smtp.example.org\", \"port\": 587, \"security\": \"starttls\", \"username\": \"…\", \"password\": \"…\"}] (security and sign-in as for SMTP_SECURITY and SMTP_USERNAME; works with any EMAIL_PROVIDER, including none)."),
        ("EMAIL_API_KEY", "Email:ApiKey", "API key for SendGrid or Mailgun."),
        ("EMAIL_API_DOMAIN", "Email:ApiDomain", "Mailgun only: the sending domain."),
        ("EMAIL_API_BASE_URL", "Email:ApiBaseUrl", "Mailgun only: the API address (https://api.eu.mailgun.net for EU accounts)."),
        ("JWT_SECRET", "Auth:JwtSecret", "Secret that signs sign-in tokens. Blank = one is generated and saved in DATA_PROTECTION_PATH. Changing it signs everyone out."),
        ("JWT_EXPIRATION_MINUTES", "Auth:JwtExpirationMinutes", "How long a sign-in lasts, in minutes (default 720, 12 hours)."),
        ("AUTH_ALLOW_LOCAL_LOGIN", "Auth:AllowLocalLogin", "true or false: false turns email + password sign-in off in every unit; true lets each unit turn it on (Admin > Unit > Sign-in; units start with it off)."),
        ("AUTH_MICROSOFT_CLIENT_ID", "Auth:MicrosoftClientId", "Microsoft sign-in: the app (client) id. Setting it turns Microsoft sign-in on."),
        ("AUTH_MICROSOFT_CLIENT_SECRET", "Auth:MicrosoftClientSecret", "Microsoft sign-in: the client secret."),
        ("AUTH_MICROSOFT_TENANT", "Auth:MicrosoftTenant", "Which Microsoft accounts can sign in: common, consumers, organizations, or a tenant id."),
        ("AUTH_GOOGLE_CLIENT_ID", "Auth:GoogleClientId", "Google sign-in: the OAuth client id. Setting it turns Google sign-in on."),
        ("AUTH_GOOGLE_CLIENT_SECRET", "Auth:GoogleClientSecret", "Google sign-in: the OAuth client secret."),
        ("AUTH_FACEBOOK_APP_ID", "Auth:FacebookAppId", "Facebook sign-in: the app id. Setting it turns Facebook sign-in on."),
        ("AUTH_FACEBOOK_APP_SECRET", "Auth:FacebookAppSecret", "Facebook sign-in: the app secret."),
        ("AUTH_APPLE_CLIENT_ID", "Auth:AppleClientId", "Sign in with Apple: the Services ID. Setting it (with the team id, key id and key) turns Apple sign-in on."),
        ("AUTH_APPLE_TEAM_ID", "Auth:AppleTeamId", "Sign in with Apple: your Apple Developer team id."),
        ("AUTH_APPLE_KEY_ID", "Auth:AppleKeyId", "Sign in with Apple: the key id of the Sign in with Apple key."),
        ("AUTH_APPLE_PRIVATE_KEY", "Auth:ApplePrivateKey", "Sign in with Apple: the key's .p8 file contents (on one line, \\n for line breaks)."),
    ];

    /// <summary>Variables Program.cs reads itself (hosting settings that aren't part of AppSettings).</summary>
    public static readonly (string Env, string Section, string Description)[] Direct =
    [
        ("CORS_ORIGINS", "Site", "Comma-separated web addresses allowed to call the API from a browser. Only needed when the web app is served separately (default http://localhost:4200)."),
        ("MAX_UPLOAD_MB", "Site", "Largest upload accepted, in MB (default 50)."),
        ("TRUSTED_PROXIES", "Site", "Comma-separated addresses or ranges of reverse proxies whose X-Forwarded-For/-Proto/-Host headers are believed. Blank = loopback and private networks."),
        ("RATE_LIMIT_AUTH_PER_MINUTE", "Site", "Sign-in, registration and password-reset requests allowed per client address per minute (default 30; 0 = no limit)."),
        ("RATE_LIMIT_UNITS_PER_HOUR", "Site", "Multi-unit deployments: new units allowed per client address per hour (default 10; 0 = no limit)."),
        ("DOMAIN_VERIFICATION", "Site", "Tests only: skip accepts units' custom domains without their DNS TXT record. Never set it on a real site."),
        ("API_DOCS_ENABLED", "Site", "true turns on the API documentation at /swagger outside development. It lists every endpoint."),
        ("DATA_PROTECTION_PATH", "Site", "Folder for the server's own keys (sign-in cookies, the generated JWT secret, the test-account password). Keep it between restarts."),
    ];

    /// <summary>Every variable by section, for Admin > Environment. Names and descriptions only, never values.</summary>
    public static IEnumerable<(string Env, string Section, string Description)> Documentation() =>
        Map.Select(m => (m.Env, Section(m.Key), m.Description)).Concat(Direct);

    private static string Section(string key) => key.Split(':')[0] switch
    {
        "Database" => "Database",
        "Storage" => "Storage",
        "Email" => "Email",
        "Auth" => "Sign-in",
        _ => "Site",
    };

    public static void Apply(ConfigurationManager config)
    {
        var overrides = new Dictionary<string, string?>();
        foreach (var (env, key, _) in Map)
        {
            var v = Environment.GetEnvironmentVariable(env);
            if (v != null) overrides[key] = v;
        }
        config.AddInMemoryCollection(overrides);
    }
}
