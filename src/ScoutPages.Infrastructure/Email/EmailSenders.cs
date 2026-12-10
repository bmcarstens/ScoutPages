using System.Net.Http.Headers;
using System.Net.Http.Json;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Email;

internal static class Sender
{
    /// <summary>The message's own sender (a unit's), else EMAIL_FROM / EMAIL_FROM_NAME.</summary>
    public static (string Address, string Name) Of(EmailMessage m, EmailSettings s) =>
        (string.IsNullOrWhiteSpace(m.FromAddress) ? s.FromAddress : m.FromAddress,
         string.IsNullOrWhiteSpace(m.FromName) ? s.FromName : m.FromName);
}

/// <summary>Used when no email provider is configured: logs instead of sending.</summary>
public class LogOnlyEmailSender(ILogger<LogOnlyEmailSender> log) : IEmailSender
{
    public Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        log.LogInformation("Email (not sent, EMAIL_PROVIDER=none) to {Count} recipient(s){Cc}: {Subject}", m.To.Count,
            m.HasCc ? $" cc {m.Cc!.Count}" : "", m.Subject);
        log.LogDebug("Email recipients: {To}{Cc}", string.Join(", ", m.To), m.HasCc ? " cc " + string.Join(", ", m.Cc!) : "");
        // For trying things out without email (invitation and password reset links): only with Debug logging turned on.
        log.LogDebug("Email text: {Text}", m.TextBody);
        return Task.CompletedTask;
    }
}

/// <summary>
/// Sends through an SMTP relay (the primary one in EmailSettings, or a backup or a unit's own). With blockPrivateHosts
/// (a unit's own relay), a host on the server's own network (loopback, private, link-local addresses) is refused, so a
/// unit can't use the relay settings to reach the server's network.
/// </summary>
public class SmtpEmailSender(SmtpServer server, EmailSettings s, bool blockPrivateHosts = false) : IEmailSender
{
    public SmtpEmailSender(EmailSettings s) : this(s.PrimarySmtp(), s) { }

    public async Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        var (fromAddress, fromName) = Sender.Of(m, s);
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(fromName, fromAddress));
        if (m.HasCc)
        {
            // A youth member's email with their guardians copied: everyone on it sees who else is.
            foreach (var to in m.To) msg.To.Add(MailboxAddress.Parse(to));
            foreach (var cc in m.Cc!) msg.Cc.Add(MailboxAddress.Parse(cc));
        }
        else
        {
            // Recipients are BCC so member addresses aren't exposed to each other. The To header is an empty group, which is
            // never a recipient: addressing the sender instead made the relay deliver (or refuse) a copy to noreply.
            msg.To.Add(new GroupAddress("undisclosed-recipients"));
            foreach (var to in m.To) msg.Bcc.Add(MailboxAddress.Parse(to));
        }
        msg.Subject = m.Subject;
        msg.Body = new BodyBuilder { HtmlBody = m.HtmlBody, TextBody = m.TextBody }.ToMessageBody();

        using var client = new SmtpClient { Timeout = 30000 };
        var security = (server.Security ?? "auto").Trim().ToLowerInvariant() switch
        {
            "ssl" => SecureSocketOptions.SslOnConnect,
            "starttls" => SecureSocketOptions.StartTls,
            "none" => SecureSocketOptions.None,
            _ => SecureSocketOptions.Auto
        };
        if (blockPrivateHosts)
        {
            var socket = await PublicHost.ConnectAsync(server.Host, server.Port, ct);
            await client.ConnectAsync(socket, server.Host, server.Port, security, ct);
        }
        else await client.ConnectAsync(server.Host, server.Port, security, ct);
        if (!string.IsNullOrEmpty(server.Username))
            await client.AuthenticateAsync(server.Username, server.Password, ct);
        await client.SendAsync(msg, ct);
        await client.DisconnectAsync(true, ct);
    }
}

