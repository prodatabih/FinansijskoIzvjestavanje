using FinIzv.Application.Abstractions;
using MailKit.Net.Smtp;
using MailKit.Security;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using MimeKit;

namespace FinIzv.Infrastructure.Email;

public sealed class SmtpOptions
{
    public const string SectionName = "Smtp";
    public string Host { get; set; } = string.Empty;
    public int Port { get; set; } = 587;
    public bool UseSsl { get; set; } = true;
    public string Username { get; set; } = string.Empty;
    public string Password { get; set; } = string.Empty;
    public string FromEmail { get; set; } = string.Empty;
    public string FromName { get; set; } = "Finansijsko izvještavanje";
    public string PublicBaseUrl { get; set; } = "https://bilans.biztools.ba";
}

/// <summary>
/// MailKit SMTP klijent za slanje sistemskih poruka (reset zaboravljene lozinke).
/// Podržava STARTTLS (587/2525), implicitni SSL (465), AUTH PLAIN i AUTH LOGIN (Brevo, Gmail, itd.).
/// Kada SMTP nije konfigurisan, uredno loguje upozorenje bez rušenja aplikacije.
/// </summary>
public sealed class SmtpEmailSenderService(
    IOptions<SmtpOptions> optionsAccessor,
    ILogger<SmtpEmailSenderService> logger) : IEmailSenderService
{
    private readonly SmtpOptions _options = optionsAccessor.Value;

    public bool IsConfigured =>
        !string.IsNullOrWhiteSpace(_options.Host) &&
        !string.IsNullOrWhiteSpace(_options.FromEmail);

    public string PublicBaseUrl =>
        string.IsNullOrWhiteSpace(_options.PublicBaseUrl)
            ? "https://bilans.biztools.ba"
            : _options.PublicBaseUrl.TrimEnd('/');

    public async Task SendAsync(string toEmail, string subject, string htmlBody, string plainTextBody, CancellationToken ct = default)
    {
        if (!IsConfigured)
        {
            logger.LogWarning("SMTP server nije konfigurisan (Smtp:Host ili Smtp:FromEmail je prazan). E-mail za {To} ('{Subject}') nije poslan.", toEmail, subject);
            return;
        }

        var fromName = string.IsNullOrWhiteSpace(_options.FromName) ? "FinIzv" : _options.FromName.Trim();
        var message = new MimeMessage();
        message.From.Add(new MailboxAddress(fromName, _options.FromEmail.Trim()));
        message.To.Add(MailboxAddress.Parse(toEmail.Trim()));
        message.Subject = subject;

        var bodyBuilder = new BodyBuilder
        {
            TextBody = plainTextBody,
            HtmlBody = htmlBody
        };
        message.Body = bodyBuilder.ToMessageBody();

        var port = _options.Port > 0 ? _options.Port : 587;
        var socketOptions = !_options.UseSsl
            ? SecureSocketOptions.None
            : port == 465
                ? SecureSocketOptions.SslOnConnect
                : SecureSocketOptions.StartTls;

        using var client = new SmtpClient { Timeout = 15000 };
        await client.ConnectAsync(_options.Host.Trim(), port, socketOptions, ct);

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            await client.AuthenticateAsync(_options.Username.Trim(), _options.Password ?? string.Empty, ct);
        }

        await client.SendAsync(message, ct);
        await client.DisconnectAsync(true, ct);
        logger.LogInformation("Poslan sistemski e-mail na {To} sa predmetom '{Subject}'.", toEmail, subject);
    }
}
