using System.Security.Claims;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Storage;
using Ssomac.Api.Services;
using Ssomac.Domain.Entidades;   // ajusta si tu namespace es Ssomac.Domain
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using Ssomac.Shared.Contratos;
using Ssomac.Shared.Formularios;

namespace Ssomac.Api.Controllers;

[ApiController, Authorize]
[Route("api/registros")]
public class RegistrosController(AppDbContext db, AlmacenArchivos almacen) : ControllerBase
{
    private static int PlazoHoras(char c) => c switch { 'A' => 24, 'B' => 72, _ => 336 };
    private Guid UsuarioId => Guid.Parse(User.FindFirstValue(ClaimTypes.NameIdentifier)!);

    private record Preparado(RegistroDto? Dto, HashSet<Guid>? Adjuntos, ActionResult? Error);

    [HttpPut("{id:guid}")]
    public async Task<ActionResult<RegistroRespuestaDto>> Guardar(
        Guid id, RegistroDto dto, CancellationToken ct)
    {
        var existente = await db.Registros
            .Include(r => r.Activos)
            .Include(r => r.Acciones)
            .FirstOrDefaultAsync(r => r.Id == id, ct);

        if (existente is not null)
        {
            if (existente.TecnicoId != UsuarioId) return Forbid();

            // Ya está en manos de SSOMAC: un reintento se responde con éxito sin tocar nada
            if (existente.Estado is not (EstadoRegistro.Observado or EstadoRegistro.Incompleto))
                return new RegistroRespuestaDto(existente.Id, existente.Estado, existente.Revision);

            // Observado (corrección) o Incompleto (aún sin revisar): se reemplaza el contenido
            var prep = await PrepararAsync(dto, ct);
            if (prep.Error is not null) return prep.Error;

            var estrategia = db.Database.CreateExecutionStrategy();
            return await estrategia.ExecuteAsync(async () =>
            {
                db.ChangeTracker.Clear();   // por si la estrategia reintenta el bloque completo

                await using var tx = await db.Database.BeginTransactionAsync(ct);

                var actual = await db.Registros
                    .Include(r => r.Activos)
                    .FirstAsync(r => r.Id == id, ct);

                db.RegistroActivos.RemoveRange(actual.Activos);
                
                await db.SaveChangesAsync(ct);   // claves compuestas: borrar antes de reinsertar

                // Se descarta lo rastreado: si no, EF trata las filas reinsertadas como las borradas
                db.ChangeTracker.Clear();
                actual = await db.Registros
    .Include(r => r.Acciones)    // se conservan y se concilian en Aplicar
    .FirstAsync(r => r.Id == id, ct);

                Aplicar(actual, prep.Dto!);

                // Claves generadas en código: EF las tomaría por filas existentes (UPDATE) si no se indica
                //foreach (var a in actual.Acciones) db.Entry(a).State = EntityState.Added;
                foreach (var a in actual.Activos) db.Entry(a).State = EntityState.Added;

                if (actual.Estado == EstadoRegistro.Observado) actual.Revision++;

                var completo = await AdjuntosCompletosAsync(id, prep.Adjuntos!, ct);
                actual.Estado = !completo ? EstadoRegistro.Incompleto
                    : actual.Revision > 1 ? EstadoRegistro.Corregido
                    : EstadoRegistro.Enviado;

                await db.SaveChangesAsync(ct);
                await tx.CommitAsync(ct);   // recién aquí los cambios son definitivos

                return (ActionResult<RegistroRespuestaDto>)
                    new RegistroRespuestaDto(actual.Id, actual.Estado, actual.Revision);
            });
        }

        var nuevoPrep = await PrepararAsync(dto, ct);
        if (nuevoPrep.Error is not null) return nuevoPrep.Error;

        var nuevo = new Registro
        {
            Id = id,
            VersionPlantillaId = dto.VersionPlantillaId,
            TecnicoId = UsuarioId
        };
        Aplicar(nuevo, nuevoPrep.Dto!);
        nuevo.Estado = nuevoPrep.Adjuntos!.Count == 0 ? EstadoRegistro.Enviado : EstadoRegistro.Incompleto;
        db.Registros.Add(nuevo);

        try
        {
            await db.SaveChangesAsync(ct);
        }
        catch (DbUpdateException)
        {
            // Dos reintentos simultáneos: el otro ya insertó este Id, se trata como éxito
            db.ChangeTracker.Clear();
            var ya = await db.Registros.AsNoTracking().FirstOrDefaultAsync(r => r.Id == id, ct);
            if (ya is null) throw;
            return new RegistroRespuestaDto(ya.Id, ya.Estado, ya.Revision);
        }

        return new RegistroRespuestaDto(nuevo.Id, nuevo.Estado, nuevo.Revision);
    }

