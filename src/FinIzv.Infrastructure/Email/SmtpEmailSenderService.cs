using System.Net;
using System.Net.Mail;
using System.Net.Mime;
using System.Text;
using FinIzv.Application.Abstractions;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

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
/// SMTP klijent za slanje sistemskih poruka (reset zaboravljene lozinke).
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

        using var message = new MailMessage
        {
            From = new MailAddress(_options.FromEmail.Trim(), string.IsNullOrWhiteSpace(_options.FromName) ? "FinIzv" : _options.FromName.Trim(), Encoding.UTF8),
            Subject = subject,
            SubjectEncoding = Encoding.UTF8,
            BodyEncoding = Encoding.UTF8,
            IsBodyHtml = false,
            Body = plainTextBody
        };
        message.To.Add(new MailAddress(toEmail.Trim()));
        message.AlternateViews.Add(AlternateView.CreateAlternateViewFromString(htmlBody, Encoding.UTF8, MediaTypeNames.Text.Html));

        using var client = new SmtpClient(_options.Host.Trim(), _options.Port > 0 ? _options.Port : 587)
        {
            EnableSsl = _options.UseSsl,
            DeliveryMethod = SmtpDeliveryMethod.Network,
            Timeout = 15000
        };

        if (!string.IsNullOrWhiteSpace(_options.Username))
        {
            client.UseDefaultCredentials = false;
            client.Credentials = new NetworkCredential(_options.Username.Trim(), _options.Password ?? string.Empty);
        }

        await client.SendMailAsync(message, ct);
        logger.LogInformation("Poslan sistemski e-mail na {To} sa predmetom '{Subject}'.", toEmail, subject);
    }
}
