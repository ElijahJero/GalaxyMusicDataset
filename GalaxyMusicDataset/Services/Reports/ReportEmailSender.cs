using GalaxyMusicDataset.Configuration;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Options;
using MimeKit;

namespace GalaxyMusicDataset.Services.Reports;

public sealed record EmailAttachment(string FileName, string ContentType, byte[] Content);

public sealed record OutgoingEmail(
    IReadOnlyList<string> To,
    string Subject,
    string Html,
    string Text,
    IReadOnlyList<EmailAttachment> Attachments);

public interface IReportEmailSender
{
    Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken);
}

public sealed class MailKitReportEmailSender(IOptionsMonitor<EmailReportOptions> options) : IReportEmailSender
{
    public async Task SendAsync(OutgoingEmail email, CancellationToken cancellationToken)
    {
        var smtp = options.CurrentValue.Smtp;
        if (string.IsNullOrWhiteSpace(smtp.Host) || string.IsNullOrWhiteSpace(smtp.FromAddress))
        {
            throw new InvalidOperationException("SMTP host and from address must be configured.");
        }

        var message = Build(email, smtp);
        using var client = new SmtpClient { Timeout = 30_000 };
        await client.ConnectAsync(smtp.Host.Trim(), smtp.Port, ResolveSecurity(smtp), cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(smtp.Username))
            {
                await client.AuthenticateAsync(smtp.Username.Trim(), smtp.Password ?? "", cancellationToken);
            }

            await client.SendAsync(new SendRequest(message), cancellationToken);
        }
        finally
        {
            await client.DisconnectAsync(true, CancellationToken.None);
        }
    }

    internal static MimeMessage Build(OutgoingEmail email, SmtpOptions smtp)
    {
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(smtp.FromName, smtp.FromAddress!.Trim()));
        foreach (var to in email.To)
        {
            message.To.Add(MailboxAddress.Parse(to));
        }

        message.Subject = email.Subject;
        var body = new BodyBuilder { HtmlBody = email.Html, TextBody = email.Text };
        foreach (var attachment in email.Attachments)
        {
            body.Attachments.Add(attachment.FileName, attachment.Content, ContentType.Parse(attachment.ContentType));
        }

        message.Body = body.ToMessageBody();
        return message;
    }

    internal static SecureSocketOptions ResolveSecurity(SmtpOptions smtp) => smtp.Security switch
    {
        SmtpSecurity.StartTls => SecureSocketOptions.StartTls,
        SmtpSecurity.SslOnConnect => SecureSocketOptions.SslOnConnect,
        SmtpSecurity.None => SecureSocketOptions.None,
        _ => smtp.Port == 465 ? SecureSocketOptions.SslOnConnect : SecureSocketOptions.StartTlsWhenAvailable
    };
}