    [HttpGet("mios")]
    public async Task<List<RegistroEstadoDto>> Mios(CancellationToken ct)
    {
        var uid = UsuarioId;
        var desde = DateTime.UtcNow.AddDays(-60);

        // Los últimos 60 días, más cualquier observado pendiente de corregir (sin importar su antigüedad)
        var regs = await (from r in db.Registros.AsNoTracking()
                          where r.TecnicoId == uid
                                && (r.FechaServidorUtc >= desde || r.Estado == EstadoRegistro.Observado)
                          join v in db.VersionesPlantilla on r.VersionPlantillaId equals v.Id
                          select new
                          {
                              r.Id,
                              r.Estado,
                              r.Revision,
                              r.VersionPlantillaId,
                              Formato = v.Plantilla.Nombre,
                              r.Lugar,
                              r.FechaInspeccion,
                              r.FechaServidorUtc
                          }).ToListAsync(ct);

        var ids = regs.Select(r => r.Id).ToList();
        var revs = await (from x in db.Revisiones.AsNoTracking()
                          where ids.Contains(x.RegistroId)
                          join u in db.Users on x.RevisorId equals u.Id
                          select new { x.RegistroId, x.Decision, x.Comentario, x.FechaUtc, u.NombreCompleto })
            .ToListAsync(ct);

        var ultima = revs.GroupBy(x => x.RegistroId)
            .ToDictionary(g => g.Key, g => g.OrderByDescending(x => x.FechaUtc).First());

        return regs.Select(r =>
        {
            ultima.TryGetValue(r.Id, out var u);
            return new RegistroEstadoDto(r.Id, r.Estado, r.Revision,
                u?.Decision, u?.Comentario, u?.NombreCompleto, u?.FechaUtc,
                r.VersionPlantillaId, r.Formato, r.Lugar, r.FechaInspeccion, r.FechaServidorUtc);
        }).ToList();
    }

    // Solo el dueño y solo mientras esté observado: es lo único que el técnico puede corregir
    [HttpGet("{id:guid}")]
    public async Task<ActionResult<RegistroCompletoDto>> Obtener(Guid id, CancellationToken ct)
    {
        var uid = UsuarioId;
        var r = await db.Registros.AsNoTracking()
            .FirstOrDefaultAsync(x => x.Id == id && x.TecnicoId == uid, ct);
        if (r is null) return NotFound();
        if (r.Estado != EstadoRegistro.Observado)
            return Conflict(new ErroresRespuesta([new("estado", "El registro ya no está observado.")]));

        var adjuntos = await db.Adjuntos.AsNoTracking()
            .Where(a => a.RegistroId == id)
            .Select(a => new AdjuntoRemotoDto(a.Id, a.Tipo, a.CampoRef, a.ContentType))
            .ToListAsync(ct);

        var rev = await (from x in db.Revisiones.AsNoTracking()
                         where x.RegistroId == id
                         join u in db.Users on x.RevisorId equals u.Id
                         orderby x.FechaUtc descending
                         select new { x.Comentario, u.NombreCompleto })
            .FirstOrDefaultAsync(ct);

        return new RegistroCompletoDto(r.Id, r.VersionPlantillaId, r.Estado, r.Revision,
            r.RespuestasJson, rev?.Comentario, rev?.NombreCompleto, adjuntos);
    }

    [HttpGet("{id:guid}/adjuntos/{adjuntoId:guid}")]
    public async Task<IActionResult> DescargarAdjunto(Guid id, Guid adjuntoId, CancellationToken ct)
    {
        var uid = UsuarioId;
        var a = await (from x in db.Adjuntos.AsNoTracking()
                       join r in db.Registros on x.RegistroId equals r.Id
                       where x.Id == adjuntoId && x.RegistroId == id && r.TecnicoId == uid
                       select x).FirstOrDefaultAsync(ct);
        if (a is null) return NotFound();

        var stream = almacen.Abrir(a.Ruta);
        return stream is null ? NotFound() : File(stream, a.ContentType);
    }

