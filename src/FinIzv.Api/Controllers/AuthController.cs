using FinIzv.Api.Mcp;
using FinIzv.Application.Abstractions;
using FinIzv.Domain.Common;
using FinIzv.Domain.Entities;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

public sealed record LoginRequest(string Email, string Password, bool RememberMe);
public sealed record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public sealed record CurrentUserDto(
    Guid Id,
    string Email,
    string FullName,
    bool MustChangePassword,
    bool IsLinkedToProfile,
    IReadOnlyCollection<string> Permissions);

[ApiController]
[Route("api/v1/auth")]
public sealed class AuthController(
    UserManager<AppUser> userManager,
    SignInManager<AppUser> signInManager,
    ICurrentUser currentUser,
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
        var perms = principal.FindAll(Domain.Security.Permissions.ClaimType).Select(c => c.Value).ToList();

        return Ok(new CurrentUserDto(
            user.Id,
            user.Email ?? string.Empty,
            user.FullName,
            user.MustChangePassword,
            user.IsLinkedToProfile,
            perms));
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
            currentUser.Permissions.OrderBy(p => p).ToList()));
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
}
