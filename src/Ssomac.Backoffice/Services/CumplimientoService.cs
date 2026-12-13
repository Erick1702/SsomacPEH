using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;

namespace Ssomac.Backoffice.Services;

public record FilaCumplimiento(Guid ActivoId, string Codigo, string Detalle, int Inspecciones,
    DateOnly? Ultima, bool ConHallazgos, bool Observado);

public record ResumenCumplimiento(List<FilaCumplimiento> Filas)
{
    public int Total => Filas.Count;
    public int Cumplen => Filas.Count(f => f.Inspecciones > 0);
    public int Faltan => Total - Cumplen;
}

public class CumplimientoService(IDbContextFactory<AppDbContext> factory)
{
    private static readonly EstadoRegistro[] Validos =
        [EstadoRegistro.Enviado, EstadoRegistro.EnRevision, EstadoRegistro.Observado,
         EstadoRegistro.Corregido, EstadoRegistro.Aprobado];

    public async Task<ResumenCumplimiento> ObtenerAsync(TipoActivo tipo, string codigoFormato,
        int anio, int mes, CancellationToken ct = default)
    {
        var ini = new DateOnly(anio, mes, 1);
        var fin = ini.AddMonths(1);
        var validos = Validos;

        await using var db = await factory.CreateDbContextAsync(ct);

        var activos = await db.Activos.AsNoTracking()
            .Where(a => a.Tipo == tipo && a.EstaActivo)
            .OrderBy(a => a.Codigo).ToListAsync(ct);

        var datos = await (from ra in db.RegistroActivos.AsNoTracking()
                           join r in db.Registros on ra.RegistroId equals r.Id
                           join v in db.VersionesPlantilla on r.VersionPlantillaId equals v.Id
                           where v.Plantilla.Codigo == codigoFormato
                                 && r.FechaInspeccion >= ini && r.FechaInspeccion < fin
                                 && validos.Contains(r.Estado)
                           select new { ra.ActivoId, r.FechaInspeccion, ra.TieneAnomalias, r.Estado })
            .ToListAsync(ct);

        var porActivo = datos.ToLookup(x => x.ActivoId);

        var filas = activos.Select(a =>
        {
            var l = porActivo[a.Id].ToList();
            return new FilaCumplimiento(
                a.Id, a.Codigo,
                a.Tipo == TipoActivo.Extintor ? a.Ubicacion ?? "" : a.Nombre,
                l.Count,
                l.Count == 0 ? null : l.Max(x => x.FechaInspeccion),
                l.Any(x => x.TieneAnomalias),
                l.Any(x => x.Estado == EstadoRegistro.Observado));
        }).ToList();

        return new ResumenCumplimiento(filas);
    }
}