    [HttpPut("{id:guid}/adjuntos/{adjuntoId:guid}")]
    [RequestSizeLimit(6_291_456)]
    [Consumes("image/jpeg", "image/png")]
    public async Task<ActionResult<RegistroRespuestaDto>> SubirAdjunto(
        Guid id, Guid adjuntoId, [FromQuery] TipoAdjunto tipo, [FromQuery] string? campo,
        CancellationToken ct)
    {
        var reg = await db.Registros.FirstOrDefaultAsync(r => r.Id == id, ct);
        if (reg is null) return NotFound();
        if (reg.TecnicoId != UsuarioId) return Forbid();

        // Solo se aceptan archivos que las respuestas realmente referencian
        var def = await db.VersionesPlantilla.AsNoTracking()
            .Where(v => v.Id == reg.VersionPlantillaId)
            .Select(v => v.DefinicionJson).FirstAsync(ct);
        var referenciados = MotorFormulario.IdsAdjuntos(
            JsonNode.Parse(def)!, (JsonObject)JsonNode.Parse(reg.RespuestasJson)!);
        if (!referenciados.Contains(adjuntoId))
            return Rechazo("Este archivo no pertenece al registro.");

        var existente = await db.Adjuntos.AsNoTracking().FirstOrDefaultAsync(a => a.Id == adjuntoId, ct);
        if (existente is not null && existente.RegistroId != id) return Conflict();

        if (existente is null)
        {
            using var ms = new MemoryStream();
            await Request.Body.CopyToAsync(ms, ct);
            var bytes = ms.ToArray();

            var (ext, contentType) = Detectar(bytes);
            if (ext is null || contentType is null) return Rechazo("El archivo no es una imagen JPEG o PNG válida.");

            var ruta = await almacen.GuardarAsync(id, adjuntoId, ext, bytes, ct);
            db.Adjuntos.Add(new Adjunto
            {
                Id = adjuntoId,
                RegistroId = id,
                Tipo = tipo,
                CampoRef = campo is { Length: > 200 } ? campo[..200] : campo ?? "",
                Ruta = ruta,
                ContentType = contentType,
                Tamano = bytes.Length,
                HashSha256 = Convert.ToHexString(SHA256.HashData(bytes))
            });

            try
            {
                await db.SaveChangesAsync(ct);
            }
            catch (DbUpdateException)
            {
                // Reintento simultáneo del mismo archivo
                db.ChangeTracker.Clear();
                if (!await db.Adjuntos.AnyAsync(a => a.Id == adjuntoId, ct)) throw;
                reg = await db.Registros.FirstAsync(r => r.Id == id, ct);
            }
        }

        // Con el último archivo, el registro pasa a la bandeja de SSOMAC
        if (reg.Estado == EstadoRegistro.Incompleto && await AdjuntosCompletosAsync(id, referenciados, ct))
        {
            reg.Estado = reg.Revision > 1 ? EstadoRegistro.Corregido : EstadoRegistro.Enviado;
            await db.SaveChangesAsync(ct);
        }

        return new RegistroRespuestaDto(reg.Id, reg.Estado, reg.Revision);
    }

    private ActionResult Rechazo(string mensaje) =>
        UnprocessableEntity(new ErroresRespuesta([new("adjunto", mensaje)]));

    private static (string? Ext, string? ContentType) Detectar(byte[] b) =>
        b.Length > 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF ? (".jpg", "image/jpeg")
        : b.Length > 8 && b[0] == 0x89 && b[1] == 0x50 && b[2] == 0x4E && b[3] == 0x47 ? (".png", "image/png")
        : (null, null);

    private async Task<bool> AdjuntosCompletosAsync(Guid registroId, HashSet<Guid> requeridos, CancellationToken ct)
    {
        if (requeridos.Count == 0) return true;
        var presentes = await db.Adjuntos.Where(a => a.RegistroId == registroId)
            .Select(a => a.Id).ToListAsync(ct);
        return requeridos.All(presentes.Contains);
    }

