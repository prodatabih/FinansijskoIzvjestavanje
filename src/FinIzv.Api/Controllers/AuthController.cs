using System.Text;
using FinIzv.Api.Mcp;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using FinIzv.Infrastructure.Persistence;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.EntityFrameworkCore;

namespace FinIzv.Api.Controllers;

public sealed record LoginRequest(string Email, string Password, bool RememberMe);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record RegisterRequest(
    string FullName,
    string Email,
    string Password,
    string TenantName,
    string TaxIdJib,
    Jurisdiction Jurisdiction = Jurisdiction.FBiH,
    string Currency = "BAM");

public sealed record ForgotPasswordRequest(string Email);
public sealed record ForgotPasswordResponse(bool Sent, bool SmtpConfigured, string Message);
public sealed record ResetPasswordRequest(string Email, string Token, string NewPassword);

public sealed record CurrentUserDto(
    Guid Id,
    string Email,
    string FullName,
    bool MustChangePassword,
    bool IsLinkedToProfile,
    IReadOnlyCollection<string> Permissions,
    int MaxTenantsAllowed = 1);

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    IAppDbContext db,
    ICurrentUser currentUser,
    IEmailSenderService emailSender,
    IAuditService audit) : ControllerBase
{
    [HttpPost("login")]
    [AllowAnonymous]
    [NoMcp("Prijava korisnika lozinkom ne smije biti dostupna kroz chat.")]
    public async Task<ActionResult<CurrentUserDto>> Login([FromBody] LoginRequest request, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(request.Email) || string.IsNullOrWhiteSpace(request.Password))
            throw DomainException.Validation("INVALID_CREDENTIALS", "Neispravan e-mail ili lozinka.");

        var user = await userManager.FindByEmailAsync(request.Email.Trim());
        if (user is null || !user.IsActive)
        {
            // Ista poruka za nepostojeći nalog i pogrešnu lozinku (SKILL.md 2.8)
            throw DomainException.Validation("INVALID_CREDENTIALS", "Neispravan e-mail ili lozinka.");
        }

        var result = await signInManager.PasswordSignInAsync(
            user,
            request.Password,
            isPersistent: request.RememberMe,
            lockoutOnFailure: true);

        if (result.IsLockedOut)
        {
            var lockoutEnd = await userManager.GetLockoutEndDateAsync(user);
            var mins = lockoutEnd.HasValue
                ? Math.Max(1, (int)Math.Ceiling((lockoutEnd.Value - DateTimeOffset.UtcNow).TotalMinutes))
                : 15;
            throw DomainException.Forbidden("ACCOUNT_LOCKED",
                $"Nalog je privremeno zaključan zbog više neuspješnih pokušaja. Pokušajte ponovo za {mins} minuta.");
        }

        if (!result.Succeeded)
            throw DomainException.Validation("INVALID_CREDENTIALS", "Neispravan e-mail ili lozinka.");

        var principal = await signInManager.CreateUserPrincipalAsync(user);
        var perms = principal.FindAll(Domain.Security.Permissions.ClaimType).Select(c => c.Value).OrderBy(p => p).ToList();

        return Ok(new CurrentUserDto(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            user.MustChangePassword,
            user.IsLinkedToProfile,
            perms,
            user.MaxTenantsAllowed));
    }

    [HttpPost("register")]
    [AllowAnonymous]
    [NoMcp("Samoregistracija korisnika i kreiranje prve firme vrši se isključivo kroz web formu prijave.")]
    public async Task<ActionResult<CurrentUserDto>> Register([FromBody] RegisterRequest request, CancellationToken ct)
    {
        var fullName = request.FullName?.Trim() ?? string.Empty;
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        var tenantName = request.TenantName?.Trim() ?? string.Empty;
        var jib = request.TaxIdJib?.Trim() ?? string.Empty;
        var currency = string.IsNullOrWhiteSpace(request.Currency) ? "BAM" : request.Currency.Trim().ToUpperInvariant();

        if (fullName.Length < 2 || fullName.Length > 150)
            throw DomainException.Validation("REGISTER_NAME_INVALID", "Unesite ime i prezime (najmanje 2 znaka).");
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@') || !email.Contains('.'))
            throw DomainException.Validation("REGISTER_EMAIL_INVALID", "Unesite ispravnu e-mail adresu.");
        if (string.IsNullOrWhiteSpace(request.Password) || request.Password.Length < 8)
            throw DomainException.Validation("PASSWORD_TOO_SHORT", "Lozinka mora imati najmanje 8 znakova (veliko slovo, malo slovo i broj).");
        if (tenantName.Length < 2 || tenantName.Length > 200)
            throw DomainException.Validation("TENANT_NAME_INVALID", "Unesite naziv firme (2–200 znakova).");
        if (jib.Length is < 8 or > 16 || !jib.All(char.IsDigit))
            throw DomainException.Validation("TENANT_JIB_INVALID", "JIB firme je obavezan i mora sadržavati između 8 i 16 cifara.");
        if (currency.Length != 3)
            throw DomainException.Validation("TENANT_CURRENCY_INVALID", "Valuta mora biti troslovna ISO oznaka (npr. BAM).");

        if (await userManager.FindByEmailAsync(email) is not null)
            throw DomainException.Conflict("USER_EMAIL_EXISTS", "Nalog sa ovom e-mail adresom već postoji. Prijavite se ili koristite opciju zaboravljene lozinke.");

        if (await db.Tenants.AsNoTracking().AnyAsync(t => t.TaxIdJib == jib, ct))
            throw DomainException.Conflict("TENANT_JIB_EXISTS", "Firma sa ovim JIB-om već postoji u sistemu.");

        var user = new AppUser
        {
            UserName = email,
            Email = email,
            EmailConfirmed = true,
            FullName = fullName,
            IsActive = true,
            MustChangePassword = false,
            IsLinkedToProfile = true,
            MaxTenantsAllowed = 1,
            CreatedAt = DateTimeOffset.UtcNow
        };

        var createResult = await userManager.CreateAsync(user, request.Password);
        if (!createResult.Succeeded)
        {
            var errMsg = createResult.Errors.Any(e => e.Code.Contains("Password", StringComparison.OrdinalIgnoreCase))
                ? "Lozinka mora imati najmanje 8 znakova, uključujući veliko slovo, malo slovo i broj."
                : string.Join(" ", createResult.Errors.Select(e => e.Description));
            throw DomainException.Validation("REGISTER_FAILED", errMsg);
        }

        await userManager.AddToRoleAsync(user, DbSeeder.SelfServiceRoleName);

        var code = await GenerateUniqueTenantCodeAsync(tenantName, ct);
        var tenant = new Tenant
        {
            Code = code,
            Name = tenantName,
            TaxIdJib = jib,
            Jurisdiction = request.Jurisdiction,
            SizeCategory = EntitySizeCategory.Small,
            IsVatPayer = true,
            Currency = currency,
            IsVip = false,
            IsActive = true,
            CreatedAt = DateTimeOffset.UtcNow
        };

        db.Tenants.Add(tenant);
        db.UserTenantAccesses.Add(new UserTenantAccess
        {
            UserId = user.Id,
            TenantId = tenant.Id,
            AccessLevel = TenantAccessLevel.Full,
            AssignedAt = DateTimeOffset.UtcNow
        });
        await db.SaveChangesAsync(ct);

        await audit.LogAsync("AppUser", user.Id.ToString(), "SelfRegistered", tenant.Id,
            changes: new { user.Email, user.FullName, tenant.Code, tenant.Name, tenant.Jurisdiction, user.MaxTenantsAllowed }, ct: ct);

        await signInManager.SignInAsync(user, isPersistent: false);

        var principal = await signInManager.CreateUserPrincipalAsync(user);
        var perms = principal.FindAll(Domain.Security.Permissions.ClaimType).Select(c => c.Value).OrderBy(p => p).ToList();

        return Created(string.Empty, new CurrentUserDto(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            user.MustChangePassword,
            user.IsLinkedToProfile,
            perms,
            user.MaxTenantsAllowed));
    }

    [HttpPost("forgot-password")]
    [AllowAnonymous]
    [NoMcp("Reset zaboravljene lozinke vrši se isključivo putem e-maila i web forme prijave.")]
    public async Task<ActionResult<ForgotPasswordResponse>> ForgotPassword([FromBody] ForgotPasswordRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || !email.Contains('@'))
            throw DomainException.Validation("INVALID_EMAIL", "Unesite ispravnu e-mail adresu.");

        if (!emailSender.IsConfigured)
        {
            return Ok(new ForgotPasswordResponse(
                Sent: false,
                SmtpConfigured: false,
                Message: "Mail server (SMTP) još nije podešen na serveru. Obratite se administratoru za poništavanje lozinke."));
        }

        var user = await userManager.FindByEmailAsync(email);
        if (user is not null && user.IsActive)
        {
            var token = await userManager.GeneratePasswordResetTokenAsync(user);
            var encodedToken = WebEncoders.Base64UrlEncode(Encoding.UTF8.GetBytes(token));
            var resetUrl = $"{emailSender.PublicBaseUrl}/#/prijava?resetToken={Uri.EscapeDataString(encodedToken)}&email={Uri.EscapeDataString(email)}";

            var subject = "Poništavanje lozinke — Finansijsko izvještavanje";
            var plainText = $"""
                Poštovani {user.FullName},

                Primili smo zahtjev za poništavanje lozinke za vaš nalog ({email}).
                Otvorite sljedeći link da postavite novu lozinku:

                {resetUrl}

                Ako niste zatražili promjenu lozinke, slobodno ignorišite ovu poruku.
                """;
            var html = $"""
                <div style="font-family:sans-serif;max-width:520px;line-height:1.5;color:#1d292b">
                  <h2 style="color:#0f766e">Poništavanje lozinke</h2>
                  <p>Poštovani <strong>{System.Net.WebUtility.HtmlEncode(user.FullName)}</strong>,</p>
                  <p>Primili smo zahtjev za poništavanje lozinke za vaš nalog u aplikaciji <strong>Finansijsko izvještavanje</strong>.</p>
                  <p style="margin:24px 0">
                    <a href="{resetUrl}" style="background:#0f766e;color:#ffffff;padding:10px 18px;border-radius:6px;text-decoration:none;font-weight:600">
                      Postavi novu lozinku
                    </a>
                  </p>
                  <p style="font-size:12px;color:#64748b">Ako dugme ne radi, kopirajte ovaj link u pregledač:<br/>{resetUrl}</p>
                  <p style="font-size:12px;color:#64748b">Ako niste zatražili promjenu lozinke, slobodno ignorišite ovu poruku.</p>
                </div>
                """;

            await emailSender.SendAsync(email, subject, html, plainText, ct);
            await audit.LogAsync("AppUser", user.Id.ToString(), "PasswordResetRequested", ct: ct);
        }

        // Uvijek vraćamo istu neutralnu poruku da se ne otkriva koji nalozi postoje u bazi
        return Ok(new ForgotPasswordResponse(
            Sent: true,
            SmtpConfigured: true,
            Message: "Ako nalog sa ovom e-mail adresom postoji, poslali smo uputstvo i link za poništavanje lozinke. Provjerite pristiglu poštu (i Spam folder)."));
    }

    [HttpPost("reset-password")]
    [AllowAnonymous]
    [NoMcp("Postavljanje nove lozinke tokenom vrši se isključivo kroz web formu prijave.")]
    public async Task<IActionResult> ResetPassword([FromBody] ResetPasswordRequest request, CancellationToken ct)
    {
        var email = request.Email?.Trim().ToLowerInvariant() ?? string.Empty;
        if (string.IsNullOrWhiteSpace(email) || string.IsNullOrWhiteSpace(request.Token))
            throw DomainException.Validation("INVALID_RESET_TOKEN", "Link za poništavanje lozinke nije ispravan ili je istekao.");

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            throw DomainException.Validation("PASSWORD_TOO_SHORT", "Nova lozinka mora imati najmanje 8 znakova (veliko slovo, malo slovo i broj).");

        var user = await userManager.FindByEmailAsync(email);
        if (user is null || !user.IsActive)
            throw DomainException.Validation("INVALID_RESET_TOKEN", "Link za poništavanje lozinke nije ispravan ili je istekao.");

        string rawToken;
        try
        {
            rawToken = Encoding.UTF8.GetString(WebEncoders.Base64UrlDecode(request.Token.Trim()));
        }
        catch
        {
            throw DomainException.Validation("INVALID_RESET_TOKEN", "Link za poništavanje lozinke nije ispravan ili je istekao.");
        }

        var result = await userManager.ResetPasswordAsync(user, rawToken, request.NewPassword);
        if (!result.Succeeded)
        {
            var msg = result.Errors.Any(e => e.Code.Contains("Token", StringComparison.OrdinalIgnoreCase))
                ? "Link za poništavanje lozinke je istekao ili je već iskorišten. Zatražite novi."
                : "Nova lozinka mora imati najmanje 8 znakova, uključujući veliko slovo, malo slovo i broj.";
            throw DomainException.Validation("PASSWORD_RESET_FAILED", msg);
        }

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await userManager.UpdateAsync(user);
        }

        await audit.LogAsync("AppUser", user.Id.ToString(), "PasswordResetCompleted", ct: ct);
        return NoContent();
    }

    [HttpPost("logout")]
    [Authorize]
    [NoMcp("Odjava iz web sesije odnosi se isključivo na pregledač.")]
    public async Task<IActionResult> Logout()
    {
        await signInManager.SignOutAsync();
        return NoContent();
    }

    [HttpGet("me")]
    [Authorize]
    [NoMcp("Identitet i prava u chatu dostupni su kroz namjenski alat ko_sam_ja.")]
    public async Task<ActionResult<CurrentUserDto>> Me()
    {
        var userId = currentUser.UserId ?? throw DomainException.Forbidden();
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw DomainException.NotFound("USER_NOT_FOUND", "Korisnik nije pronađen.");

        return Ok(new CurrentUserDto(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            user.MustChangePassword,
            user.IsLinkedToProfile,
            currentUser.Permissions.OrderBy(p => p).ToList(),
            user.MaxTenantsAllowed));
    }

    [HttpPost("change-password")]
    [Authorize]
    [NoMcp("Promjenu lozinke korisnik mora uraditi direktno u aplikaciji.")]
    public async Task<IActionResult> ChangePassword([FromBody] ChangePasswordRequest request, CancellationToken ct)
    {
        var userId = currentUser.UserId ?? throw DomainException.Forbidden();
        var user = await userManager.FindByIdAsync(userId.ToString())
            ?? throw DomainException.NotFound("USER_NOT_FOUND", "Korisnik nije pronađen.");

        if (string.IsNullOrWhiteSpace(request.NewPassword) || request.NewPassword.Length < 8)
            throw DomainException.Validation("PASSWORD_TOO_SHORT", "Nova lozinka mora imati najmanje 8 znakova.");

        var res = await userManager.ChangePasswordAsync(user, request.CurrentPassword, request.NewPassword);
        if (!res.Succeeded)
        {
            var err = res.Errors.FirstOrDefault()?.Code == "PasswordMismatch"
                ? "Trenutna lozinka nije tačna."
                : "Nova lozinka ne ispunjava sigurnosne zahtjeve (najmanje 8 znakova, veliko i malo slovo, broj).";
            throw DomainException.Validation("PASSWORD_CHANGE_FAILED", err);
        }

        if (user.MustChangePassword)
        {
            user.MustChangePassword = false;
            await userManager.UpdateAsync(user);
        }

        await signInManager.RefreshSignInAsync(user);
        await audit.LogAsync("User", user.Id.ToString(), "PasswordChanged", ct: ct);

        return NoContent();
    }

    private async Task<string> GenerateUniqueTenantCodeAsync(string tenantName, CancellationToken ct)
    {
        var clean = new string(tenantName
            .ToUpperInvariant()
            .Replace("Č", "C").Replace("Ć", "C").Replace("Š", "S").Replace("Ž", "Z").Replace("Đ", "D")
            .Where(char.IsLetterOrDigit)
            .Take(8)
            .ToArray());

        if (clean.Length < 2) clean = "FIRMA";

        var candidate = clean;
        var suffix = 1;
        while (await db.Tenants.AsNoTracking().AnyAsync(t => t.Code == candidate, ct))
        {
            suffix++;
            candidate = $"{clean[..Math.Min(clean.Length, 6)]}{suffix}";
        }
        return candidate;
    }
}
