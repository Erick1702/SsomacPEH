using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared.Contratos;

namespace Ssomac.Api.Controllers;

[ApiController, Authorize]
[Route("api/activos")]
public class ActivosController(AppDbContext db) : ControllerBase
{
    // Sin "desde": descarga completa. Con "desde": solo lo que cambió después.
    [HttpGet]
    public async Task<ActivosSyncDto> Listar([FromQuery] DateTime? desde, CancellationToken ct)
    {
        var servidorUtc = DateTime.UtcNow;   // el cliente guarda este valor para su próxima sincronización

        var q = db.Activos.AsNoTracking().AsQueryable();
        if (desde is not null)
        {
            var d = desde.Value.Kind == DateTimeKind.Unspecified
    ? DateTime.SpecifyKind(desde.Value, DateTimeKind.Utc)
    : desde.Value.ToUniversalTime();
            q = q.Where(a => a.ActualizadoUtc > d);
        }
        else
        {
            q = q.Where(a => a.EstaActivo);   // en la primera descarga no hace falta enviar bajas
        }

        var activos = await q
            .OrderBy(a => a.ActualizadoUtc)
            .Select(a => new ActivoDto(a.Id, a.Tipo, a.Codigo, a.Nombre, a.Ubicacion,
                a.FechaVencimiento, a.DatosJson, a.EstaActivo, a.ActualizadoUtc))
            .ToListAsync(ct);

        return new ActivosSyncDto(servidorUtc, activos);
    }
}
