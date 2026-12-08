using System.Globalization;
using System.Text.Json.Nodes;
using Ssomac.Shared.Contratos;

namespace Ssomac.Shared.Formularios;

public static class ExtractorRegistro
{
    public static RegistroDto Crear(JsonNode plantilla, JsonObject respuestas,
        Guid versionId, DateTime fechaDispositivoUtc)
    {
        var cfg = plantilla["accionesCorrectivas"];
        var idRep = cfg.Str("generarDesde")?.Split('.').Last();
        var rep = MotorFormulario.CamposDeSecciones(plantilla)
            .FirstOrDefault(c => c.Str("tipo") == "repetidor" && (idRep is null || c.Str("id") == idRep));

        var activos = new List<RegistroActivoDto>();
        if (rep is not null
            && rep.Arr("campos").OfType<JsonNode>().FirstOrDefault(c => c.Str("tipo") == "activo")?.Str("id") is { } campoActivo
            && respuestas[rep.Str("id")!] is JsonArray items)
        {
            var campoClasif = cfg.Str("plazoSegun") ?? "clasificacion";
            foreach (var item in items.OfType<JsonObject>())
            {
                if (!Guid.TryParse(item.Str(campoActivo), out var activoId)) continue;
                var tiene = MotorFormulario.CumpleCondicion(cfg?["cuando"], item);
                var clasif = item.Str(campoClasif);
                activos.Add(new RegistroActivoDto(
                    activoId, tiene,
                    string.IsNullOrEmpty(clasif) ? (char?)null : clasif[0],
                    item.Str("observaciones")));
            }
        }
        else if (rep is null)
        {
            // Formato de un solo activo (ej. vehículo): el activo está en la cabecera
            var campoA = MotorFormulario.CamposDeSecciones(plantilla).FirstOrDefault(c => c.Str("tipo") == "activo");
            if (campoA is not null && Guid.TryParse(respuestas.Str(campoA.Str("id")!), out var idUnico))
                activos.Add(new RegistroActivoDto(idUnico,
                    MotorFormulario.HayIncumplimientos(plantilla, respuestas), null, respuestas.Str("observaciones")));
        }


        var fecha = DateOnly.TryParseExact(respuestas.Str("fecha"), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var f)
            ? f : DateOnly.FromDateTime(fechaDispositivoUtc);

        return new RegistroDto(versionId, respuestas.Str("lugar"), fecha,
            respuestas.ToJsonString(), fechaDispositivoUtc, null, null, activos);
    }
}