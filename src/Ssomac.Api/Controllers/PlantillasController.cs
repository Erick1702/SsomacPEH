using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Shared.Contratos;

namespace Ssomac.Api.Controllers;

[ApiController, Authorize]
[Route("api/plantillas")]
public class PlantillasController(AppDbContext db) : ControllerBase
{
    [HttpGet("vigentes")]
    public async Task<List<PlantillaVigenteDto>> Vigentes(CancellationToken ct) =>
        await db.VersionesPlantilla
            .AsNoTracking()
            .Where(v => v.Vigente)
            .Select(v => new PlantillaVigenteDto(
                v.Id, v.Plantilla.Codigo, v.Plantilla.Nombre,
                v.Version, v.FechaRevision, v.DefinicionJson))
            .ToListAsync(ct);

    [HttpGet("{versionId:guid}")]
    public async Task<ActionResult<PlantillaVigenteDto>> PorVersion(Guid versionId, CancellationToken ct)
    {
        var d = await db.VersionesPlantilla.AsNoTracking()
            .Where(v => v.Id == versionId)
            .Select(v => new PlantillaVigenteDto(
                v.Id, v.Plantilla.Codigo, v.Plantilla.Nombre,
                v.Version, v.FechaRevision, v.DefinicionJson))
            .FirstOrDefaultAsync(ct);
        return d is null ? NotFound() : d;
    }
}

