using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Nodes;
using Ssomac.Shared.Contratos;
using Ssomac.Shared.Formularios;
using System.Net.Http.Headers;

namespace Ssomac.Field.Services;

public class SyncService(
    IOfflineStore store, RegistroLocalService registros, AuthService auth,
    ConnectivityService red, MediaService media, IHttpClientFactory factory) : IDisposable
{
    private readonly SemaphoreSlim _candado = new(1, 1);
    private Timer? _timer;
    private bool _iniciado;

    public bool Sincronizando { get; private set; }
    public bool RequiereLogin { get; private set; }
    public event Action? Cambio;

    private enum Res { Ok, Detener, Rechazado, Reintentar }

    private readonly SemaphoreSlim _candadoEstados = new(1, 1);
    private DateTime _ultimaConsultaEstados = DateTime.MinValue;



    public void Iniciar()
    {
        if (_iniciado) return;
        _iniciado = true;

        red.Cambio += () => { if (red.HayConexion) { _ = EnviarPendientesAsync(); _ = ActualizarEstadosAsync(true); } };
        auth.Cambio += () => { if (auth.EstaAutenticado) { _ = EnviarPendientesAsync(); _ = ActualizarEstadosAsync(true); } };
        _timer = new Timer(_ => { _ = EnviarPendientesAsync(); _ = ActualizarEstadosAsync(); }, null,
            TimeSpan.FromSeconds(5), TimeSpan.FromSeconds(60));
    }

    public async Task EnviarPendientesAsync(bool forzar = false)
    {
        if (!await _candado.WaitAsync(0)) return;   // ya hay un envío en curso
        var huboTrabajo = false;
        try
        {
            var ahora = DateTime.UtcNow;
            var pendientes = (await registros.ListarAsync())
                .Where(r => r.EstadoLocal == Estados.Pendiente
                            && (forzar || r.ProximoIntentoUtc is null || r.ProximoIntentoUtc <= ahora))
                .OrderBy(r => r.FechaDispositivoUtc)
                .ToList();

            if (pendientes.Count == 0) { CambiarRequiereLogin(false); return; }
            if (!red.HayConexion && !await red.VerificarAsync()) return;

            switch (await auth.AsegurarTokenAsync())
            {
                case ResultadoToken.SinConexion: return;                              // reintenta en el siguiente ciclo
                case ResultadoToken.SesionVencida: CambiarRequiereLogin(true); return;
            }
            CambiarRequiereLogin(false);

            huboTrabajo = true;
            Sincronizando = true;
            Cambio?.Invoke();

            var http = factory.CreateClient("Api");
            foreach (var r in pendientes)
                if (!await EnviarUnoAsync(http, r)) break;
        }
        catch (Exception)
        {
            // Nada se pierde: el registro sigue Pendiente y se reintenta
        }
        finally
        {
            if (huboTrabajo) { Sincronizando = false; Cambio?.Invoke(); }
            _candado.Release();
        }
    }

    // Devuelve false si hay que detener el recorrido (sin red o sesión vencida)
    // Devuelve false si hay que detener el recorrido (sin red o sesión vencida)
    private async Task<bool> EnviarUnoAsync(HttpClient http, RegistroLocal r)
    {
        var def = await store.GetAsync<PlantillaVigenteDto>(
            CatalogoService.Plantillas, r.VersionPlantillaId.ToString());
        if (def is null)
        {
            await ReintentarAsync(r, "Falta la plantilla en este equipo. Sincroniza los catálogos.");
            return true;
        }

        var plantilla = JsonNode.Parse(def.DefinicionJson)!;
        var respuestas = (JsonObject)JsonNode.Parse(r.RespuestasJson)!;

        // 1) El registro
        if (!r.CabeceraEnviada)
        {
            var dto = ExtractorRegistro.Crear(plantilla, respuestas, r.VersionPlantillaId,
                r.FechaDispositivoUtc ?? r.ActualizadoUtc);

            HttpResponseMessage resp;
            try { resp = await http.PutAsJsonAsync($"api/registros/{r.Id}", dto); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }

            using (resp)
            {
                var res = await ClasificarAsync(resp, r);
                if (res != Res.Ok) return res != Res.Detener;

                var confirmacion = await resp.Content.ReadFromJsonAsync<RegistroRespuestaDto>();
                if (confirmacion is not null) r.RevisionServidor = confirmacion.Revision;
            }

            r.CabeceraEnviada = true;
            await registros.GuardarAsync(r);
        }

        // 2) Fotos y firma, una por una (cada una se marca como subida al terminar)
        var locales = await media.ListarAsync(r.Id);
        foreach (var idAdj in MotorFormulario.IdsAdjuntos(plantilla, respuestas))
        {
            var meta = locales.FirstOrDefault(a => a.Id == idAdj);
            var bytes = meta is null ? null : meta.Subido ? [] : await media.LeerBytesAsync(idAdj);

            if (meta is null || bytes is null)
            {
                await RechazarAsync(r, "Falta una foto o firma en este equipo. Corrige el registro y vuelve a tomarla.");
                return true;
            }
            if (meta.Subido) continue;

            using var contenido = new ByteArrayContent(bytes);
            contenido.Headers.ContentType = new MediaTypeHeaderValue(meta.ContentType);
            var url = $"api/registros/{r.Id}/adjuntos/{idAdj}?tipo={meta.Tipo}&campo={Uri.EscapeDataString(meta.CampoRef)}";

            HttpResponseMessage rAdj;
            try { rAdj = await http.PutAsync(url, contenido); }
            catch (Exception e) when (e is HttpRequestException or TaskCanceledException) { return false; }

            using (rAdj)
            {
                var res = await ClasificarAsync(rAdj, r);
                if (res != Res.Ok) return res != Res.Detener;
            }
            await media.MarcarSubidoAsync(idAdj);
        }

        // 3) Todo entregado
        r.EstadoLocal = Estados.Enviado;
        r.EnviadoUtc = DateTime.UtcNow;
        r.UltimoError = null;
        r.ProximoIntentoUtc = null;
        r.ComentarioRevisor = null;   // la observación ya fue atendida
        r.RevisorNombre = null;
        r.EstadoServidor = null;      // se vuelve a consultar
        await registros.GuardarAsync(r);
        return true;
    }

    private async Task<Res> ClasificarAsync(HttpResponseMessage resp, RegistroLocal r)
    {
        if (resp.IsSuccessStatusCode) return Res.Ok;

        if (resp.StatusCode == HttpStatusCode.Unauthorized)
        {
            auth.InvalidarToken();   // el próximo ciclo renueva con el refresh token
            return Res.Detener;
        }

        // Rechazo definitivo: reintentar no sirve, el técnico debe corregir
        if (resp.StatusCode is HttpStatusCode.BadRequest or HttpStatusCode.UnprocessableEntity
            or HttpStatusCode.Forbidden or HttpStatusCode.RequestEntityTooLarge
            or HttpStatusCode.UnsupportedMediaType)
        {
            await RechazarAsync(r, await LeerMotivoAsync(resp));
            return Res.Rechazado;
        }

        // El servidor no conoce el registro: se vuelve a enviar completo
        if (resp.StatusCode == HttpStatusCode.NotFound) r.CabeceraEnviada = false;

        await ReintentarAsync(r, $"El servidor respondió {(int)resp.StatusCode}.");
        return Res.Reintentar;
    }

    private async Task RechazarAsync(RegistroLocal r, string motivo)
    {
        r.EstadoLocal = Estados.Error;
        r.UltimoError = motivo;
        await registros.GuardarAsync(r);
    }

    private async Task ReintentarAsync(RegistroLocal r, string motivo)
    {
        r.Intentos++;
        r.UltimoError = motivo;
        r.ProximoIntentoUtc = DateTime.UtcNow.AddSeconds(Math.Min(900, 15 * Math.Pow(2, r.Intentos - 1)));
        await registros.GuardarAsync(r);
    }

    private static async Task<string> LeerMotivoAsync(HttpResponseMessage resp)
    {
        if (resp.StatusCode == HttpStatusCode.Forbidden)
            return "No tienes permiso para enviar este registro.";

        var texto = await resp.Content.ReadAsStringAsync();
        try
        {
            var e = JsonSerializer.Deserialize<ErroresRespuesta>(texto, JsonSerializerOptions.Web);
            if (e?.Errores is { Count: > 0 } lista)
                return string.Join(" · ", lista.Take(5).Select(x => $"{x.Ruta}: {x.Mensaje}"));
        }
        catch (JsonException) { }

        return texto.Length > 200 ? texto[..200] : (texto == "" ? "El servidor rechazó el registro." : texto);
    }

    private void CambiarRequiereLogin(bool valor)
    {
        if (RequiereLogin == valor) return;
        RequiereLogin = valor;
        Cambio?.Invoke();
    }

    public void Dispose() => _timer?.Dispose();

    public async Task ActualizarEstadosAsync(bool forzar = false)
    {
        if (!forzar && DateTime.UtcNow - _ultimaConsultaEstados < TimeSpan.FromMinutes(2)) return;
        if (!await _candadoEstados.WaitAsync(0)) return;
        try
        {
            if (!red.HayConexion) return;
            if (await auth.AsegurarTokenAsync() != ResultadoToken.Ok) return;

            var http = factory.CreateClient("Api");
            var remotos = await http.GetFromJsonAsync<List<RegistroEstadoDto>>("api/registros/mios") ?? [];
            _ultimaConsultaEstados = DateTime.UtcNow;

            await registros.GuardarHistorialAsync(remotos);
            await registros.AplicarEstadosAsync(remotos);
            Cambio?.Invoke();   // la pantalla de inicio se redibuja con el historial nuevo
        }
        catch (Exception)
        {
            // Sin red o error del servidor: se reintenta en el siguiente ciclo
        }
        finally { _candadoEstados.Release(); }
    }
}