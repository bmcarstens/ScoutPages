using System.Threading.Channels;
using ScoutPages.Core.Interfaces;

namespace ScoutPages.Api.Services;

/// <summary>Background email queue so requests never wait on (or fail because of) the mail provider.</summary>
public class EmailQueue
{
    private readonly Channel<EmailMessage> _channel = Channel.CreateUnbounded<EmailMessage>();
    public void Enqueue(EmailMessage m) { if (m.To.Count > 0) _channel.Writer.TryWrite(m); }
    public ChannelReader<EmailMessage> Reader => _channel.Reader;
}

public class EmailWorker(EmailQueue queue, IServiceProvider sp, ILogger<EmailWorker> log) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken ct)
    {
        await foreach (var msg in queue.Reader.ReadAllAsync(ct))
        {
            try
            {
                using var scope = sp.CreateScope();
                await scope.ServiceProvider.GetRequiredService<IEmailSender>().SendAsync(msg, ct);
            }
            catch (Exception ex) { log.LogError(ex, "Failed to send email '{Subject}'", msg.Subject); }
        }
    }
}
