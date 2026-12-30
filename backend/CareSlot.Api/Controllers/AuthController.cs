using CareSlot.Api.Data;
using CareSlot.Api.Services;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;

namespace CareSlot.Api.Controllers;

public sealed record LoginRequest(string Email, string Password);
public sealed record LoginResponse(string Token, DateTimeOffset ExpiresAt, string Email, string DisplayName, string Role);

[ApiController]
[Route("api/[controller]")]
public sealed class AuthController(CareSlotDbContext db, JwtTokenService tokens) : ControllerBase
{
    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest request, CancellationToken ct)
    {
        var email = request.Email.Trim().ToLowerInvariant();
        var user = await db.Users.FirstOrDefaultAsync(u => u.Email == email, ct);
        if (user is null || !PasswordHasher.Verify(request.Password, user.PasswordHash))
            return Unauthorized(new { error = "Invalid email or password." });
        var (token, expires) = tokens.CreateToken(user);
        return Ok(new LoginResponse(token, expires, user.Email, user.DisplayName, user.Role.ToString()));
    }
}
