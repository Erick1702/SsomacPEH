using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Ssomac.Domain.Entidades;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;

namespace Ssomac.Backoffice.Services;

public enum GrupoEstado { PorRevisar, Observados, Aprobados, Rechazados, Todos }

public record FiltroBandeja(GrupoEstado Grupo, DateOnly? Desde, DateOnly? Hasta, string? Texto);

public record FilaBandeja(Guid Id, string Formato, string Tecnico, string? Lugar, DateOnly FechaInspeccion,
    EstadoRegistro Estado, DateTime RecibidoUtc, int Revision, int Activos, int ConAnomalias, char? Peor);

public record PaginaBandeja(List<FilaBandeja> Filas, int Total);

public record RevisionVista(int Numero, DecisionRevision Decision, string? Comentario, string Revisor, DateTime FechaUtc);

public record AccionVista(char Clasificacion, string Activo, string Descripcion,
    DateTime LimiteUtc, DateTime? CierreUtc, EstadoAccion Estado);

public class DetalleRegistro
{
    public Guid Id { get; init; }
    public EstadoRegistro Estado { get; init; }
    public int Revision { get; init; }
    public string Formato { get; init; } = "";
    public string Codigo { get; init; } = "";
    public int VersionPlantilla { get; init; }
    public string Tecnico { get; init; } = "";
    public string? Lugar { get; init; }
    public DateOnly FechaInspeccion { get; init; }
    public DateTime FechaDispositivoUtc { get; init; }
    public DateTime FechaServidorUtc { get; init; }
    public JsonNode Plantilla { get; init; } = default!;
    public JsonObject Respuestas { get; init; } = default!;
    public Dictionary<Guid, string> Activos { get; init; } = [];
    public HashSet<Guid> Adjuntos { get; init; } = [];
    public List<RevisionVista> Historial { get; init; } = [];
    public List<AccionVista> Acciones { get; init; } = [];
}

public class RevisionService(IDbContextFactory<AppDbContext> factory)
{
    public static readonly EstadoRegistro[] Revisables =
        [EstadoRegistro.Enviado, EstadoRegistro.Corregido, EstadoRegistro.EnRevision];

    // Borrador no llega nunca al servidor e Incompleto (faltan archivos) no se ofrece a SSOMAC
    private static EstadoRegistro[] EstadosDe(GrupoEstado g) => g switch
    {
        GrupoEstado.PorRevisar => Revisables,
        GrupoEstado.Observados => [EstadoRegistro.Observado],
        GrupoEstado.Aprobados => [EstadoRegistro.Aprobado],
        GrupoEstado.Rechazados => [EstadoRegistro.Rechazado],
        _ => [EstadoRegistro.Enviado, EstadoRegistro.EnRevision, EstadoRegistro.Observado,
              EstadoRegistro.Corregido, EstadoRegistro.Aprobado, EstadoRegistro.Rechazado]
    };

    private static string Patron(string t) =>
        "%" + t.Trim().Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_") + "%";

    public async Task<PaginaBandeja> ListarAsync(FiltroBandeja f, int pagina, int tam, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var estados = EstadosDe(f.Grupo);

        var q = from r in db.Registros.AsNoTracking()
                where estados.Contains(r.Estado)
                join u in db.Users on r.TecnicoId equals u.Id
                join v in db.VersionesPlantilla on r.VersionPlantillaId equals v.Id
                select new
                {
                    r.Id,
                    r.Lugar,
                    r.FechaInspeccion,
                    r.Estado,
                    r.FechaServidorUtc,
                    r.Revision,
                    Tecnico = u.NombreCompleto,
                    Formato = v.Plantilla.Nombre
                };

        if (f.Desde is { } d) q = q.Where(x => x.FechaInspeccion >= d);
        if (f.Hasta is { } h) q = q.Where(x => x.FechaInspeccion <= h);
        if (!string.IsNullOrWhiteSpace(f.Texto))
        {
            var p = Patron(f.Texto);
            q = q.Where(x => (x.Lugar != null && EF.Functions.ILike(x.Lugar, p))
                          || EF.Functions.ILike(x.Tecnico, p));
        }

        // Lo pendiente se atiende por orden de llegada; el resto, lo más reciente primero
        q = f.Grupo == GrupoEstado.PorRevisar
            ? q.OrderBy(x => x.FechaServidorUtc)
            : q.OrderByDescending(x => x.FechaServidorUtc);

        var total = await q.CountAsync(ct);
        var filas = await q.Skip((Math.Max(1, pagina) - 1) * tam).Take(tam).ToListAsync(ct);

        var ids = filas.Select(x => x.Id).ToList();
        var ra = (await db.RegistroActivos.AsNoTracking()
                .Where(x => ids.Contains(x.RegistroId))
                .Select(x => new { x.RegistroId, x.TieneAnomalias, x.Clasificacion })
                .ToListAsync(ct))
            .ToLookup(x => x.RegistroId);

        var resultado = filas.Select(x =>
        {
            var lista = ra[x.Id].ToList();
            var clases = lista.Where(a => a.TieneAnomalias && a.Clasificacion != null)
                              .Select(a => a.Clasificacion!.Value).ToList();   // 'A' < 'B' < 'C'
            return new FilaBandeja(x.Id, x.Formato, x.Tecnico, x.Lugar, x.FechaInspeccion, x.Estado,
                x.FechaServidorUtc, x.Revision, lista.Count, lista.Count(a => a.TieneAnomalias),
                clases.Count == 0 ? null : clases.Min());
        }).ToList();

        return new PaginaBandeja(resultado, total);
    }

