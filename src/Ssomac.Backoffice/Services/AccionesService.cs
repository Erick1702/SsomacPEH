using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;

namespace Ssomac.Backoffice.Services;

public enum FiltroAccion { Abiertas, Vencidas, Cerradas, Todas }

public record FilaAccion(Guid Id, Guid RegistroId, char Clasificacion, string Activo, string? Lugar,
    string Tecnico, string Descripcion, string? Responsable, DateTime InicioUtc, DateTime LimiteUtc,
    DateTime? CierreUtc, EstadoAccion Estado, string? NotaCierre)
{
    public bool Vencida => Estado is EstadoAccion.Abierta or EstadoAccion.EnProceso && LimiteUtc < DateTime.UtcNow;
}

public class AccionesService(IDbContextFactory<AppDbContext> factory)
{
    // Un registro rechazado no genera seguimiento: el técnico levanta uno nuevo
    public static readonly EstadoRegistro[] ConSeguimiento =
        [EstadoRegistro.Enviado, EstadoRegistro.EnRevision, EstadoRegistro.Observado,
         EstadoRegistro.Corregido, EstadoRegistro.Aprobado];

    public async Task<List<FilaAccion>> ListarAsync(FiltroAccion filtro, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var ahora = DateTime.UtcNow;
        var abiertas = new[] { EstadoAccion.Abierta, EstadoAccion.EnProceso };
        var permitidos = ConSeguimiento;

        var q = from a in db.Acciones.AsNoTracking()
                join r in db.Registros on a.RegistroId equals r.Id
                where permitidos.Contains(r.Estado)
                join u in db.Users on r.TecnicoId equals u.Id
                join act in db.Activos on a.ActivoId equals (Guid?)act.Id into ga
                from act in ga.DefaultIfEmpty()
                select new { a, r.Lugar, Tecnico = u.NombreCompleto, Codigo = act != null ? act.Codigo : null };

        q = filtro switch
        {
            FiltroAccion.Abiertas => q.Where(x => abiertas.Contains(x.a.Estado)),
            FiltroAccion.Vencidas => q.Where(x => abiertas.Contains(x.a.Estado) && x.a.FechaLimiteUtc < ahora),
            FiltroAccion.Cerradas => q.Where(x => x.a.Estado == EstadoAccion.Cerrada),
            _ => q
        };

        q = filtro == FiltroAccion.Cerradas || filtro == FiltroAccion.Todas
            ? q.OrderByDescending(x => x.a.FechaCierreUtc ?? x.a.FechaLimiteUtc)
            : q.OrderBy(x => x.a.FechaLimiteUtc);

        var datos = await q.Take(300).ToListAsync(ct);
        return datos.Select(x => new FilaAccion(x.a.Id, x.a.RegistroId, x.a.Clasificacion,
            x.Codigo ?? "—", x.Lugar, x.Tecnico, x.a.Descripcion, x.a.ResponsableTexto,
            x.a.InicioUtc, x.a.FechaLimiteUtc, x.a.FechaCierreUtc, x.a.Estado, x.a.NotaCierre)).ToList();
    }

    public async Task<(bool Ok, string? Error)> AsignarAsync(Guid id, string? responsable,
        ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await ValidarAsync(user, ct) is { } err) return (false, err);
        responsable = responsable?.Trim();
        if (responsable?.Length > 200) return (false, "El nombre del responsable es demasiado largo.");

        await using var db = await factory.CreateDbContextAsync(ct);
        var n = await db.Acciones
            .Where(a => a.Id == id && a.Estado != EstadoAccion.Cerrada)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.ResponsableTexto,
                string.IsNullOrEmpty(responsable) ? null : responsable), ct);
        return n == 0 ? (false, "La acción ya está cerrada o no existe.") : (true, null);
    }

    public async Task<(bool Ok, string? Error)> IniciarAsync(Guid id, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await ValidarAsync(user, ct) is { } err) return (false, err);
        await using var db = await factory.CreateDbContextAsync(ct);
        var n = await db.Acciones.Where(a => a.Id == id && a.Estado == EstadoAccion.Abierta)
            .ExecuteUpdateAsync(s => s.SetProperty(a => a.Estado, EstadoAccion.EnProceso), ct);
        return n == 0 ? (false, "La acción ya no está abierta. Actualiza la página.") : (true, null);
    }

    public async Task<(bool Ok, string? Error)> CerrarAsync(Guid id, string? nota,
        ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await ValidarAsync(user, ct) is { } err) return (false, err);
        nota = nota?.Trim();
        if (string.IsNullOrEmpty(nota)) return (false, "Indica cómo se resolvió la acción.");
        if (nota.Length > 2000) return (false, "La nota no puede pasar de 2000 caracteres.");

        var uid = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var ahora = DateTime.UtcNow;
        await using var db = await factory.CreateDbContextAsync(ct);
        var n = await db.Acciones
            .Where(a => a.Id == id && a.Estado != EstadoAccion.Cerrada)
            .ExecuteUpdateAsync(s => s
                .SetProperty(a => a.Estado, EstadoAccion.Cerrada)
                .SetProperty(a => a.FechaCierreUtc, ahora)
                .SetProperty(a => a.NotaCierre, nota)
                .SetProperty(a => a.CerradaPorId, uid), ct);
        return n == 0 ? (false, "La acción ya estaba cerrada.") : (true, null);
    }

    // La cookie puede seguir viva después de desactivar al usuario
    private async Task<string?> ValidarAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!(user.IsInRole(Roles.Ssomac) || user.IsInRole(Roles.Admin)))
            return "No tienes permiso para gestionar acciones.";
        var uid = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Users.AnyAsync(u => u.Id == uid && u.Activo, ct) ? null : "Tu usuario está desactivado.";
    }
}