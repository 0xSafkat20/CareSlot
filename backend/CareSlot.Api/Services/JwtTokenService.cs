using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;
using CareSlot.Api.Domain;
using Microsoft.IdentityModel.Tokens;

namespace CareSlot.Api.Services;

public sealed class JwtTokenService(IConfiguration config)
{
    public (string Token, DateTimeOffset ExpiresAt) CreateToken(AppUser user)
    {
        var key = config["Jwt:Key"] ?? throw new InvalidOperationException("Jwt:Key is not configured.");
        var expires = DateTimeOffset.UtcNow.AddHours(8);
        var claims = new List<Claim>
        {
            new Claim(JwtRegisteredClaimNames.Sub, user.Id.ToString()),
            new Claim(ClaimTypes.Email, user.Email),
            new Claim(ClaimTypes.Name, user.DisplayName),
            new Claim(ClaimTypes.Role, user.Role.ToString()),
        };
        // Lets the API enforce "doctor sees/writes only own appointments".
        if (user.DoctorId is { } doctorId)
            claims.Add(new Claim("doctor_id", doctorId.ToString()));
        var credentials = new SigningCredentials(
            new SymmetricSecurityKey(Encoding.UTF8.GetBytes(key)), SecurityAlgorithms.HmacSha256);
        var token = new JwtSecurityToken(
            issuer: config["Jwt:Issuer"] ?? "CareSlot",
            audience: config["Jwt:Audience"] ?? "CareSlot",
            claims: claims, expires: expires.UtcDateTime, signingCredentials: credentials);
        return (new JwtSecurityTokenHandler().WriteToken(token), expires);
    }
}
