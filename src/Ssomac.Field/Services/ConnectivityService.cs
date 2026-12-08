using Microsoft.JSInterop;

namespace Ssomac.Field.Services;

public class ConnectivityService(IJSRuntime js, IHttpClientFactory factory) : IDisposable
{
    private DotNetObjectReference<ConnectivityService>? _ref;
    private Timer? _timer;
    private bool _iniciado;

    public bool HayConexion { get; private set; } = true;
    public event Action? Cambio;

    public async Task IniciarAsync()
    {
        if (_iniciado) return;
        _iniciado = true;

        var mod = await js.InvokeAsync<IJSObjectReference>("import", "./js/connectivity.js");
        _ref = DotNetObjectReference.Create(this);
        await mod.InvokeAsync<bool>("registrar", _ref);

        await VerificarAsync();
        _timer = new Timer(async _ => await VerificarAsync(), null,
            TimeSpan.FromSeconds(30), TimeSpan.FromSeconds(30));
    }

    [JSInvokable]
    public Task AlCambiarRed(bool online) => VerificarAsync();

    // navigator.onLine solo dice si hay red; el ping confirma que llegamos a la API
    public async Task<bool> VerificarAsync()
    {
        var ok = false;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            var http = factory.CreateClient("Api");
            using var resp = await http.GetAsync($"api/health?t={DateTime.UtcNow.Ticks}",
                HttpCompletionOption.ResponseHeadersRead, cts.Token);
            ok = resp.IsSuccessStatusCode;
        }
        catch { ok = false; }

        if (ok != HayConexion)
        {
            HayConexion = ok;
            Cambio?.Invoke();
        }
        return ok;
    }

    public void Dispose()
    {
        _timer?.Dispose();
        _ref?.Dispose();
    }
}