using Ssomac.Shared.Contratos;
using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;

namespace Ssomac.Shared.Formularios;

public record ErrorValidacion(string Ruta, string Mensaje);
public record ErroresRespuesta(List<ErrorValidacion> Errores);

public static class MotorFormulario
{
    // Tipos que la app todavía no captura (siguiente paso). Quitarlos de aquí cuando existan.
    public static readonly HashSet<string> TiposPendientes = [];

    // Ids de fotos y firmas referenciados por las respuestas (incluye los dentro de repetidores)
    public static HashSet<Guid> IdsAdjuntos(JsonNode plantilla, JsonObject respuestas)
    {
        var ids = new HashSet<Guid>();
        foreach (var c in CamposDeSecciones(plantilla)) RecogerAdjuntos(c, respuestas, ids);
        return ids;
    }

    private static void RecogerAdjuntos(JsonNode campo, JsonObject datos, HashSet<Guid> ids)
    {
        var id = campo.Str("id")!;
        switch (campo.Str("tipo"))
        {
            case "repetidor":
                if (datos[id] is JsonArray items)
                    foreach (var item in items.OfType<JsonObject>())
                        foreach (var hijo in campo.Arr("campos").OfType<JsonNode>())
                            RecogerAdjuntos(hijo, item, ids);
                break;
            case "foto":
                if (datos[id] is JsonArray fotos)
                    foreach (var f in fotos)
                        if (f is JsonValue v && v.TryGetValue<string>(out var s) && Guid.TryParse(s, out var g))
                            ids.Add(g);
                break;
            case "firma":
                if (datos.Str(id) is { } fs && Guid.TryParse(fs, out var gf)) ids.Add(gf);
                break;
        }
    }

    public static IEnumerable<JsonNode> CamposDeSecciones(JsonNode plantilla) =>
        plantilla.Arr("secciones").OfType<JsonNode>()
                 .SelectMany(s => s.Arr("campos").OfType<JsonNode>());

    // ---------- Valores iniciales ----------

    public static JsonObject ValoresIniciales(JsonNode plantilla, string usuario, string hoy, string hora = "")
    {
        var r = new JsonObject();
        foreach (var c in CamposDeSecciones(plantilla)) PonerIniciales(c, r, usuario, hoy, hora);
        return r;
    }

    public static JsonObject NuevoItem(JsonNode repetidor, string usuario, string hoy)
    {
        var item = new JsonObject();
        foreach (var c in repetidor.Arr("campos").OfType<JsonNode>()) PonerIniciales(c, item, usuario, hoy, "");
        return item;
    }

    private static void PonerIniciales(JsonNode campo, JsonObject destino, string usuario, string hoy, string hora)
    {
        var id = campo.Str("id")!;
        switch (campo.Str("tipo"))
        {
            case "usuarioActual":
                destino[id] = usuario;
                break;
            case "fecha" when campo.Str("valorInicial") == "hoy":
                destino[id] = hoy;
                break;
            case "hora" when campo.Str("valorInicial") == "ahora" && hora != "":
                destino[id] = hora;
                break;
            case "repetidor":
                var arr = new JsonArray();
                for (var i = 0; i < (campo.Int("minimo") ?? 0); i++) arr.Add(NuevoItem(campo, usuario, hoy));
                destino[id] = arr;
                break;
        }
    }

    // ---------- Datos que vienen del activo (catálogo) ----------

    public static void AplicarOrigenes(JsonArray campos, JsonObject item, ActivoDto? activo)
    {
        foreach (var c in campos.OfType<JsonNode>())
            if (c.Str("origen") is { } origen)
                item[c.Str("id")!] = activo is null ? null : ResolverOrigen(activo, origen);
    }

    public static JsonNode? ResolverOrigen(ActivoDto a, string origen)
    {
        var p = origen.Split('.');
        if (p.Length < 2 || p[0] != "activo") return null;
        switch (p[1])
        {
            case "codigo": return a.Codigo;
            case "nombre": return a.Nombre;
            case "ubicacion": return a.Ubicacion;
            case "fechaVencimiento": return a.FechaVencimiento?.ToString("yyyy-MM-dd");
            case "datos" when p.Length == 3:
                try { return JsonNode.Parse(a.DatosJson)?[p[2]]?.DeepClone(); }
                catch (JsonException) { return null; }
        }
        return null;
    }

