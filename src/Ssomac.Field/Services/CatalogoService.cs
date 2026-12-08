using Ssomac.Shared.Contratos;
using System.Net.Http.Json;

namespace Ssomac.Field.Services;

public class CatalogoService(IOfflineStore store, IHttpClientFactory factory)
{
    public const string Plantillas = "plantillas";
    public const string Activos = "activos";
    private const string ClaveDesde = "activos.desde";
    private const string ClaveUltima = "catalogo.ultimaSync";
    public const string ClaveVigentes = "plantillas.vigentes";

    public async Task<DateTime?> UltimaSincronizacionAsync() =>
        await store.GetKvAsync<DateTime?>(ClaveUltima);

    public async Task SincronizarAsync(CancellationToken ct = default)
    {
        var http = factory.CreateClient("Api");

        // Plantillas: lista chica, se reemplaza completa
        var plantillas = await http.GetFromJsonAsync<List<PlantillaVigenteDto>>(
    "api/plantillas/vigentes", ct) ?? [];
        await store.PutManyAsync(Plantillas, plantillas);
        await store.SetKvAsync(ClaveVigentes, plantillas.Select(p => p.VersionId).ToList());
        await LimpiarPlantillasObsoletasAsync(plantillas);

        // Activos: solo lo que cambió desde la última vez (con la hora del SERVIDOR)
        var desde = await store.GetKvAsync<DateTime?>(ClaveDesde);
        var url = desde is null
            ? "api/activos"
            : $"api/activos?desde={Uri.EscapeDataString(desde.Value.ToString("O"))}";

        var sync = await http.GetFromJsonAsync<ActivosSyncDto>(url, ct)
                   ?? throw new InvalidOperationException("Respuesta vacía del servidor.");

        await store.AplicarCambiosAsync(
            Activos,
            sync.Activos.Where(a => a.EstaActivo),
            sync.Activos.Where(a => !a.EstaActivo).Select(a => a.Id.ToString()));

        // Solo si todo salió bien, avanzamos la marca
        await store.SetKvAsync(ClaveDesde, sync.ServidorUtc);
        await store.SetKvAsync(ClaveUltima, DateTime.UtcNow);
    }

    private async Task LimpiarPlantillasObsoletasAsync(List<PlantillaVigenteDto> vigentes)
    {
        var enUso = (await store.GetAllAsync<RegistroLocal>(RegistroLocalService.Store))
            .Select(r => r.VersionPlantillaId)
            .Concat(vigentes.Select(v => v.VersionId))
            .ToHashSet();

        var obsoletas = (await store.GetAllAsync<PlantillaVigenteDto>(Plantillas))
            .Where(p => !enUso.Contains(p.VersionId))
            .Select(p => p.VersionId.ToString())
            .ToList();

        if (obsoletas.Count > 0) await store.RemoveManyAsync(Plantillas, obsoletas);
    }
}