    public async Task<DetalleRegistro?> ObtenerAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);

        var r = await db.Registros.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id, ct);
        if (r is null || r.Estado is EstadoRegistro.Borrador or EstadoRegistro.Incompleto) return null;

        var v = await db.VersionesPlantilla.AsNoTracking().Include(x => x.Plantilla)
            .FirstAsync(x => x.Id == r.VersionPlantillaId, ct);

        var tecnico = await db.Users.Where(u => u.Id == r.TecnicoId)
            .Select(u => u.NombreCompleto).FirstOrDefaultAsync(ct) ?? "(desconocido)";

        var activos = await (from ra in db.RegistroActivos
                             where ra.RegistroId == id
                             join a in db.Activos on ra.ActivoId equals a.Id
                             select new { a.Id, a.Codigo, a.Ubicacion }).ToListAsync(ct);
        var textoActivos = activos.ToDictionary(a => a.Id,
            a => string.IsNullOrWhiteSpace(a.Ubicacion) ? a.Codigo : $"{a.Codigo} · {a.Ubicacion}");

        var adjuntos = (await db.Adjuntos.Where(a => a.RegistroId == id)
            .Select(a => a.Id).ToListAsync(ct)).ToHashSet();

        var historial = await (from x in db.Revisiones.AsNoTracking()
                               where x.RegistroId == id
                               join u in db.Users on x.RevisorId equals u.Id
                               orderby x.FechaUtc
                               select new RevisionVista(x.NumeroRevision, x.Decision, x.Comentario,
                                   u.NombreCompleto, x.FechaUtc)).ToListAsync(ct);

        var acciones = (await db.Acciones.AsNoTracking().Where(a => a.RegistroId == id)
                .OrderBy(a => a.FechaLimiteUtc).ToListAsync(ct))
            .Select(a => new AccionVista(a.Clasificacion,
                a.ActivoId is { } g && textoActivos.TryGetValue(g, out var t) ? t : "—",
                a.Descripcion, a.FechaLimiteUtc, a.FechaCierreUtc, a.Estado))
            .ToList();

        return new DetalleRegistro
        {
            Id = r.Id,
            Estado = r.Estado,
            Revision = r.Revision,
            Formato = v.Plantilla.Nombre,
            Codigo = v.Plantilla.Codigo,
            VersionPlantilla = v.Version,
            Tecnico = tecnico,
            Lugar = r.Lugar,
            FechaInspeccion = r.FechaInspeccion,
            FechaDispositivoUtc = r.FechaDispositivoUtc,
            FechaServidorUtc = r.FechaServidorUtc,
            Plantilla = JsonNode.Parse(v.DefinicionJson)!,
            Respuestas = JsonNode.Parse(r.RespuestasJson) as JsonObject ?? new JsonObject(),
            Activos = textoActivos,
            Adjuntos = adjuntos,
            Historial = historial,
            Acciones = acciones
        };
    }

    public async Task<(bool Ok, string? Error)> DecidirAsync(Guid id, DecisionRevision decision,
        string? comentario, ClaimsPrincipal usuario, CancellationToken ct = default)
    {
        if (!(usuario.IsInRole(Roles.Ssomac) || usuario.IsInRole(Roles.Admin)))
            return (false, "No tienes permiso para revisar registros.");

        comentario = comentario?.Trim();
        if (decision != DecisionRevision.Aprobar && string.IsNullOrEmpty(comentario))
            return (false, "El comentario es obligatorio al observar o rechazar.");
        if (comentario?.Length > 2000)
            return (false, "El comentario no puede pasar de 2000 caracteres.");

        var revisorId = Guid.Parse(usuario.FindFirstValue(ClaimTypes.NameIdentifier)!);
        var nuevo = decision switch
        {
            DecisionRevision.Aprobar => EstadoRegistro.Aprobado,
            DecisionRevision.Observar => EstadoRegistro.Observado,
            _ => EstadoRegistro.Rechazado
        };

        await using var db = await factory.CreateDbContextAsync(ct);

        // La cookie puede seguir viva horas después de desactivar al usuario
        if (!await db.Users.AnyAsync(u => u.Id == revisorId && u.Activo, ct))
            return (false, "Tu usuario está desactivado.");

        await using var tx = await db.Database.BeginTransactionAsync(ct);

        // Solo cambia si sigue pendiente: si otro revisor decidió antes, no se pisa su decisión
        var revisables = Revisables;
        var filas = await db.Registros
            .Where(r => r.Id == id && revisables.Contains(r.Estado))
            .ExecuteUpdateAsync(s => s.SetProperty(r => r.Estado, nuevo), ct);
        if (filas == 0)
            return (false, "Este registro ya no está pendiente de revisión (otro revisor pudo haberlo resuelto). Actualiza la página.");

        var numero = await db.Registros.Where(r => r.Id == id).Select(r => r.Revision).FirstAsync(ct);
        db.Revisiones.Add(new RevisionRegistro
        {
            RegistroId = id,
            RevisorId = revisorId,
            Decision = decision,
            Comentario = comentario,
            NumeroRevision = numero
        });
        await db.SaveChangesAsync(ct);
        await tx.CommitAsync(ct);
        return (true, null);
    }
}