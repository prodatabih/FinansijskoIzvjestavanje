namespace FinIzv.Application.Abstractions;

/// <summary>
/// Slanje transakcionih e-mail poruka (npr. reset zaboravljene lozinke).
/// </summary>
public interface IEmailSenderService
{
    bool IsConfigured { get; }
    string PublicBaseUrl { get; }
    Task SendAsync(string toEmail, string subject, string htmlBody, string plainTextBody, CancellationToken ct = default);
}
