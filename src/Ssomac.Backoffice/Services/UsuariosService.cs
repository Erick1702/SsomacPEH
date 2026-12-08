using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;

namespace Ssomac.Backoffice.Services;

public record FilaUsuario(Guid Id, string Usuario, string Nombre, string? Email,
    bool Activo, bool Bloqueado, string Rol);

// Cada operación usa su propio scope: el DbContext de un circuito Blazor vive demasiado
// y no admite operaciones simultáneas.
public class UsuariosService(IServiceScopeFactory scopes, IDbContextFactory<AppDbContext> factory)
{
    public async Task<List<FilaUsuario>> ListarAsync(CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var usuarios = await db.Users.AsNoTracking().OrderBy(u => u.UserName).ToListAsync(ct);
        var roles = (await db.UserRoles.AsNoTracking()
                .Join(db.Roles, ur => ur.RoleId, r => r.Id, (ur, r) => new { ur.UserId, Rol = r.Name! })
                .ToListAsync(ct))
            .ToLookup(x => x.UserId, x => x.Rol);

        var ahora = DateTimeOffset.UtcNow;
        return usuarios.Select(u => new FilaUsuario(u.Id, u.UserName!, u.NombreCompleto, u.Email,
            u.Activo, u.LockoutEnd > ahora, roles[u.Id].FirstOrDefault() ?? "—")).ToList();
    }

    public async Task<(bool Ok, string? Error)> CrearAsync(string? usuario, string? nombre, string? email,
        string? password, string rol, ClaimsPrincipal actor, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await ValidarAdminAsync(actor, um) is { } err) return (false, err);

        usuario = usuario?.Trim() ?? "";
        nombre = nombre?.Trim() ?? "";
        if (usuario.Length == 0 || nombre.Length == 0) return (false, "Usuario y nombre son obligatorios.");
        if (!Roles.Todos.Contains(rol)) return (false, "Rol no válido.");
        if (string.IsNullOrEmpty(password)) return (false, "Indica una contraseña inicial.");

        var u = new AppUser
        {
            UserName = usuario,
            NombreCompleto = nombre,
            Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim()
        };
        var r = await um.CreateAsync(u, password);
        if (!r.Succeeded) return (false, Mensaje(r));

        var rr = await um.AddToRoleAsync(u, rol);
        if (!rr.Succeeded)
        {
            await um.DeleteAsync(u);   // no dejar un usuario sin rol
            return (false, Mensaje(rr));
        }
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> ActualizarAsync(Guid id, string? nombre, string? email,
        bool activo, string rol, ClaimsPrincipal actor, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await ValidarAdminAsync(actor, um) is { } err) return (false, err);

        nombre = nombre?.Trim() ?? "";
        if (nombre.Length == 0) return (false, "El nombre es obligatorio.");
        if (!Roles.Todos.Contains(rol)) return (false, "Rol no válido.");

        var t = await um.FindByIdAsync(id.ToString());
        if (t is null) return (false, "El usuario no existe.");

        // El actor es administrador activo: mientras no se toque a sí mismo, siempre queda uno
        if (id == ActorId(actor) && (!activo || rol != Roles.Admin))
            return (false, "No puedes desactivarte ni quitarte el rol de administrador.");

        var cambiaSeguridad = t.Activo != activo;
        t.NombreCompleto = nombre;
        t.Email = string.IsNullOrWhiteSpace(email) ? null : email.Trim();
        t.Activo = activo;
        var r = await um.UpdateAsync(t);
        if (!r.Succeeded) return (false, Mensaje(r));

        var actuales = await um.GetRolesAsync(t);
        if (!(actuales.Count == 1 && actuales[0] == rol))
        {
            await um.RemoveFromRolesAsync(t, actuales);
            var ar = await um.AddToRoleAsync(t, rol);
            if (!ar.Succeeded) return (false, Mensaje(ar));
            cambiaSeguridad = true;
        }

