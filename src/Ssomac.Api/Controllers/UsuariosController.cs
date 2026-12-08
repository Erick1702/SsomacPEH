using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Identity;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using Ssomac.Shared.Admin;
using Ssomac.Shared.Formularios;

namespace Ssomac.Api.Controllers;

[ApiController, Authorize(Roles = Roles.Admin)]
[Route("api/admin/usuarios")]
public class UsuariosController(UserManager<AppUser> users, AppDbContext db) : ControllerBase
{
    private Guid YoId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    [HttpGet]
    public async Task<List<UsuarioDto>> Listar(CancellationToken ct)
    {
        var lista = await users.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync(ct);
        var roles = (await db.UserRoles
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, Rol = r.Name! })
                .ToListAsync(ct))
            .ToLookup(x => x.UserId, x => x.Rol);
        return lista.Select(u => Mapear(u, roles[u.Id].ToArray())).ToList();
    }

    [HttpPost]
    public async Task<ActionResult<UsuarioDto>> Crear(CrearUsuarioDto dto)
    {
        if (!Roles.Todos.Contains(dto.Rol)) return BadRequest("Rol no válido.");
        if (string.IsNullOrWhiteSpace(dto.Usuario) || string.IsNullOrWhiteSpace(dto.NombreCompleto))
            return BadRequest("Usuario y nombre son obligatorios.");

        var u = new AppUser
        {
            UserName = dto.Usuario.Trim(),
            NombreCompleto = dto.NombreCompleto.Trim(),
            Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim()
        };
        var r = await users.CreateAsync(u, dto.Password);
        if (!r.Succeeded) return ErrorIdentity(r);

        await users.AddToRoleAsync(u, dto.Rol);
        return Mapear(u, [dto.Rol]);
    }

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<UsuarioDto>> Actualizar(Guid id, ActualizarUsuarioDto dto, CancellationToken ct)
    {
        var u = await users.FindByIdAsync(id.ToString());
        if (u is null) return NotFound();
        if (!Roles.Todos.Contains(dto.Rol)) return BadRequest("Rol no válido.");
        if (id == YoId && (!dto.Activo || dto.Rol != Roles.Admin))
            return BadRequest("No puedes desactivarte ni quitarte el rol de administrador.");

        u.NombreCompleto = dto.NombreCompleto.Trim();
        u.Email = string.IsNullOrWhiteSpace(dto.Email) ? null : dto.Email.Trim();
        u.Activo = dto.Activo;
        var r = await users.UpdateAsync(u);
        if (!r.Succeeded) return ErrorIdentity(r);

        var actuales = await users.GetRolesAsync(u);
        if (!(actuales.Count == 1 && actuales[0] == dto.Rol))
        {
            await users.RemoveFromRolesAsync(u, actuales);
            await users.AddToRoleAsync(u, dto.Rol);
        }

        if (!dto.Activo) await RevocarSesionesAsync(id, ct);
        return Mapear(u, [dto.Rol]);
    }

    [HttpPost("{id:guid}/password")]
    public async Task<IActionResult> CambiarPassword(Guid id, CambiarPasswordDto dto, CancellationToken ct)
    {
        var u = await users.FindByIdAsync(id.ToString());
        if (u is null) return NotFound();

        var token = await users.GeneratePasswordResetTokenAsync(u);
        var r = await users.ResetPasswordAsync(u, token, dto.NuevaPassword);
        if (!r.Succeeded) return ErrorIdentity(r);

        await users.SetLockoutEndDateAsync(u, null);
        await users.ResetAccessFailedCountAsync(u);
        await RevocarSesionesAsync(id, ct);   // todos sus dispositivos deberán iniciar sesión de nuevo
        return NoContent();
    }

    [HttpPost("{id:guid}/desbloquear")]
    public async Task<IActionResult> Desbloquear(Guid id)
    {
        var u = await users.FindByIdAsync(id.ToString());
        if (u is null) return NotFound();
        await users.SetLockoutEndDateAsync(u, null);
        await users.ResetAccessFailedCountAsync(u);
        return NoContent();
    }

    private Task<int> RevocarSesionesAsync(Guid usuarioId, CancellationToken ct)
    {
        var ahora = DateTime.UtcNow;
        return db.RefreshTokens.Where(x => x.UsuarioId == usuarioId && x.RevocadoUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevocadoUtc, ahora), ct);
    }

    private ActionResult ErrorIdentity(IdentityResult r) =>
        UnprocessableEntity(new ErroresRespuesta(
            r.Errors.Select(e => new ErrorValidacion(e.Code, e.Description)).ToList()));

    private static UsuarioDto Mapear(AppUser u, string[] roles) =>
        new(u.Id, u.UserName!, u.NombreCompleto, u.Email, u.Activo, u.LockoutEnd > DateTimeOffset.UtcNow, roles);
}