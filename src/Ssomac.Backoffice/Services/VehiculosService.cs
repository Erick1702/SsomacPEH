using System.Globalization;
using System.Security.Claims;
using System.Text.Json.Nodes;
using Microsoft.EntityFrameworkCore;
using Ssomac.Domain.Entidades;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared;
using Ssomac.Shared.Formularios;

namespace Ssomac.Backoffice.Services;

public record DatosVehiculo(string? Marca, string? Modelo, string? Extintor,
    DateOnly? ExtintorVence, DateOnly? SoatVence, DateOnly? RevisionVence)
{
    public DateOnly? Proximo => new[] { ExtintorVence, SoatVence, RevisionVence }
        .Where(d => d is not null).Min();
}

public record FilaVehiculo(Guid Id, string Placa, DatosVehiculo Datos, bool EstaActivo);
public record FormVehiculo(string? Placa, DatosVehiculo Datos);

public class VehiculosService(IDbContextFactory<AppDbContext> factory, ActivosService activos)
{
    private const TipoActivo Tipo = TipoActivo.Vehiculo;

    public async Task<List<FilaVehiculo>> ListarAsync(string? texto, bool inactivos, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var q = db.Activos.AsNoTracking().Where(a => a.Tipo == Tipo);
        if (!inactivos) q = q.Where(a => a.EstaActivo);

        var filas = (await q.OrderBy(a => a.Codigo).ToListAsync(ct)).Select(Mapear);
        if (!string.IsNullOrWhiteSpace(texto))
        {
            var t = texto.Trim();
            filas = filas.Where(x => x.Placa.Contains(t, StringComparison.OrdinalIgnoreCase)
                || (x.Datos.Marca?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false)
                || (x.Datos.Modelo?.Contains(t, StringComparison.OrdinalIgnoreCase) ?? false));
        }
        return filas.Take(500).ToList();
    }

    public async Task<FilaVehiculo?> ObtenerAsync(Guid id, CancellationToken ct = default)
    {
        await using var db = await factory.CreateDbContextAsync(ct);
        var a = await db.Activos.AsNoTracking().FirstOrDefaultAsync(x => x.Id == id && x.Tipo == Tipo, ct);
        return a is null ? null : Mapear(a);
    }

    public async Task<(bool Ok, string? Error)> CrearAsync(FormVehiculo f, ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await activos.ValidarPermisoAsync(user, ct) is { } err) return (false, err);
        if (Validar(f, creando: true) is { } e) return (false, e);

        var placa = NormalizarPlaca(f.Placa!);
        await using var db = await factory.CreateDbContextAsync(ct);
        if (await db.Activos.AnyAsync(a => a.Tipo == Tipo && a.Codigo.ToUpper() == placa, ct))
            return (false, "Ya existe un vehículo con esa placa.");

        var a = new Activo { Tipo = Tipo, Codigo = placa };
        Aplicar(a, f.Datos);
        db.Activos.Add(a);
        try { await db.SaveChangesAsync(ct); }
        catch (DbUpdateException) { return (false, "No se pudo guardar: la placa ya existe."); }
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> ActualizarAsync(Guid id, FormVehiculo f,
        ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await activos.ValidarPermisoAsync(user, ct) is { } err) return (false, err);
        if (Validar(f, creando: false) is { } e) return (false, e);

        await using var db = await factory.CreateDbContextAsync(ct);
        var a = await db.Activos.FirstOrDefaultAsync(x => x.Id == id && x.Tipo == Tipo, ct);
        if (a is null) return (false, "El vehículo no existe.");
        Aplicar(a, f.Datos);
        await db.SaveChangesAsync(ct);   // rastreado: actualiza ActualizadoUtc para los celulares
        return (true, null);
    }

    public async Task<(bool Ok, string? Error)> CambiarEstadoAsync(Guid id, bool activo,
        ClaimsPrincipal user, CancellationToken ct = default)
    {
        if (await activos.ValidarPermisoAsync(user, ct) is { } err) return (false, err);
        await using var db = await factory.CreateDbContextAsync(ct);
        var a = await db.Activos.FirstOrDefaultAsync(x => x.Id == id && x.Tipo == Tipo, ct);
        if (a is null) return (false, "El vehículo no existe.");
        a.EstaActivo = activo;
        await db.SaveChangesAsync(ct);
        return (true, null);
    }

    // La placa es el texto del QR: se guarda en mayúsculas y sin espacios. Usa siempre el mismo formato (ABC-123).
    private static string NormalizarPlaca(string p) => p.Trim().ToUpperInvariant().Replace(" ", "");

    private static string? Validar(FormVehiculo f, bool creando)
    {
        if (creando)
        {
            var p = NormalizarPlaca(f.Placa ?? "");
            if (p.Length == 0) return "La placa es obligatoria.";
            if (p.Length > 20) return "La placa es demasiado larga.";
        }
        if (new[] { f.Datos.Marca, f.Datos.Modelo, f.Datos.Extintor }.Any(x => x?.Length > 100))
            return "Marca, modelo y extintor no pueden pasar de 100 caracteres.";
        return null;
    }

    private static void Aplicar(Activo a, DatosVehiculo d)
    {
        JsonObject o;
        try { o = JsonNode.Parse(a.DatosJson) as JsonObject ?? new JsonObject(); }
        catch (System.Text.Json.JsonException) { o = new JsonObject(); }

        void P(string k, string? v) { if (string.IsNullOrWhiteSpace(v)) o.Remove(k); else o[k] = v.Trim(); }
        P("marca", d.Marca); P("modelo", d.Modelo); P("extintor", d.Extintor);
        P("extintorVence", d.ExtintorVence?.ToString("yyyy-MM-dd"));
        P("soatVence", d.SoatVence?.ToString("yyyy-MM-dd"));
        P("revisionVence", d.RevisionVence?.ToString("yyyy-MM-dd"));

        a.DatosJson = o.ToJsonString();
        a.Nombre = $"{d.Marca} {d.Modelo}".Trim() is { Length: > 0 } n ? n : a.Codigo;
        a.FechaVencimiento = d.Proximo;   // la más próxima de las tres
    }

    private static FilaVehiculo Mapear(Activo a)
    {
        JsonObject? o = null;
        try { o = JsonNode.Parse(a.DatosJson) as JsonObject; } catch (System.Text.Json.JsonException) { }
        DateOnly? F(string k) => DateOnly.TryParseExact(o?.Str(k), "yyyy-MM-dd",
            CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
        return new(a.Id, a.Codigo, new DatosVehiculo(o?.Str("marca"), o?.Str("modelo"), o?.Str("extintor"),
            F("extintorVence"), F("soatVence"), F("revisionVence")), a.EstaActivo);
    }
}