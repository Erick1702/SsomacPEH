using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;
using Ssomac.Infrastructure.Persistence;
using System.Security.Claims;
using System.Text;

namespace Ssomac.Api.Services;

public class TokenService(IConfiguration cfg)
{
    public (string Token, DateTime ExpiraUtc) Crear(AppUser user, IEnumerable<string> roles)
    {
        var expira = DateTime.UtcNow.AddMinutes(cfg.GetValue("Jwt:ExpireMinutes", 480));
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(cfg["Jwt:Key"]!));

        var claims = new List<Claim>
        {
            new(ClaimTypes.NameIdentifier, user.Id.ToString()),
            new(ClaimTypes.Name, user.UserName!),
            new("nombre", user.NombreCompleto)
        };
        claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));

        var descriptor = new SecurityTokenDescriptor
        {
            Subject = new ClaimsIdentity(claims),
            Expires = expira,
            Issuer = cfg["Jwt:Issuer"],
            Audience = cfg["Jwt:Audience"],
            SigningCredentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256)
        };

        return (new JsonWebTokenHandler().CreateToken(descriptor), expira);
    }
}