    // ---------- Validación ----------

    public static List<ErrorValidacion> Validar(JsonNode plantilla, JsonObject respuestas)
    {
        var errores = new List<ErrorValidacion>();
        var porRegla = RequeridosPorReglas(plantilla, respuestas);   // reglas a nivel de formato
        foreach (var c in CamposDeSecciones(plantilla))
            ValidarCampo(c, respuestas, c.Str("id")!, errores, porRegla);
        return errores;
    }

    private static void ValidarCampo(JsonNode campo, JsonObject datos, string ruta,
        List<ErrorValidacion> errores, HashSet<string>? requeridosPorRegla)
    {
        var id = campo.Str("id")!;
        var tipo = campo.Str("tipo") ?? "";
        if (TiposPendientes.Contains(tipo)) return;

        var valor = datos[id];

        if (tipo == "repetidor")
        {
            var items = valor as JsonArray ?? new JsonArray();
            var min = campo.Int("minimo") ?? 0;
            var nombre = (campo.Str("etiqueta") ?? id).ToLowerInvariant();
            if (items.Count < min) errores.Add(new(ruta, $"Agrega al menos {min} {nombre}."));

            var vistos = new HashSet<string>();
            for (var i = 0; i < items.Count; i++)
            {
                if (items[i] is not JsonObject item) continue;
                var porRegla = RequeridosPorReglas(campo, item);
                foreach (var hijo in campo.Arr("campos").OfType<JsonNode>())
                {
                    var rutaHijo = $"{ruta}[{i}].{hijo.Str("id")}";
                    ValidarCampo(hijo, item, rutaHijo, errores, porRegla);

                    if (hijo.Str("tipo") == "activo" && item[hijo.Str("id")!] is { } a
                        && !a.EstaVacio() && !vistos.Add(a.ToString()))
                        errores.Add(new(rutaHijo, "Este activo ya está en la lista."));
                }
            }
            return;
        }

        if (tipo == "checklist")
        {
            if (campo.Bool("requerido"))
            {
                var resp = valor as JsonObject;
                var ops = Opciones(campo);
                var faltan = campo.Arr("items").OfType<JsonNode>()
                    .Count(i => !(resp?.Str(i.Str("id")!) is { } r && ops.Contains(r)));
                if (faltan > 0)
                    errores.Add(new(ruta, faltan == 1 ? "Falta responder 1 ítem." : $"Faltan responder {faltan} ítems."));
            }
            return;
        }

        if (tipo == "inventario")
        {
            if (campo.Bool("requerido"))
            {
                var resp = valor as JsonObject;
                int sinEstado = 0, sinFecha = 0;
                foreach (var it in campo.Arr("items").OfType<JsonNode>())
                {
                    var r = resp?[it.Str("id")!] as JsonObject;
                    if (r?.Str("estado") is not ("BUENO" or "DETERIORADO")) { sinEstado++; continue; }
                    if (ConVencimiento(it) && !r.Bool("na")
                        && !DateOnly.TryParseExact(r.Str("vence"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                               DateTimeStyles.None, out _))
                        sinFecha++;
                }
                var partes = new List<string>();
                if (sinEstado > 0) partes.Add($"falta el estado de {sinEstado} elemento(s)");
                if (sinFecha > 0) partes.Add($"falta la fecha de vencimiento (o N/A) en {sinFecha} elemento(s)");
                if (partes.Count > 0)
                {
                    var t = string.Join(" y ", partes);
                    errores.Add(new(ruta, char.ToUpperInvariant(t[0]) + t[1..] + "."));
                }
            }
            return;
        }

        if (tipo == "numero")
        {
            var t = datos.Str(id);
            if (string.IsNullOrWhiteSpace(t))
            {
                if (campo.Bool("requerido")) errores.Add(new(ruta, "Este campo es obligatorio."));
            }
            else if (!int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out var n))
                errores.Add(new(ruta, "Ingresa un número entero."));
            else if (campo.Int("min") is { } mn && n < mn) errores.Add(new(ruta, $"El valor mínimo es {mn}."));
            else if (campo.Int("max") is { } mx && n > mx) errores.Add(new(ruta, $"El valor máximo es {mx}."));
            return;
        }

        var requerido = campo.Bool("requerido") || (requeridosPorRegla?.Contains(id) ?? false);
        if (requerido && valor.EstaVacio())
            errores.Add(new(ruta, "Este campo es obligatorio."));
    }

