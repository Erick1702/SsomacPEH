using Microsoft.EntityFrameworkCore;
using Ssomac.Domain.Entidades;   // ajusta si tu namespace es Ssomac.Domain
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ssomac.Infrastructure.Seed;

public static class DbSeeder
{

    private static readonly (string Codigo, string Nombre, int Version, string Recurso, DateOnly Fecha)[] Plantillas =
[
    ("PEH-FO-032-SIG", "Inspección de extintores", 2, "plantilla-extintores-v2.json", new DateOnly(2026, 9, 9)),
    ("PEH-FO-012-OPE", "Inspección de unidades vehiculares", 6, "plantilla-vehicular-v6.json", new DateOnly(2026, 9, 9)),
    ("PEH-FO-030-SIG", "Inspección de botiquín de vehículos", 5, "plantilla-botiquin-v5.json", new DateOnly(2026, 9, 9)),
];
    public static async Task SeedAsync(AppDbContext db, bool esDesarrollo = false)
    {
        foreach (var p in Plantillas)
            await SeedPlantillaAsync(db, p.Codigo, p.Nombre, p.Version, p.Recurso, p.Fecha, actualizar: esDesarrollo);

        if (esDesarrollo)
        {
            await SeedExtintoresPruebaAsync(db);
            await SeedVehiculosPruebaAsync(db);
        }
    }

    private static async Task SeedPlantillaAsync(AppDbContext db, string codigo, string nombre,
    int version, string recurso, DateOnly fecha, bool actualizar)
    {
        var plantilla = await db.Plantillas.Include(p => p.Versiones).FirstOrDefaultAsync(p => p.Codigo == codigo);
        if (plantilla is null)
        {
            plantilla = new PlantillaFormulario { Codigo = codigo, Nombre = nombre };
            db.Plantillas.Add(plantilla);
        }

        var json = LeerRecurso(recurso);
        JsonDocument.Parse(json).Dispose();

        var existente = plantilla.Versiones.FirstOrDefault(v => v.Version == version);
        if (existente is not null)
        {
            // En producción una versión publicada nunca se modifica
            if (actualizar && !JsonNode.DeepEquals(JsonNode.Parse(existente.DefinicionJson), JsonNode.Parse(json)))
            {
                existente.DefinicionJson = json;
                await db.SaveChangesAsync();
            }
            return;
        }

        foreach (var v in plantilla.Versiones) v.Vigente = false;
        plantilla.Versiones.Add(new VersionPlantilla
        {
            Version = version,
            DefinicionJson = json,
            FechaRevision = fecha,
            Vigente = true
        });
        await db.SaveChangesAsync();
    }

    private static async Task SeedVehiculosPruebaAsync(AppDbContext db)
    {
        if (await db.Activos.AnyAsync(a => a.Tipo == TipoActivo.Vehiculo)) return;
        var hoy = DateOnly.FromDateTime(DateTime.Today);

        string[] placas = ["ABC-123", "XYZ-789", "DEF-456"];
        for (var i = 0; i < placas.Length; i++)
        {
            var extVence = hoy.AddMonths(8 + i);
            db.Activos.Add(new Activo
            {
                Tipo = TipoActivo.Vehiculo,
                Codigo = placas[i],
                Nombre = "Fiat Fiorino",
                FechaVencimiento = extVence,
                DatosJson = JsonSerializer.Serialize(new
                {
                    marca = "Fiat",
                    modelo = "Fiorino",
                    extintor = $"EXT-V{i + 1:00}",
                    extintorVence = extVence.ToString("yyyy-MM-dd"),
                    soatVence = hoy.AddMonths(10).ToString("yyyy-MM-dd"),
                    revisionVence = hoy.AddMonths(9).ToString("yyyy-MM-dd")
                })
            });
        }
        await db.SaveChangesAsync();
    }

    private static async Task SeedExtintoresPruebaAsync(AppDbContext db)
    {
        if (await db.Activos.AnyAsync(a => a.Tipo == TipoActivo.Extintor)) return;

        var hoy = DateOnly.FromDateTime(DateTime.Today);

        for (var i = 1; i <= 5; i++)
        {
            db.Activos.Add(new Activo
            {
                Tipo = TipoActivo.Extintor,
                Codigo = $"EXT-{i:000}",
                Nombre = $"Extintor {i:000}",
                Ubicacion = i <= 3 ? "Almacén principal" : "Taller",
                FechaVencimiento = hoy.AddMonths(6 + i),
                DatosJson = JsonSerializer.Serialize(new
                {
                    serie = $"SN-2024-{i:0000}",
                    capacidad = i % 2 == 0 ? "10 kg" : "6 kg",
                    tipo = "PQS ABC",
                    fechaFabricacion = "2024-03-01"
                })
            });
        }

        await db.SaveChangesAsync();
    }

    private static string LeerRecurso(string nombreArchivo)
    {
        var asm = Assembly.GetExecutingAssembly();
        var recurso = asm.GetManifestResourceNames().Single(n => n.EndsWith(nombreArchivo));
        using var stream = asm.GetManifestResourceStream(recurso)!;
        using var reader = new StreamReader(stream);
        return reader.ReadToEnd();
    }
}