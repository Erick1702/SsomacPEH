using Ssomac.Shared;
using Ssomac.Shared.Contratos;
using System.Text.Json.Nodes;
using System.Net.Http.Json;

namespace Ssomac.Field.Services;

public static class Estados
{
    public const string Borrador = "Borrador";
    public const string Pendiente = "Pendiente";   // finalizado, esperando envío
    public const string Enviado = "Enviado";
    public const string Error = "Error";           // el servidor lo rechazó; requiere corrección
    public const string Observado = "Observado";   // SSOMAC lo devolvió; requiere corrección
}

public class RegistroLocal
{
    public Guid Id { get; set; } = Guid.CreateVersion7();
    public Guid TecnicoId { get; set; }
    public Guid VersionPlantillaId { get; set; }
    public string PlantillaCodigo { get; set; } = "";
    public string PlantillaNombre { get; set; } = "";
    public string EstadoLocal { get; set; } = Estados.Borrador;
    public string RespuestasJson { get; set; } = "{}";
    public DateTime CreadoUtc { get; set; } = DateTime.UtcNow;
    public DateTime ActualizadoUtc { get; set; } = DateTime.UtcNow;
    public DateTime? FechaDispositivoUtc { get; set; }   // momento de "Finalizar"
    public DateTime? EnviadoUtc { get; set; }
    public int Intentos { get; set; }
    public DateTime? ProximoIntentoUtc { get; set; }
    public string? UltimoError { get; set; }
    // 1) Nueva propiedad en RegistroLocal:
    public bool CabeceraEnviada { get; set; }   // el PUT del registro ya fue aceptado; faltan archivos
    public string? EstadoServidor { get; set; }     // último estado conocido en el servidor (Aprobado, Rechazado...)
    public int RevisionServidor { get; set; }       // revisión que el servidor confirmó para este contenido
    public string? ComentarioRevisor { get; set; }
    public string? RevisorNombre { get; set; }
    public string? RespuestasObservadasJson { get; set; }   // copia al momento de reabrir, para detectar cambios
    public DateTime? ArchivosLimpiadosUtc { get; set; }   // fotos y firma ya liberadas de este equipo
}

public class HistorialRemoto
{
    public Guid UsuarioId { get; set; }
    public List<RegistroEstadoDto> Items { get; set; } = [];
}

public class RegistroLocalService(IOfflineStore store, AuthService auth, MediaService media, IHttpClientFactory factory)
{
    public const string Store = "registros";
    public event Action? Cambio;

    private Guid Yo => auth.Actual?.UsuarioId ?? Guid.Empty;

    public const int DiasArchivos = 7;     // fotos y firmas de registros ya cerrados
    public const int DiasRegistro = 30;    // el registro completo

    public async Task<RegistroLocal> CrearAsync(PlantillaVigenteDto p, JsonObject iniciales)
    {
        var r = new RegistroLocal
        {
            TecnicoId = Yo,
            VersionPlantillaId = p.VersionId,
            PlantillaCodigo = p.Codigo,
            PlantillaNombre = p.Nombre,
            RespuestasJson = iniciales.ToJsonString()
        };
        await GuardarAsync(r);
        return r;
    }

    public Task<RegistroLocal?> ObtenerAsync(Guid id) =>
        store.GetAsync<RegistroLocal>(Store, id.ToString());

    // Solo los registros del usuario con sesión activa (un celular puede compartirse)
    public async Task<List<RegistroLocal>> ListarAsync() =>
        (await store.GetAllAsync<RegistroLocal>(Store))
            .Where(r => r.TecnicoId == Yo)
            .OrderByDescending(r => r.ActualizadoUtc)
            .ToList();

    public async Task GuardarAsync(RegistroLocal r)
    {
        await store.PutAsync(Store, r);
        Cambio?.Invoke();
    }

    public Task GuardarBorradorAsync(RegistroLocal r, JsonObject respuestas)
    {
        r.RespuestasJson = respuestas.ToJsonString();
        r.ActualizadoUtc = DateTime.UtcNow;
        return GuardarAsync(r);
    }

    public Task FinalizarAsync(RegistroLocal r, JsonObject respuestas)
    {
        r.EstadoLocal = Estados.Pendiente;
        r.FechaDispositivoUtc = DateTime.UtcNow;
        r.Intentos = 0;
        // 3) En FinalizarAsync, junto a r.Intentos = 0:
        r.CabeceraEnviada = false;
        r.RespuestasObservadasJson = null;
        r.ProximoIntentoUtc = null;
        r.UltimoError = null;
        
        return GuardarBorradorAsync(r, respuestas);
    }

    public Task ReabrirAsync(RegistroLocal r)
    {
        if (r.EstadoLocal == Estados.Observado)
            r.RespuestasObservadasJson = r.RespuestasJson;   // base de comparación

        r.EstadoLocal = Estados.Borrador;
        r.UltimoError = null;
        r.ActualizadoUtc = DateTime.UtcNow;
        return GuardarAsync(r);
    }

    // 4) EliminarAsync borra también los archivos del registro:
    public async Task EliminarAsync(Guid id)
    {
        await media.EliminarDeRegistroAsync(id);
        await store.RemoveManyAsync(Store, [id.ToString()]);
        Cambio?.Invoke();
    }