    private static HashSet<string> RequeridosPorReglas(JsonNode repetidor, JsonObject item)
    {
        var set = new HashSet<string>();
        foreach (var regla in repetidor.Arr("reglas").OfType<JsonNode>())
        {
            if (!CumpleCondicion(regla["si"], item)) continue;
            foreach (var r in regla["entonces"].Arr("requeridos").OfType<JsonNode>())
                set.Add(r.GetValue<string>());
        }
        return set;
    }

    public static bool CumpleCondicion(JsonNode? si, JsonObject datos)
    {
        // { "algunNo": ["lista1", "lista2"] }: se cumple si alguna de esas listas tiene un NO
        if (si is JsonObject o0 && o0["algunNo"] is JsonArray ids)
            return ids.Any(x => x is not null && datos[x.GetValue<string>()] is JsonObject r && TieneNo(r));

        // { "problemasInventario": "elementos" }: se cumple si hay elementos deteriorados o vencidos
        if (si is JsonObject o1 && o1.Str("problemasInventario") is { } invId)
            return ProblemasInventario(datos, invId) > 0;

        var campo = si.Str("campo");
        if (campo is null) return false;
        var valor = datos[campo];

        var ok = true;
        if (si.Bool("noVacio")) ok &= !valor.EstaVacio();
        if (si is JsonObject o && o["contiene"] is { } esperado)
            ok &= valor is JsonArray arr && arr.Any(x => x?.ToJsonString() == esperado.ToJsonString());
        return ok;
    }

    public static string Etiqueta(JsonNode campo)
    {
        if (campo.Str("etiqueta") is { Length: > 0 } e) return e;
        var id = campo.Str("id") ?? "";
        if (id.Length == 0) return "";
        var s = System.Text.RegularExpressions.Regex.Replace(id, "(?<!^)([A-Z])", " $1").ToLowerInvariant();
        return char.ToUpperInvariant(s[0]) + s[1..];
    }

    public static string[] Opciones(JsonNode campo)
    {
        var l = campo.Arr("opciones").Select(x => x?.ToString() ?? "").Where(s => s.Length > 0).ToArray();
        return l.Length > 0 ? l : ["SI", "NO"];
    }

    private static bool TieneNo(JsonObject r) =>
        r.Any(kv => kv.Value is JsonValue v && v.TryGetValue<string>(out var s) && s == "NO");

    // ¿Alguna lista del formato tiene un "NO"?
    public static bool HayIncumplimientos(JsonNode plantilla, JsonObject respuestas) =>
    CamposDeSecciones(plantilla).Any(c => c.Str("tipo") switch
    {
        "checklist" => respuestas[c.Str("id")!] is JsonObject r && TieneNo(r),
        "inventario" => ProblemasInventario(respuestas, c.Str("id")!) > 0,
        _ => false
    });


    // ¿El elemento vence? (por defecto sí)
    public static bool ConVencimiento(JsonNode item) =>
        (item["conVencimiento"] is JsonValue v && v.TryGetValue<bool>(out var b)) ? b : true;

    // "SI" / "NO" / "NA", o null si todavía falta la fecha
    public static string? Vencido(JsonNode? resp, string? fechaInspeccion, bool conVencimiento)
    {
        if (!conVencimiento || resp.Bool("na")) return "NA";
        if (!DateOnly.TryParseExact(resp.Str("vence"), "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var v)) return null;
        if (!DateOnly.TryParseExact(fechaInspeccion, "yyyy-MM-dd", CultureInfo.InvariantCulture,
                DateTimeStyles.None, out var f)) return null;
        return v < f ? "SI" : "NO";   // vence el mismo día de la inspección: todavía es válido
    }

    // Elementos deteriorados o vencidos de un campo "inventario"
    public static int ProblemasInventario(JsonObject datos, string campoId)
    {
        if (datos[campoId] is not JsonObject elementos) return 0;
        var fecha = datos.Str("fecha");
        return elementos.Count(kv => kv.Value is JsonObject e
            && (e.Str("estado") == "DETERIORADO" || Vencido(e, fecha, true) == "SI"));
    }

    // B = bueno, R = regular (1 o 2 problemas), C = crítico (3 o más)
    public static char EstadoBotiquin(int problemas) => problemas == 0 ? 'B' : problemas <= 2 ? 'R' : 'C';
}