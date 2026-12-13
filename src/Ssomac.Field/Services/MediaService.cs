using Microsoft.JSInterop;

namespace Ssomac.Field.Services;

public class AdjuntoMeta
{
    public Guid Id { get; set; }
    public Guid RegistroId { get; set; }
    public string CampoRef { get; set; } = "";
    public string Tipo { get; set; } = "Foto";
    public string ContentType { get; set; } = "image/jpeg";
    public long Tamano { get; set; }
    public bool Subido { get; set; }
    public DateTime CreadoUtc { get; set; }
}

public class MediaService(IJSRuntime js)
{
    private IJSObjectReference? _mod;
    private async ValueTask<IJSObjectReference> Mod() =>
        _mod ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/media.js");

    public async Task<bool> GuardarFotoAsync(string inputId, Guid id, Guid registroId, string campoRef) =>
        await (await Mod()).InvokeAsync<bool>("guardarFoto", inputId, id, registroId, campoRef);

    public async Task IniciarFirmaAsync(string canvasId) =>
        await (await Mod()).InvokeVoidAsync("iniciarFirma", canvasId);

    public async Task LimpiarFirmaAsync(string canvasId) =>
        await (await Mod()).InvokeVoidAsync("limpiarFirma", canvasId);

    public async Task<bool> FirmaVaciaAsync(string canvasId) =>
        await (await Mod()).InvokeAsync<bool>("firmaVacia", canvasId);

    public async Task GuardarFirmaAsync(string canvasId, Guid id, Guid registroId, string campoRef) =>
        await (await Mod()).InvokeVoidAsync("guardarFirma", canvasId, id, registroId, campoRef);

    public async Task<string?> UrlAsync(string id) =>
        await (await Mod()).InvokeAsync<string?>("urlObjeto", id);

    public async Task LiberarUrlAsync(string url) =>
        await (await Mod()).InvokeVoidAsync("liberarUrl", url);

    public async Task<List<AdjuntoMeta>> ListarAsync(Guid registroId) =>
        await (await Mod()).InvokeAsync<List<AdjuntoMeta>>("listarAdjuntos", registroId) ?? [];

    public async Task<byte[]?> LeerBytesAsync(Guid id) =>
        await (await Mod()).InvokeAsync<byte[]?>("leerBytes", id);

    public async Task MarcarSubidoAsync(Guid id) =>
        await (await Mod()).InvokeVoidAsync("marcarSubido", id);

    public async Task EliminarAsync(IEnumerable<Guid> ids)
    {
        var lista = ids.ToList();
        if (lista.Count > 0) await (await Mod()).InvokeVoidAsync("eliminar", lista);
    }

    public async Task EliminarDeRegistroAsync(Guid registroId) =>
        await (await Mod()).InvokeVoidAsync("eliminarDeRegistro", registroId);

    public async Task GuardarDescargadoAsync(Guid id, Guid registroId, string campoRef,
    string tipo, string contentType, byte[] bytes) =>
    await (await Mod()).InvokeVoidAsync("guardarDescargado", id, registroId, campoRef, tipo, contentType, bytes);

    public async Task<List<AdjuntoMeta>> ListarTodosAsync() =>
    await (await Mod()).InvokeAsync<List<AdjuntoMeta>>("listarTodosMeta") ?? [];

    public async Task<double[]?> EspacioAsync() =>
        await (await Mod()).InvokeAsync<double[]?>("espacio");
}

