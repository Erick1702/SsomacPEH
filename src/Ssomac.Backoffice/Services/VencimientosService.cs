using System.Globalization;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Ssomac.Domain.Entidades;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public record ItemVenc(string Categoria, string Codigo, string Detalle, DateOnly Fecha);
public record ResumenVenc(List<ItemVenc> Items, int ExtintoresSinFecha, int VehiculosSinFechas);

public class VencimientosService(IDbContextFactory<AppDbContext> factory)
{
    private const string FormatoBotiquin = "PEH-FO-030-SIG";

    private static readonly EstadoRegistro[] Validos =
        [EstadoRegistro.Enviado, EstadoRegistro.EnRevision, EstadoRegistro.Observado,
         EstadoRegistro.Corregido, EstadoRegistro.Aprobado];

    public async Task<ResumenVenc> ObtenerAsync(int dias, CancellationToken ct = default)
    {
        var limite = Ui.HoyLima().AddDays(dias);
        await using var db = await factory.CreateDbContextAsync(ct);
        var items = new List<ItemVenc>();

        // Extintores
        var extintores = await db.Activos.AsNoTracking()
            .Where(a => a.Tipo == TipoActivo.Extintor && a.EstaActivo).ToListAsync(ct);
        foreach (var a in extintores.Where(a => a.FechaVencimiento is { } f && f <= limite))
            items.Add(new("Extintor", a.Codigo, a.Ubicacion ?? "", a.FechaVencimiento!.Value));

        // Vehículos: extintor, SOAT y revisión técnica (viven en el jsonb)
        var vehiculos = await db.Activos.AsNoTracking()
            .Where(a => a.Tipo == TipoActivo.Vehiculo && a.EstaActivo).ToListAsync(ct);
        var sinFechas = 0;
        (string Nombre, string Clave)[] documentos =
            [("Extintor del vehículo", "extintorVence"), ("SOAT", "soatVence"), ("Revisión técnica", "revisionVence")];

        foreach (var v in vehiculos)
        {
            var o = Leer(v.DatosJson);
            var alguna = false;
            foreach (var (nombre, clave) in documentos)
            {
                if (Fecha(o?.Str(clave)) is not { } f) continue;
                alguna = true;
                if (f <= limite) items.Add(new(nombre, v.Codigo, v.Nombre, f));
            }
            if (!alguna) sinFechas++;
        }

        items.AddRange(await BotiquinesAsync(db, vehiculos, limite, ct));

        return new ResumenVenc(items.OrderBy(i => i.Fecha).ThenBy(i => i.Codigo).ToList(),
            extintores.Count(a => a.FechaVencimiento is null), sinFechas);
    }

    // Elementos del botiquín según la última inspección de cada vehículo
    private static async Task<List<ItemVenc>> BotiquinesAsync(AppDbContext db, List<Activo> vehiculos,
        DateOnly limite, CancellationToken ct)
    {
        var resultado = new List<ItemVenc>();
        var ids = vehiculos.Select(v => v.Id).ToList();
        var validos = Validos;

        var regs = await (from ra in db.RegistroActivos.AsNoTracking()
                          where ids.Contains(ra.ActivoId)
                          join r in db.Registros on ra.RegistroId equals r.Id
                          join v in db.VersionesPlantilla on r.VersionPlantillaId equals v.Id
                          where v.Plantilla.Codigo == FormatoBotiquin && validos.Contains(r.Estado)
                          select new { ra.ActivoId, r.Id, r.FechaInspeccion, r.FechaDispositivoUtc })
            .ToListAsync(ct);

        var ultimos = regs.GroupBy(x => x.ActivoId)
            .Select(g => g.OrderByDescending(x => x.FechaInspeccion).ThenByDescending(x => x.FechaDispositivoUtc).First())
            .ToList();
        if (ultimos.Count == 0) return resultado;

        var rids = ultimos.Select(u => u.Id).ToList();
        var contenido = (await (from r in db.Registros.AsNoTracking()
                                where rids.Contains(r.Id)
                                join v in db.VersionesPlantilla on r.VersionPlantillaId equals v.Id
                                select new { r.Id, r.RespuestasJson, v.DefinicionJson }).ToListAsync(ct))
            .ToDictionary(x => x.Id);
        var codigos = vehiculos.ToDictionary(v => v.Id, v => v.Codigo);

        foreach (var u in ultimos)
        {
            if (!contenido.TryGetValue(u.Id, out var c)) continue;
            JsonNode? plantilla; JsonObject? respuestas;
            try { plantilla = JsonNode.Parse(c.DefinicionJson); respuestas = JsonNode.Parse(c.RespuestasJson) as JsonObject; }
            catch (System.Text.Json.JsonException) { continue; }
            if (plantilla is null || respuestas is null) continue;

            var campo = MotorFormulario.CamposDeSecciones(plantilla).FirstOrDefault(x => x.Str("tipo") == "inventario");
            if (campo is null) continue;
            var resp = respuestas[campo.Str("id")!] as JsonObject;

            foreach (var it in campo.Arr("items").OfType<JsonNode>())
            {
                if (!MotorFormulario.ConVencimiento(it)) continue;
                if (resp?[it.Str("id")!] is not JsonObject e || e.Bool("na")) continue;
                if (Fecha(e.Str("vence")) is not { } f || f > limite) continue;

                resultado.Add(new("Botiquín", codigos[u.ActivoId],
                    $"{it.Str("texto")} (inspección del {u.FechaInspeccion:dd/MM/yyyy})", f));
            }
        }
        return resultado;
    }

    private static JsonObject? Leer(string json)
    {
        try { return JsonNode.Parse(json) as JsonObject; }
        catch (System.Text.Json.JsonException) { return null; }
    }

    private static DateOnly? Fecha(string? iso) =>
        DateOnly.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f : null;
}