        if (cambiaSeguridad) await um.UpdateSecurityStampAsync(t);   // la cookie del backoffice se renueva o cae
        if (!activo) await RevocarSesionesAsync(id, ct);
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> CambiarPasswordAsync(Guid id, string? nueva,
        ClaimsPrincipal actor, CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await ValidarAdminAsync(actor, um) is { } err) return (false, err);
        if (string.IsNullOrEmpty(nueva)) return (false, "Indica la nueva contraseña.");

        var t = await um.FindByIdAsync(id.ToString());
        if (t is null) return (false, "El usuario no existe.");

        var token = await um.GeneratePasswordResetTokenAsync(t);
        var r = await um.ResetPasswordAsync(t, token, nueva);   // también renueva el security stamp
        if (!r.Succeeded) return (false, Mensaje(r));

        await um.SetLockoutEndDateAsync(t, null);
        await um.ResetAccessFailedCountAsync(t);
        await RevocarSesionesAsync(id, ct);   // todos sus celulares deberán iniciar sesión de nuevo
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> DesbloquearAsync(Guid id, ClaimsPrincipal actor,
        CancellationToken ct = default)
    {
        using var scope = scopes.CreateScope();
        var um = scope.ServiceProvider.GetRequiredService<UserManager<AppUser>>();
        if (await ValidarAdminAsync(actor, um) is { } err) return (false, err);

        var t = await um.FindByIdAsync(id.ToString());
        if (t is null) return (false, "El usuario no existe.");
        await um.SetLockoutEndDateAsync(t, null);
        await um.ResetAccessFailedCountAsync(t);
        return (true, null);
    }

    public static string GenerarPassword()
    {
        const string may = "ABCDEFGHJKLMNPQRSTUVWXYZ", min = "abcdefghijkmnpqrstuvwxyz",
                     num = "23456789", sim = "#$%&*?", todos = may + min + num;
        static char Elegir(string s) => s[RandomNumberGenerator.GetInt32(s.Length)];

        var c = new List<char> { Elegir(may), Elegir(min), Elegir(num), Elegir(sim) };
        for (var i = 0; i < 8; i++) c.Add(Elegir(todos));
        return new string(c.OrderBy(_ => RandomNumberGenerator.GetInt32(int.MaxValue)).ToArray());
    }

    private static Guid ActorId(ClaimsPrincipal u) => Guid.Parse(u.FindFirstValue(ClaimTypes.NameIdentifier)!);

    // La cookie puede conservar un rol o una activación que ya cambiaron: se verifica en la base
    private static async Task<string?> ValidarAdminAsync(ClaimsPrincipal user, UserManager<AppUser> um)
    {
        var actor = await um.FindByIdAsync(ActorId(user).ToString());
        if (actor is null || !actor.Activo) return "Tu usuario está desactivado.";
        return await um.IsInRoleAsync(actor, Roles.Admin) ? null : "Solo un administrador puede gestionar usuarios.";
    }

    private async Task RevocarSesionesAsync(Guid usuarioId, CancellationToken ct)
    {
        var ahora = DateTime.UtcNow;
        await using var db = await factory.CreateDbContextAsync(ct);
        await db.RefreshTokens.Where(x => x.UsuarioId == usuarioId && x.RevocadoUtc == null)
            .ExecuteUpdateAsync(s => s.SetProperty(x => x.RevocadoUtc, ahora), ct);
    }

    private static string Mensaje(IdentityResult r) => string.Join(" ", r.Errors.Select(e => e.Code switch
    {
        "DuplicateUserName" => "Ya existe un usuario con ese nombre.",
        "InvalidUserName" => "El usuario solo admite letras, números y los símbolos . - _ @ +",
        "InvalidEmail" => "El correo no es válido.",
        "PasswordTooShort" => "La contraseña debe tener al menos 8 caracteres.",
        "PasswordRequiresDigit" => "La contraseña necesita al menos un número.",
        "PasswordRequiresLower" => "La contraseña necesita al menos una minúscula.",
        "PasswordRequiresUpper" => "La contraseña necesita al menos una mayúscula.",
        "PasswordRequiresNonAlphanumeric" => "La contraseña necesita al menos un símbolo.",
        _ => e.Description
    }));
}