/// <summary>Connections only to hosts on the public internet (a unit's own mail relay).</summary>
public static class PublicHost
{
    /// <summary>Whether an address is on the public internet (not loopback, private, link-local, shared or multicast).</summary>
    public static bool IsPublic(System.Net.IPAddress ip)
    {
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();
        if (System.Net.IPAddress.IsLoopback(ip) || ip.Equals(System.Net.IPAddress.Any) || ip.Equals(System.Net.IPAddress.IPv6Any)) return false;
        if (ip.AddressFamily == System.Net.Sockets.AddressFamily.InterNetworkV6)
            return !(ip.IsIPv6LinkLocal || ip.IsIPv6SiteLocal || ip.IsIPv6Multicast || ip.IsIPv6UniqueLocal);
        var b = ip.GetAddressBytes();
        return !(b[0] == 10 || b[0] == 0 || b[0] >= 224 || (b[0] == 172 && b[1] >= 16 && b[1] <= 31) || (b[0] == 192 && b[1] == 168)
                 || (b[0] == 169 && b[1] == 254) || (b[0] == 100 && b[1] >= 64 && b[1] <= 127) || (b[0] == 192 && b[1] == 0 && b[2] == 0)
                 || (b[0] == 198 && (b[1] == 18 || b[1] == 19)));
    }

    /// <summary>A connected socket to the host, refused when any of its addresses isn't public.</summary>
    public static async Task<System.Net.Sockets.Socket> ConnectAsync(string host, int port, CancellationToken ct)
    {
        var addresses = System.Net.IPAddress.TryParse(host, out var literal) ? [literal] : await System.Net.Dns.GetHostAddressesAsync(host, ct);
        if (addresses.Length == 0) throw new InvalidOperationException($"{host} has no address.");
        if (addresses.Any(a => !IsPublic(a))) throw new InvalidOperationException($"{host} is on a private network, which a unit's own mail relay can't use.");
        Exception? last = null;
        foreach (var a in addresses)
        {
            var socket = new System.Net.Sockets.Socket(a.AddressFamily, System.Net.Sockets.SocketType.Stream, System.Net.Sockets.ProtocolType.Tcp);
            try
            {
                using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
                timeout.CancelAfter(TimeSpan.FromSeconds(30));
                await socket.ConnectAsync(a, port, timeout.Token);
                return socket;
            }
            catch (Exception ex) when (ex is System.Net.Sockets.SocketException or OperationCanceledException && !ct.IsCancellationRequested)
            {
                socket.Dispose(); last = ex;
            }
        }
        throw last ?? new InvalidOperationException($"Couldn't connect to {host}.");
    }
}

/// <summary>One way to send: its description ("SMTP smtp.example.org:587"), whether it's a unit's own, and the sender.</summary>
public record EmailRoute(string Label, bool UnitOwn, IEmailSender Sender);

/// <summary>Every way to send failed: what each one said.</summary>
public class EmailSendException(IReadOnlyList<(EmailRoute Route, Exception Error)> failures)
    : Exception("Sending failed: " + string.Join("; ", failures.Select(f => $"{f.Route.Label}: {f.Error.Message}")))
{
    public IReadOnlyList<(EmailRoute Route, Exception Error)> Failures { get; } = failures;
}

/// <summary>
/// Tries each route in order until one sends: a unit's own provider and its backups, then the site's provider and its
/// backup SMTP servers (SMTP_BACKUP_SERVERS). A route that fails is logged and the next is tried.
/// </summary>
public class FailoverEmailSender(IReadOnlyList<EmailRoute> routes, ILogger log) : IEmailSender
{
    public IReadOnlyList<EmailRoute> Routes => routes;

    public Task SendAsync(EmailMessage m, CancellationToken ct = default) => SendAsync(m, null, ct);

    /// <param name="messageFor">The message as each route sends it (a unit's own provider, from the unit's own address).</param>
    public async Task SendAsync(EmailMessage m, Func<EmailRoute, EmailMessage>? messageFor, CancellationToken ct)
    {
        var failures = new List<(EmailRoute, Exception)>();
        foreach (var route in routes)
        {
            try
            {
                await route.Sender.SendAsync(messageFor?.Invoke(route) ?? m, ct);
                if (failures.Count > 0) log.LogInformation("Email '{Subject}' sent through {Route} after {Count} failed", m.Subject, route.Label, failures.Count);
                return;
            }
            catch (Exception ex) when (ex is not OperationCanceledException || !ct.IsCancellationRequested)
            {
                log.LogWarning("Email '{Subject}' couldn't be sent through {Route}: {Error}", m.Subject, route.Label, ex.Message);
                failures.Add((route, ex));
            }
        }
        throw new EmailSendException(failures);
    }

