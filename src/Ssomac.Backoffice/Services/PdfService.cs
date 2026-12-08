using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Infrastructure.Storage;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public record PdfResultado(byte[]? Bytes, string Nombre, string? Error);

public class PdfService(RevisionService revision, IDbContextFactory<AppDbContext> factory,
    AlmacenArchivos almacen, IWebHostEnvironment env)
{
    public const string FormatoExtintores = "PEH-FO-032-SIG";
    public const string FormatoVehicular = "PEH-FO-012-OPE";

    public async Task<PdfResultado?> GenerarAsync(Guid id, CancellationToken ct = default)
    {
        var d = await revision.ObtenerAsync(id, ct);   // null si no existe o aún está incompleto
        if (d is null) return null;

        var nombre = $"{d.Codigo}_{d.FechaInspeccion:yyyyMMdd}_{id.ToString()[..8]}.pdf";
        if (d.Codigo is not (FormatoExtintores or FormatoVehicular))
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

        var datos = new DatosPdf(d, archivos, acciones, logo, vistas);
        var bytes = await Task.Run(() => d.Codigo == FormatoVehicular
            ? Formato012.Generar(datos)
            : Formato032.Generar(datos), ct);
        return new PdfResultado(bytes, nombre, null);
    }

    

}