using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ssomac.Api.Services;
using Ssomac.Domain.Entidades;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared.Auth;

namespace Ssomac.Api.Controllers;

[ApiController]
[Route("api/auth")]
public class AuthController(UserManager<AppUser> users, TokenService tokens,
    AppDbContext db, IConfiguration cfg) : ControllerBase
{
    private static readonly TimeSpan Gracia = TimeSpan.FromMinutes(2);
    private TimeSpan VidaRefresh => TimeSpan.FromDays(cfg.GetValue("Jwt:RefreshDays", 14));

    [HttpPost("login")]
    public async Task<ActionResult<LoginResponse>> Login(LoginRequest req, CancellationToken ct)
    {
        var user = await users.FindByNameAsync(req.Usuario);
        if (user is null || !user.Activo) return Unauthorized();
        if (await users.IsLockedOutAsync(user)) return Bloqueada();

        if (!await users.CheckPasswordAsync(user, req.Password))
        {
            await users.AccessFailedAsync(user);   // cuenta el intento; al 5.º bloquea
            return await users.IsLockedOutAsync(user) ? Bloqueada() : Unauthorized();
        }

        await users.ResetAccessFailedCountAsync(user);

        // Limpieza de tokens vencidos hace más de 7 días
        var limite = DateTime.UtcNow.AddDays(-7);
        await db.RefreshTokens.Where(x => x.UsuarioId == user.Id && x.ExpiraUtc < limite).ExecuteDeleteAsync(ct);

        return await Emitir(user, Guid.CreateVersion7(), ct);
    }

    [HttpPost("refresh")]
    public async Task<ActionResult<LoginResponse>> Refresh(RefreshRequest req, CancellationToken ct)
    {
        if (string.IsNullOrWhiteSpace(req.RefreshToken)) return Unauthorized();

        var hash = RefreshTokens.Hash(req.RefreshToken);
        var rt = await db.RefreshTokens.FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        var ahora = DateTime.UtcNow;

        if (rt is null || rt.RevocadoUtc is not null || rt.ExpiraUtc <= ahora) return Unauthorized();

        if (rt.ReemplazadoUtc is not null && ahora - rt.ReemplazadoUtc > Gracia)
        {
            // Un token ya rotado se usa fuera de la gracia: posible robo, se cierra toda la sesión
            await RevocarFamiliaAsync(rt.FamiliaId, ahora, ct);
            return Unauthorized();
        }

        var user = await users.FindByIdAsync(rt.UsuarioId.ToString());
        if (user is null || !user.Activo || await users.IsLockedOutAsync(user))
        {
            await RevocarFamiliaAsync(rt.FamiliaId, ahora, ct);
            return Unauthorized();
        }

        rt.ReemplazadoUtc ??= ahora;
        return await Emitir(user, rt.FamiliaId, ct);   // lee los roles actuales: un cambio de rol se aplica aquí
    }

    // El refresh token es la credencial: no requiere JWT (puede estar vencido)
    [HttpPost("logout")]
    public async Task<IActionResult> Logout(RefreshRequest req, CancellationToken ct)
    {
        var hash = RefreshTokens.Hash(req.RefreshToken ?? "");
        var rt = await db.RefreshTokens.AsNoTracking().FirstOrDefaultAsync(x => x.TokenHash == hash, ct);
        if (rt is not null) await RevocarFamiliaAsync(rt.FamiliaId, DateTime.UtcNow, ct);
        return NoContent();
    }

    [Authorize]
    [HttpGet("me")]
    public IActionResult Me() => Ok(new { User.Identity!.Name });

    private async Task<LoginResponse> Emitir(AppUser user, Guid familia, CancellationToken ct)
    {
        var roles = await users.GetRolesAsync(user);
        var (jwt, expira) = tokens.Crear(user, roles);
        var (raw, hash) = RefreshTokens.Generar();
        var refreshExpira = DateTime.UtcNow.Add(VidaRefresh);

        db.RefreshTokens.Add(new RefreshToken
        {
            UsuarioId = user.Id,
            FamiliaId = familia,
            TokenHash = hash,
            ExpiraUtc = refreshExpira
        });
        await db.SaveChangesAsync(ct);

        return new LoginResponse(jwt, expira, raw, refreshExpira, user.Id, user.NombreCompleto, roles.ToArray());
    }

    private Task<int> RevocarFamiliaAsync(Guid familia, DateTime ahora, CancellationToken ct) =>
        db.RefreshTokens.Where(x => x.FamiliaId == familia && x.RevocadoUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevocadoUtc, ahora), ct);

    private ObjectResult Bloqueada() =>
        Problem(statusCode: 423, title: "Cuenta bloqueada temporalmente por intentos fallidos.");
}