    // Valida contra la plantilla y rehace activos/lugar/fecha desde las respuestas (no confía en el cliente)
    private async Task<Preparado> PrepararAsync(RegistroDto dto, CancellationToken ct)
    {
        var def = await db.VersionesPlantilla.AsNoTracking()
            .Where(v => v.Id == dto.VersionPlantillaId)
            .Select(v => v.DefinicionJson)
            .FirstOrDefaultAsync(ct);
        if (def is null) return new(null, null, BadRequest("La versión de plantilla no existe."));

        JsonNode? plantilla;
        JsonObject? respuestas;
        try
        {
            plantilla = JsonNode.Parse(def);
            respuestas = JsonNode.Parse(dto.RespuestasJson) as JsonObject;
        }
        catch (JsonException)
        {
            return new(null, null, BadRequest("Las respuestas no tienen un formato válido."));
        }
        if (plantilla is null || respuestas is null)
            return new(null, null, BadRequest("Las respuestas no tienen un formato válido."));

        var errores = MotorFormulario.Validar(plantilla, respuestas);
        if (errores.Count > 0) return new(null, null, UnprocessableEntity(new ErroresRespuesta(errores)));

        var real = ExtractorRegistro.Crear(plantilla, respuestas, dto.VersionPlantillaId, dto.FechaDispositivoUtc);

        var ids = real.Activos.Select(a => a.ActivoId).Distinct().ToList();
        var encontrados = await db.Activos.CountAsync(a => ids.Contains(a.Id), ct);
        if (encontrados != ids.Count)
            return new(null, null, UnprocessableEntity(new ErroresRespuesta(
                [new("activos", "Alguno de los activos no existe en el servidor.")])));

        return new(
            dto with { Lugar = real.Lugar, FechaInspeccion = real.FechaInspeccion, Activos = real.Activos },
            MotorFormulario.IdsAdjuntos(plantilla, respuestas),
            null);
    }

    private static void Aplicar(Registro r, RegistroDto dto)
    {
        var ahora = DateTime.UtcNow;
        var fechaDispositivo = DateTime.SpecifyKind(dto.FechaDispositivoUtc, DateTimeKind.Utc);

        r.Lugar = dto.Lugar;
        r.FechaInspeccion = dto.FechaInspeccion;
        r.RespuestasJson = dto.RespuestasJson;
        r.FechaDispositivoUtc = fechaDispositivo;
        r.FechaServidorUtc = ahora;
        r.Latitud = dto.Latitud;
        r.Longitud = dto.Longitud;

        r.Activos.Clear();
        foreach (var a in dto.Activos)
            r.Activos.Add(new RegistroActivo
            {
                RegistroId = r.Id,
                ActivoId = a.ActivoId,
                TieneAnomalias = a.TieneAnomalias,
                Clasificacion = a.Clasificacion
            });

        // El plazo corre desde que el técnico finalizó, no desde que llegó al servidor.
        // Se acota a "ahora" por si el reloj del celular está adelantado.
        var inicio = fechaDispositivo < ahora ? fechaDispositivo : ahora;
        ConciliarAcciones(r, dto, inicio, ahora);
    }

    // Conserva las acciones existentes (y su plazo); solo crea, ajusta o cierra lo que cambió
    private static void ConciliarAcciones(Registro r, RegistroDto dto, DateTime inicio, DateTime ahora)
    {
        var deseadas = dto.Activos
            .Where(x => x.TieneAnomalias && x.Clasificacion is not null)
            .ToDictionary(x => x.ActivoId);

        foreach (var ac in r.Acciones.Where(a => a.Estado is EstadoAccion.Abierta or EstadoAccion.EnProceso).ToList())
        {
            if (ac.ActivoId is { } g && deseadas.TryGetValue(g, out var d))
            {
                ac.Descripcion = d.Descripcion ?? "";
                var nueva = d.Clasificacion!.Value;
                if (ac.Clasificacion != nueva)
                {
                    ac.Clasificacion = nueva;
                    ac.FechaLimiteUtc = ac.InicioUtc.AddHours(PlazoHoras(nueva));   // mismo inicio, nuevo plazo
                }
                deseadas.Remove(g);
            }
            else
            {
                ac.Estado = EstadoAccion.Cerrada;
                ac.FechaCierreUtc = ahora;
                ac.NotaCierre = "Cerrada automáticamente: el extintor ya no figura con anomalías en la corrección.";
            }
        }

        foreach (var d in deseadas.Values)
            r.Acciones.Add(new AccionCorrectiva
            {
                RegistroId = r.Id,
                ActivoId = d.ActivoId,
                Clasificacion = d.Clasificacion!.Value,
                Descripcion = d.Descripcion ?? "",
                InicioUtc = inicio,
                FechaLimiteUtc = inicio.AddHours(PlazoHoras(d.Clasificacion!.Value))
            });
    }
}