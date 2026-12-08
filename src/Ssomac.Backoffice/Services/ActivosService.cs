using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Newtonsoft.Json;
using Ssomac.Domain.Entidades;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public record DatosExtintor(string? Serie, string? Capacidad, string? Agente, DateOnly? Fabricacion);
public record FilaActivo(Guid Id, string Codigo, string? Ubicacion, DatosExtintor Datos,
    DateOnly? Vencimiento, bool EstaActivo);
public record FiltroActivo(string? Texto, bool IncluirInactivos);
public record FormActivo(string? Codigo, string? Ubicacion, DatosExtintor Datos, DateOnly? Vencimiento);
public record ResumenVencimientos(List<FilaActivo> Items, int SinFecha);

// Lectura y escritura del jsonb "datos_json" de un extintor
public static class DatosActivo
{
    public static DatosExtintor Leer(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is JsonObject o)
                return new(o.Str("serie"), o.Str("capacidad"), o.Str("tipo"),
                    DateOnly.TryParseExact(o.Str("fechaFabricacion"), "yyyy-MM-dd",
                        CultureInfo.InvariantCulture, DateTimeStyles.None, out var f) ? (DateOnly?)f : null);
        }
        catch (JsonException) { }
        return new(null, null, null, null);
    }

    // Conserva cualquier otra clave que el JSON ya tuviera
    public static string Escribir(string actual, DatosExtintor d)
    {
        JsonObject o;
        try { o = JsonNode.Parse(actual) as JsonObject ?? new JsonObject(); }
        catch (JsonException) { o = new JsonObject(); }

        Poner(o, "serie", d.Serie);
        Poner(o, "capacidad", d.Capacidad);
        Poner(o, "tipo", d.Agente);
        Poner(o, "fechaFabricacion", d.Fabricacion?.ToString("yyyy-MM-dd"));
        return o.ToJsonString();
    }

    private static void Poner(JsonObject o, string clave, string? valor)
    {
        if (string.IsNullOrWhiteSpace(valor)) o.Remove(clave); else o[clave] = valor.Trim();
    }
}

public class ActivosService(IDbContextFactory<AppDbContext> factory)
{
    private const TipoActivo TipoExt = TipoActivo.Extintor;

    public async Task<List<FilaActivo>> ListarAsync(FiltroActivo f, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var q = db.Activos.AsNoTracking().Where(a => a.Tipo == TipoExt);
        if (!f.IncluirInactivos) q = q.Where(a => a.EstaActivo);

        // El texto se filtra en memoria: la serie vive dentro del jsonb. Un catálogo de extintores es chico.
        var filas = (await q.OrderBy(a => a.Codigo).ToListAsync(ct)).Select(Mapear);
        if (!string.IsNullOrWhiteSpace(f.Texto))
        {
            var t = f.Texto.Trim();
            filas = filas.Where(x => Contiene(x.Codigo, t) || Contiene(x.Ubicacion, t) || Contiene(x.Datos.Serie, t));
        }
        return filas.Take(500).ToList();
    }

