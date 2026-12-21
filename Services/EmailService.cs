using System.Net;
using System.Net.Mail;
using System.Threading.Channels;
using Microsoft.Extensions.Options;

namespace LumeraBackend.Services;

public class EmailSettings
{
    public const string SectionName = "Email";

    public string Host { get; set; } = "smtp.gmail.com";
    public int Port { get; set; } = 587;
    public bool EnableSsl { get; set; } = true;
    public string Username { get; set; } = "";
    public string Password { get; set; } = "";
    public string FromAddress { get; set; } = "";
    public string FromName { get; set; } = "LUMÉRA BEAUTY";
    public string ContactInbox { get; set; } = "";

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(Host) &&
        !string.IsNullOrWhiteSpace(Username) &&
        !string.IsNullOrWhiteSpace(Password);

    public string SenderAddress =>
        string.IsNullOrWhiteSpace(FromAddress) ? Username : FromAddress;

    public string InboxAddress =>
        string.IsNullOrWhiteSpace(ContactInbox) ? SenderAddress : ContactInbox;
}

public class EmailMessage
{
    public string To { get; set; } = "";
    public string Subject { get; set; } = "";
    public string HtmlBody { get; set; } = "";
    public string TextBody { get; set; } = "";
    public string ReplyTo { get; set; } = "";
}

public class EmailSender
{
    private readonly IOptionsMonitor<EmailSettings> settings;

    public EmailSender(IOptionsMonitor<EmailSettings> settings)
    {
        this.settings = settings;
    }

    public bool IsConfigured => settings.CurrentValue.IsConfigured;

    public string InboxAddress => settings.CurrentValue.InboxAddress;

    public async Task SendAsync(EmailMessage message, CancellationToken cancellationToken = default)
    {
        EmailSettings current = settings.CurrentValue;

        if (!current.IsConfigured)
        {
            throw new InvalidOperationException("Email is not configured.");
        }

        using var mail = new MailMessage
        {
            From = new MailAddress(current.SenderAddress, current.FromName),
            Subject = message.Subject,
            Body = message.TextBody,
            IsBodyHtml = false,
            BodyEncoding = System.Text.Encoding.UTF8,
            SubjectEncoding = System.Text.Encoding.UTF8
        };

        mail.To.Add(new MailAddress(message.To));

        mail.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(
            message.HtmlBody,
            System.Text.Encoding.UTF8,
            "text/html"
        ));

        if (!string.IsNullOrWhiteSpace(message.ReplyTo))
        {
            mail.ReplyToList.Add(new MailAddress(message.ReplyTo));
        }

        using var client = new SmtpClient(current.Host, current.Port)
        {
            EnableSsl = current.EnableSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            UseDefaultCredentials = false,
            Credentials = new NetworkCredential(current.Username, current.Password),
            Timeout = 20000
        };

        await client.SendMailAsync(mail, cancellationToken);
    }
}

public class EmailQueue
{
    private readonly Channel<EmailMessage> channel = Channel.CreateUnbounded<EmailMessage>();
    private readonly EmailSender sender;
    private readonly ILogger<EmailQueue> logger;

    public EmailQueue(EmailSender sender, ILogger<EmailQueue> logger)
    {
        this.sender = sender;
        this.logger = logger;
    }

    public bool Enqueue(EmailMessage message)
    {
        if (!sender.IsConfigured || string.IsNullOrWhiteSpace(message.To))
        {
            logger.LogInformation("Email \"{Subject}\" was not sent because email is not configured.", message.Subject);
            return false;
        }

        return channel.Writer.TryWrite(message);
    }

    public ChannelReader<EmailMessage> Reader => channel.Reader;
}

public class EmailBackgroundService : BackgroundService
{
    private const int MaximumAttempts = 3;

    private readonly EmailQueue queue;
    private readonly EmailSender sender;
    private readonly ILogger<EmailBackgroundService> logger;

    public EmailBackgroundService(
        EmailQueue queue,
        EmailSender sender,
        ILogger<EmailBackgroundService> logger)
    {
        this.queue = queue;
        this.sender = sender;
        this.logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        await foreach (EmailMessage message in queue.Reader.ReadAllAsync(stoppingToken))
        {
            for (int attempt = 1; attempt <= MaximumAttempts; attempt++)
            {
                try
                {
                    await sender.SendAsync(message, stoppingToken);
                    logger.LogInformation("Email \"{Subject}\" sent.", message.Subject);
                    break;
                }
                catch (Exception exception) when (exception is not OperationCanceledException)
                {
                    logger.LogWarning(
                        exception,
                        "Sending email \"{Subject}\" failed (attempt {Attempt} of {Maximum}).",
                        message.Subject,
                        attempt,
                        MaximumAttempts
                    );

                    if (attempt < MaximumAttempts)
                    {
                        await Task.Delay(TimeSpan.FromSeconds(5 * attempt), stoppingToken);
                    }
                }
            }
        }
    }
}