    public async Task AplicarEstadosAsync(List<RegistroEstadoDto> remotos)
    {
        var mapa = remotos.ToDictionary(x => x.Id);
        var huboCambio = false;

        foreach (var r in await ListarAsync())
        {
            if (r.EstadoLocal is not (Estados.Enviado or Estados.Observado)) continue;
            if (!mapa.TryGetValue(r.Id, out var s)) continue;
            if (s.Revision < r.RevisionServidor) continue;   // respuesta anterior a mi última corrección

            var antes = (r.EstadoLocal, r.EstadoServidor, r.RevisionServidor);

            r.EstadoServidor = s.Estado.ToString();
            r.RevisionServidor = s.Revision;

            if (s.Estado == EstadoRegistro.Observado && r.EstadoLocal == Estados.Enviado)
            {
                r.EstadoLocal = Estados.Observado;
                r.ComentarioRevisor = s.Comentario;
                r.RevisorNombre = s.Revisor;
            }

            if (antes != (r.EstadoLocal, r.EstadoServidor, r.RevisionServidor))
            {
                await store.PutAsync(Store, r);
                huboCambio = true;
            }
        }

        if (huboCambio) Cambio?.Invoke();   // una sola notificación, no una por registro
    }

    private const string ClaveHistorial = "historial.remoto";

    public Task GuardarHistorialAsync(List<RegistroEstadoDto> items) =>
        store.SetKvAsync(ClaveHistorial, new HistorialRemoto { UsuarioId = Yo, Items = items });

    // Solo el historial del usuario con sesión activa (el celular puede compartirse)
    public async Task<List<RegistroEstadoDto>> HistorialRemotoAsync()
    {
        var h = await store.GetKvAsync<HistorialRemoto>(ClaveHistorial);
        return h is not null && h.UsuarioId == Yo ? h.Items : [];
    }

    // Trae del servidor un registro observado para poder corregirlo en este equipo
    public async Task<RegistroLocal> DescargarObservadoAsync(Guid id, CancellationToken ct = default)
    {
        var existente = await ObtenerAsync(id);
        if (existente is not null && existente.TecnicoId == Yo) return existente;   // nunca se pisa una copia local

        var http = factory.CreateClient("Api");

        RegistroCompletoDto c;
        using (var resp = await http.GetAsync($"api/registros/{id}", ct))
        {
            if (resp.StatusCode == System.Net.HttpStatusCode.Conflict)
                throw new InvalidOperationException("El registro ya no está observado. Actualiza los estados.");
            resp.EnsureSuccessStatusCode();
            c = (await resp.Content.ReadFromJsonAsync<RegistroCompletoDto>(ct))!;
        }

        try
        {
            // La plantilla puede no ser la vigente: se pide la versión exacta con que se llenó
            var plantilla = await store.GetAsync<PlantillaVigenteDto>(
                CatalogoService.Plantillas, c.VersionPlantillaId.ToString());
            if (plantilla is null)
            {
                plantilla = await http.GetFromJsonAsync<PlantillaVigenteDto>(
                    $"api/plantillas/{c.VersionPlantillaId}", ct)
                    ?? throw new InvalidOperationException("No se pudo descargar la plantilla del registro.");
                await store.PutAsync(CatalogoService.Plantillas, plantilla);
            }

            foreach (var a in c.Adjuntos)
            {
                var bytes = await http.GetByteArrayAsync($"api/registros/{id}/adjuntos/{a.Id}", ct);
                await media.GuardarDescargadoAsync(a.Id, id, a.CampoRef, a.Tipo.ToString(), a.ContentType, bytes);
            }

            var r = new RegistroLocal
            {
                Id = id,
                TecnicoId = Yo,
                VersionPlantillaId = c.VersionPlantillaId,
                PlantillaCodigo = plantilla.Codigo,
                PlantillaNombre = plantilla.Nombre,
                EstadoLocal = Estados.Observado,
                RespuestasJson = c.RespuestasJson,
                EstadoServidor = "Observado",
                RevisionServidor = c.Revision,
                ComentarioRevisor = c.Comentario,
                RevisorNombre = c.Revisor,
                CabeceraEnviada = true
            };
            await GuardarAsync(r);   // al final: si algo falló antes, no queda un registro sin archivos
            return r;
        }
        catch
        {
            await media.EliminarDeRegistroAsync(id);   // no dejar archivos sueltos de una descarga a medias
            throw;
        }
    }

    public async Task<int> LimpiarAsync()
    {
        try
        {
            var ahora = DateTime.UtcNow;
            var todos = await store.GetAllAsync<RegistroLocal>(Store);   // de todos los usuarios del equipo
            var liberados = 0;

            foreach (var r in todos)
            {
                // Solo estados finales en el servidor: nadie puede volver a corregirlos
                var final = r.EstadoLocal == Estados.Enviado && (r.EstadoServidor is "Aprobado" or "Rechazado");
                if (!final) continue;

                var desde = r.EnviadoUtc ?? r.ActualizadoUtc;
                if (ahora - desde >= TimeSpan.FromDays(DiasRegistro))
                {
                    await media.EliminarDeRegistroAsync(r.Id);
                    await store.RemoveManyAsync(Store, [r.Id.ToString()]);
                    liberados++;
                }
                else if (r.ArchivosLimpiadosUtc is null && ahora - desde >= TimeSpan.FromDays(DiasArchivos))
                {
                    await media.EliminarDeRegistroAsync(r.Id);
                    r.ArchivosLimpiadosUtc = ahora;
                    await store.PutAsync(Store, r);
                    liberados++;
                }
            }

            // Archivos sin registro (descargas a medias). El margen de un día evita borrar una descarga en curso.
            var ids = todos.Select(r => r.Id).ToHashSet();
            var huerfanos = (await media.ListarTodosAsync())
                .Where(a => !ids.Contains(a.RegistroId) && ahora - a.CreadoUtc > TimeSpan.FromDays(1))
                .Select(a => a.Id).ToList();
            await media.EliminarAsync(huerfanos);

            if (liberados > 0) Cambio?.Invoke();
            return liberados + huerfanos.Count;
        }
        catch (Exception)
        {
            return 0;   // la limpieza nunca debe molestar al técnico
        }
    }
}

