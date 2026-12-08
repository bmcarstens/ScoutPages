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

public class SmtpEmailSender(EmailSettings s) : IEmailSender
{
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

        using var client = new SmtpClient();
        var security = s.SmtpSecurity.ToLowerInvariant() switch
        {
            "ssl" => SecureSocketOptions.SslOnConnect,
            "starttls" => SecureSocketOptions.StartTls,
            "none" => SecureSocketOptions.None,
            _ => SecureSocketOptions.Auto
        };
        await client.ConnectAsync(s.SmtpHost, s.SmtpPort, security, ct);
        if (!string.IsNullOrEmpty(s.SmtpUsername))
            await client.AuthenticateAsync(s.SmtpUsername, s.SmtpPassword, ct);
        await client.SendAsync(msg, ct);
        await client.DisconnectAsync(true, ct);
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
