using FinIzv.Api.Mcp;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace FinIzv.Api.Controllers;

[ApiController]
[Route("api/v1/health")]
public sealed class HealthController : ControllerBase
{
    [HttpGet]
    [HttpGet("/health")]
    [AllowAnonymous]
    [NoMcp("Tehnički endpoint za provjeru zdravlja aplikacije.")]
    public IActionResult Get() => Ok(new { status = "ok", version = "0.1.0" });
}
