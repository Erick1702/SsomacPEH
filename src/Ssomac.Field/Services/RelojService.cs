using Microsoft.JSInterop;

namespace Ssomac.Field.Services;

public class RelojService(IJSRuntime js)
{
    private IJSObjectReference? _mod;
    private async ValueTask<IJSObjectReference> Mod() =>
        _mod ??= await js.InvokeAsync<IJSObjectReference>("import", "./js/util.js");

    public async Task<string> HoyAsync() =>
        await (await Mod()).InvokeAsync<string>("fechaHoy");

    public async Task<string> FormatearAsync(DateTime utc) =>
        await (await Mod()).InvokeAsync<string>("formatear",
            DateTime.SpecifyKind(utc, DateTimeKind.Utc).ToString("O"));

    public async Task<string> HoraAsync() =>
    await (await Mod()).InvokeAsync<string>("horaAhora");
}