    public async Task<FilaActivo?> ObtenerAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var a = await db.Activos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Tipo == TipoExt, ct);
        return a is null ? null : Mapear(a);
    }

    public async Task<ResumenVencimientos> VencimientosAsync(int dias, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var limite = Ui.HoyLima().AddDays(dias);

        var items = await db.Activos.AsNoTracking()
            .Where(a => a.Tipo == TipoExt && a.EstaActivo && a.FechaVencimiento != null && a.FechaVencimiento <= limite)
            .OrderBy(a => a.FechaVencimiento).ToListAsync(ct);
        var sinFecha = await db.Activos.CountAsync(
            a => a.Tipo == TipoExt && a.EstaActivo && a.FechaVencimiento == null, ct);

        return new ResumenVencimientos(items.Select(Mapear).ToList(), sinFecha);
    }

    public async Task<(bool Ok, string? Error)> CrearAsync(FormActivo f, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await ValidarPermisoAsync(user, ct) is { } err) return (false, err);
        if (ValidarForm(f, creando: true) is { } e) return (false, e);

        var codigo = f.Codigo!.Trim();
        var minuscula = codigo.ToLower();
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Activos.AnyAsync(a => a.Tipo == TipoExt && a.Codigo.ToLower() == minuscula, ct))
            return (false, "Ya existe un extintor con ese código.");

        db.Activos.Add(Nuevo(codigo, f.Ubicacion, f.Datos, f.Vencimiento));
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return (false, "No se pudo guardar: el código ya existe."); }
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> ActualizarAsync(Guid id, FormActivo f,
        ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await ValidarPermisoAsync(user, ct) is { } err) return (false, err);
        if (ValidarForm(f, creando: false) is { } e) return (false, e);

        await using var db = await factory.CreateDbContextAsync(ct);
        var a = await db.Activos.FirstOrDefaultAsync(x => x.Id == id && x.Tipo == TipoExt, ct);
        if (a is null) return (false, "El extintor no existe.");

        a.Ubicacion = f.Ubicacion?.Trim();
        a.FechaVencimiento = f.Vencimiento;
        a.DatosJson = DatosActivo.Escribir(a.DatosJson, f.Datos);
        await db.SaveChangesAsync(ct);   // SaveChanges rastreado: actualiza ActualizadoUtc para los celulares
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> CambiarEstadoAsync(Guid id, bool activo,
        ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await ValidarPermisoAsync(user, ct) is { } err) return (false, err);
        await using var db = await factory.CreateDbContextAsync(ct);
        var a = await db.Activos.FirstOrDefaultAsync(x => x.Id == id && x.Tipo == TipoExt, ct);
        if (a is null) return (false, "El extintor no existe.");
        a.EstaActivo = activo;
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    public static Activo Nuevo(string codigo, string? ubicacion, DatosExtintor datos, DateOnly? vencimiento) => new()
    {
        Tipo = TipoExt,
        Codigo = codigo,
        Nombre = $"Extintor {codigo}",
        Ubicacion = ubicacion?.Trim(),
        FechaVencimiento = vencimiento,
        DatosJson = DatosActivo.Escribir("{}", datos)
    };

    private static FilaActivo Mapear(Activo a) =>
        new(a.Id, a.Codigo, a.Ubicacion, DatosActivo.Leer(a.DatosJson), a.FechaVencimiento, a.EstaActivo);

    private static bool Contiene(string? texto, string buscado) =>
        texto?.Contains(buscado, StringComparison.OrdinalIgnoreCase) == true;

    private static string? ValidarForm(FormActivo f, bool creando)
    {
        if (creando)
        {
            var c = f.Codigo?.Trim() ?? "";
            if (c.Length == 0) return "El código es obligatorio.";
            if (c.Length > 50) return "El código no puede pasar de 50 caracteres.";
        }
        if (string.IsNullOrWhiteSpace(f.Ubicacion)) return "La ubicación es obligatoria.";
        if (f.Ubicacion.Length > 200) return "La ubicación es demasiado larga.";
        if (f.Vencimiento is null) return "La fecha de vencimiento es obligatoria (de ella dependen las alertas).";
        if (new[] { f.Datos.Serie, f.Datos.Capacidad, f.Datos.Agente }.Any(x => x?.Length > 100))
            return "Serie, capacidad y tipo no pueden pasar de 100 caracteres.";
        return null;
    }

    // La cookie puede seguir viva después de desactivar al usuario o cambiarle el rol
    public async Task<string?> ValidarPermisoAsync(ClaimsPrincipal user, CancellationToken ct)
    {
        if (!(user.IsInRole(Roles.Ssomac) || user.IsInRole(Roles.Admin)))
            return "No tienes permiso para gestionar activos.";
        var uid = Guid.Parse(user.FindFirstValue(ClaimTypes.NameIdentifier)!);
        await using var db = await factory.CreateDbContextAsync(ct);
        return await db.Users.AnyAsync(u => u.Id == uid && u.Activo, ct) ? null : "Tu usuario está desactivado.";
    }
}