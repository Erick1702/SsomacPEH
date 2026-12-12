using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Infrastructure.Storage;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;
using System.Text.Json.Nodes;

namespace Ssomac.Backoffice.Services;

public record PdfResultado(byte[]? Bytes, string Nombre, string? Error);

public class PdfService(RevisionService revision, IDbContextFactory<AppDbContext> factory,
    AlmacenArchivos almacen, IWebHostEnvironment env)
{
    public const string FormatoExtintores = "PEH-FO-032-SIG";
    public const string FormatoVehicular = "PEH-FO-012-OPE";
    public const string FormatoBotiquin = "PEH-FO-030-SIG";

    public async Task<PdfResultado?> GenerarAsync(Guid id, CancellationToken ct = default)
    {
        var d = await revision.ObtenerAsync(id, ct);   // null si no existe o aún está incompleto
        if (d is null) return null;

        var nombre = $"{d.Codigo}_{d.FechaInspeccion:yyyyMMdd}_{id.ToString()[..8]}.pdf";
        if (d.Codigo is not (FormatoExtintores or FormatoVehicular or FormatoBotiquin))
            return new PdfResultado(null, nombre, "Este formato todavía no tiene diseño de PDF.");

        await using var db = await factory.CreateDbContextAsync(ct);

        var archivos = new Dictionary<Guid, byte[]>();
        var adjuntos = await db.Adjuntos.AsNoTracking().Where(a => a.RegistroId == id)
            .Select(a => new { a.Id, a.Ruta }).ToListAsync(ct);
        foreach (var a in adjuntos)
        {
            await using Stream? s = almacen.Abrir(a.Ruta);
            if (s is null) continue;
            using var ms = new MemoryStream();
            await s.CopyToAsync(ms, ct);
            archivos[a.Id] = ms.ToArray();
        }

        var acciones = await (from a in db.Acciones.AsNoTracking()
                              where a.RegistroId == id
                              join act in db.Activos on a.ActivoId equals (Guid?)act.Id into ga
                              from act in ga.DefaultIfEmpty()
                              orderby a.FechaLimiteUtc
                              select new FilaPdfAccion(a.Clasificacion, act != null ? act.Codigo : "—",
                                  a.Descripcion, a.ResponsableTexto, a.FechaLimiteUtc, a.FechaCierreUtc, a.Estado))
            .ToListAsync(ct);

        var wwwroot = Path.GetFullPath(Path.Combine(env.ContentRootPath, "wwwroot"));

        // Logo opcional: Ssomac.Backoffice/wwwroot/logo.png
        var rutaLogo = Path.Combine(wwwroot, "logo.png");
        byte[]? logo = File.Exists(rutaLogo) ? await File.ReadAllBytesAsync(rutaLogo, ct) : null;

        // Imágenes del diagrama (solo el formato vehicular las usa)
        var vistas = new Dictionary<string, byte[]>();
        foreach (var v in MotorFormulario.CamposDeSecciones(d.Plantilla)
                     .Where(c => c.Str("tipo") == "diagrama")
                     .SelectMany(c => c.Arr("vistas").OfType<JsonNode>()))
        {
            var ruta = Path.GetFullPath(Path.Combine(wwwroot, v.Str("imagen") ?? ""));
            if (ruta.StartsWith(wwwroot + Path.DirectorySeparatorChar, StringComparison.Ordinal) && File.Exists(ruta))
                vistas[v.Str("id")!] = await File.ReadAllBytesAsync(ruta, ct);
        }

        var mes = d.Codigo == FormatoBotiquin ? await MesAsync(db, d, archivos, ct) : null;
        var datos = new DatosPdf(d, archivos, acciones, logo, vistas, mes);

        //var datos = new DatosPdf(d, archivos, acciones, logo, vistas);
        var bytes = await Task.Run(() => d.Codigo switch
        {
            FormatoVehicular => Formato012.Generar(datos),
            FormatoBotiquin => Formato030.Generar(datos),
            _ => Formato032.Generar(datos)
        }, ct);

        return new PdfResultado(bytes, nombre, null);
    }


    // Inspecciones del mismo vehículo, en el mismo mes y del mismo formato, con su firma
    private async Task<List<FilaMes>> MesAsync(AppDbContext db, DetalleRegistro d,
        Dictionary<Guid, byte[]> archivosActual, CancellationToken ct)
    {
        var activoId = await db.RegistroActivos.AsNoTracking().Where(x => x.RegistroId == d.Id)
            .Select(x => (Guid?)x.ActivoId).FirstOrDefaultAsync(ct);
        if (activoId is null) return [];

        var ini = new DateOnly(d.FechaInspeccion.Year, d.FechaInspeccion.Month, 1);
        var fin = ini.AddMonths(1);
        var estados = new[] { EstadoRegistro.Enviado, EstadoRegistro.EnRevision, EstadoRegistro.Observado,
                          EstadoRegistro.Corregido, EstadoRegistro.Aprobado };

        var regs = await (from ra in db.RegistroActivos.AsNoTracking()
                          where ra.ActivoId == activoId
                          join r in db.Registros on ra.RegistroId equals r.Id
                          join v in db.VersionesPlantilla on r.VersionPlantillaId equals v.Id
                          where v.Plantilla.Codigo == FormatoBotiquin
                                && r.FechaInspeccion >= ini && r.FechaInspeccion < fin
                                && estados.Contains(r.Estado)
                          join u in db.Users on r.TecnicoId equals u.Id
                          orderby r.FechaInspeccion, r.FechaDispositivoUtc
                          select new { r.Id, r.Lugar, r.FechaInspeccion, r.RespuestasJson, Nombre = u.NombreCompleto })
            .Take(60).ToListAsync(ct);

        // La inspección que se está viendo siempre debe figurar (por ejemplo, si está rechazada)
        if (regs.All(x => x.Id != d.Id))
            regs.Add(new
            {
                d.Id,
                Lugar = d.Lugar,
                d.FechaInspeccion,
                RespuestasJson = d.Respuestas.ToJsonString(),
                Nombre = d.Tecnico
            });

        // Firmas de las demás inspecciones: se leen de disco una sola vez
        var respuestas = regs.ToDictionary(x => x.Id, x => JsonNode.Parse(x.RespuestasJson) as JsonObject ?? new JsonObject());
        var idsFirma = respuestas.ToDictionary(kv => kv.Key,
            kv => Guid.TryParse(kv.Value.Str("firmaTrabajador"), out var g) ? g : (Guid?)null);

        var pendientes = idsFirma.Values.Where(g => g is not null && !archivosActual.ContainsKey(g.Value))
            .Select(g => g!.Value).ToList();
        var extra = new Dictionary<Guid, byte[]>();
        if (pendientes.Count > 0)
        {
            var rutas = await db.Adjuntos.AsNoTracking().Where(a => pendientes.Contains(a.Id))
                .Select(a => new { a.Id, a.Ruta }).ToListAsync(ct);
            foreach (var a in rutas)
            {
                await using Stream? s = almacen.Abrir(a.Ruta);
                if (s is null) continue;
                using var ms = new MemoryStream();
                await s.CopyToAsync(ms, ct);
                extra[a.Id] = ms.ToArray();
            }
        }

        return regs.Select(x =>
        {
            var resp = respuestas[x.Id];
            byte[]? firma = null;
            if (idsFirma[x.Id] is { } g && (archivosActual.TryGetValue(g, out var b) || extra.TryGetValue(g, out b)))
                firma = b;

            var estado = MotorFormulario.EstadoBotiquin(MotorFormulario.ProblemasInventario(resp, "elementos"));
            return new FilaMes(x.FechaInspeccion, x.Lugar ?? "", resp.Str("inspector") ?? x.Nombre,
                estado, firma, x.Id == d.Id);
        }).ToList();
    }


}