    /// <summary>
    /// The ways to send with an email configuration: its provider (none: no route), then its backup SMTP servers. unitOwn:
    /// a unit's own configuration (relays on private networks refused).
    /// </summary>
    public static List<EmailRoute> RoutesFor(EmailSettings s, Func<HttpClient> http, bool unitOwn)
    {
        var who = unitOwn ? "Unit's " : "";
        var routes = new List<EmailRoute>();
        switch (s.Provider.Trim().ToLowerInvariant())
        {
            case "smtp":
                routes.Add(new($"{who}SMTP {s.SmtpHost}:{s.SmtpPort}", unitOwn, new SmtpEmailSender(s.PrimarySmtp(), s, unitOwn)));
                break;
            case "sendgrid":
                routes.Add(new($"{who}SendGrid", unitOwn, new SendGridEmailSender(http(), s)));
                break;
            case "mailgun":
                routes.Add(new($"{who}Mailgun {s.ApiDomain}", unitOwn, new MailgunEmailSender(http(), s)));
                break;
        }
        foreach (var b in s.BackupServers())
            routes.Add(new($"{who}backup SMTP {b.Host}:{b.Port}", unitOwn, new SmtpEmailSender(b, s, unitOwn)));
        return routes;
    }
}

public class SendGridEmailSender(HttpClient http, EmailSettings s) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        var (fromAddress, fromName) = Sender.Of(m, s);
        var content = new List<object> { new { type = "text/html", value = m.HtmlBody } };
        if (m.TextBody != null) content.Insert(0, new { type = "text/plain", value = m.TextBody });
        var payload = new
        {
            // One personalization per recipient keeps addresses private; a copied email is one personalization with cc.
            personalizations = m.HasCc
                ? new object[] { new { to = m.To.Select(t => new { email = t }).ToArray(), cc = m.Cc!.Select(c => new { email = c }).ToArray() } }
                : m.To.Select(t => (object)new { to = new[] { new { email = t } } }).ToArray(),
            from = new { email = fromAddress, name = fromName },
            subject = m.Subject,
            content
        };
        using var req = new HttpRequestMessage(HttpMethod.Post, "https://api.sendgrid.com/v3/mail/send")
        {
            Content = JsonContent.Create(payload)
        };
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", s.ApiKey);
        var resp = await http.SendAsync(req, ct);
        resp.EnsureSuccessStatusCode();
    }
}

public class MailgunEmailSender(HttpClient http, EmailSettings s) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        var (fromAddress, fromName) = Sender.Of(m, s);
        var from = new MailboxAddress(fromName, fromAddress).ToString(true);
        var baseUrl = string.IsNullOrWhiteSpace(s.ApiBaseUrl) ? "https://api.mailgun.net" : s.ApiBaseUrl.TrimEnd('/');
        // Each recipient separately, or (copied email) one message to all of them with the Cc.
        var sends = m.HasCc ? [string.Join(",", m.To)] : m.To;
        foreach (var to in sends)
        {
            var form = new List<KeyValuePair<string, string>>
            {
                new("from", from),
                new("to", to),
                new("subject", m.Subject),
                new("html", m.HtmlBody)
            };
            if (m.HasCc) form.Add(new("cc", string.Join(",", m.Cc!)));
            if (m.TextBody != null) form.Add(new("text", m.TextBody));
            using var req = new HttpRequestMessage(HttpMethod.Post, $"{baseUrl}/v3/{s.ApiDomain}/messages")
            {
                Content = new FormUrlEncodedContent(form)
            };
            req.Headers.Authorization = new AuthenticationHeaderValue("Basic",
                Convert.ToBase64String(System.Text.Encoding.ASCII.GetBytes($"api:{s.ApiKey}")));
            var resp = await http.SendAsync(req, ct);
            resp.EnsureSuccessStatusCode();
        }
    }
}
