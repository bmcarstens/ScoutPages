using System.Net.Http.Headers;
using System.Net.Http.Json;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using MimeKit;
using ScoutPages.Core.Interfaces;
using ScoutPages.Core.Models;

namespace ScoutPages.Infrastructure.Email;

/// <summary>Used when no email provider is configured: logs instead of sending.</summary>
public class LogOnlyEmailSender(ILogger<LogOnlyEmailSender> log) : IEmailSender
{
    public Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        log.LogInformation("Email (not sent, EMAIL_PROVIDER=none) to {Count} recipient(s): {Subject}", m.To.Count, m.Subject);
        // For trying things out without email (invitation and password reset links): only with Debug logging turned on.
        log.LogDebug("Email text: {Text}", m.TextBody);
        return Task.CompletedTask;
    }
}

public class SmtpEmailSender(EmailSettings s) : IEmailSender
{
    public async Task SendAsync(EmailMessage m, CancellationToken ct = default)
    {
        var msg = new MimeMessage();
        msg.From.Add(new MailboxAddress(s.FromName, s.FromAddress));
        // Send to the sender and BCC recipients so member addresses aren't exposed to each other.
        msg.To.Add(new MailboxAddress(s.FromName, s.FromAddress));
        foreach (var to in m.To) msg.Bcc.Add(MailboxAddress.Parse(to));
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
        var content = new List<object> { new { type = "text/html", value = m.HtmlBody } };
        if (m.TextBody != null) content.Insert(0, new { type = "text/plain", value = m.TextBody });
        var payload = new
        {
            // One personalization per recipient keeps addresses private.
            personalizations = m.To.Select(t => new { to = new[] { new { email = t } } }).ToArray(),
            from = new { email = s.FromAddress, name = s.FromName },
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
        var baseUrl = string.IsNullOrWhiteSpace(s.ApiBaseUrl) ? "https://api.mailgun.net" : s.ApiBaseUrl.TrimEnd('/');
        foreach (var to in m.To)
        {
            var form = new List<KeyValuePair<string, string>>
            {
                new("from", $"{s.FromName} <{s.FromAddress}>"),
                new("to", to),
                new("subject", m.Subject),
                new("html", m.HtmlBody)
            };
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
