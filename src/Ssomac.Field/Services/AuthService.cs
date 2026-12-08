using System.Net;
using System.Net.Http.Json;
using Ssomac.Shared.Auth;

namespace Ssomac.Field.Services;

public class SesionLocal
{
    public string Token { get; set; } = "";
    public DateTime ExpiraUtc { get; set; }
    public string RefreshToken { get; set; } = "";
    public DateTime RefreshExpiraUtc { get; set; }
    public Guid UsuarioId { get; set; }
    public string NombreCompleto { get; set; } = "";
    public string[] Roles { get; set; } = [];
}

public enum ResultadoToken { Ok, SinConexion, SesionVencida }

public class AuthService(IOfflineStore store, IHttpClientFactory factory)
{
    private const string Clave = "sesion";
    private readonly SemaphoreSlim _candado = new(1, 1);

    public SesionLocal? Actual { get; private set; }
    public string? MensajeSesion { get; private set; }   // por qué se cerró la sesión (se muestra en el login)
    public event Action? Cambio;

    // Hay sesión mientras el refresh token no haya vencido (aunque el token de acceso sí)
    public bool EstaAutenticado => Actual is not null && Actual.RefreshExpiraUtc > DateTime.UtcNow;
    public bool TokenVigente => Actual is not null && Actual.ExpiraUtc > DateTime.UtcNow.AddSeconds(30);

    public async Task InicializarAsync()
    {
        Actual ??= await store.GetKvAsync<SesionLocal>(Clave);
        if (Actual is not null && !EstaAutenticado)
            await CerrarLocalAsync("Tu sesión venció. Inicia sesión; tus registros pendientes se conservan.");
    }

    public async Task<(bool Ok, string? Error)> LoginAsync(string usuario, string password)
    {
        try
        {
            var http = factory.CreateClient("ApiAnon");
            using var resp = await http.PostAsJsonAsync("api/auth/login", new LoginRequest(usuario.Trim(), password));

            if (resp.StatusCode == HttpStatusCode.Unauthorized)
                return (false, "Usuario o contraseña incorrectos.");
            if ((int)resp.StatusCode == 423)
                return (false, "Cuenta bloqueada por intentos fallidos. Espera 15 minutos o pide a SSOMAC que la desbloquee.");
            if (!resp.IsSuccessStatusCode)
                return (false, "El servidor no pudo procesar la solicitud.");

            await GuardarAsync((await resp.Content.ReadFromJsonAsync<LoginResponse>())!);
            Cambio?.Invoke();
            return (true, null);
        }
        catch (HttpRequestException)
        {
            return (false, "Sin conexión. El inicio de sesión requiere internet; después podrás trabajar sin red.");
        }
    }

    // Devuelve un token válido, renovándolo si hace falta. Una sola renovación a la vez.
    public async Task<ResultadoToken> AsegurarTokenAsync(CancellationToken ct = default)
    {
        if (Actual is null) return ResultadoToken.SesionVencida;
        if (TokenVigente) return ResultadoToken.Ok;

        await _candado.WaitAsync(ct);
        try
        {
            if (Actual is null) return ResultadoToken.SesionVencida;
            if (TokenVigente) return ResultadoToken.Ok;   // otro proceso ya lo renovó mientras esperábamos

            if (Actual.RefreshExpiraUtc <= DateTime.UtcNow)
            {
                await CerrarLocalAsync("Tu sesión venció. Inicia sesión; tus registros pendientes se conservan.");
                return ResultadoToken.SesionVencida;
            }

            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            cts.CancelAfter(TimeSpan.FromSeconds(15));
            try
            {
                var http = factory.CreateClient("ApiAnon");
                using var resp = await http.PostAsJsonAsync("api/auth/refresh",
                    new RefreshRequest(Actual.RefreshToken), cts.Token);

                if (resp.StatusCode == HttpStatusCode.Unauthorized)
                {
                    await CerrarLocalAsync("Tu sesión ya no es válida. Inicia sesión; tus registros pendientes se conservan.");
                    return ResultadoToken.SesionVencida;
                }
                if (!resp.IsSuccessStatusCode) return ResultadoToken.SinConexion;   // 5xx: reintentar luego

                var r = await resp.Content.ReadFromJsonAsync<LoginResponse>(cts.Token);
                if (r is null) return ResultadoToken.SinConexion;

                await GuardarAsync(r);
                return ResultadoToken.Ok;
            }
            catch (Exception e) when (e is HttpRequestException or OperationCanceledException)
            {
                return ResultadoToken.SinConexion;
            }
        }
        finally { _candado.Release(); }
    }

    // Si el servidor responde 401 con un token que creíamos vigente (p. ej. reloj desajustado)
    public void InvalidarToken()
    {
        if (Actual is not null) Actual.ExpiraUtc = DateTime.MinValue;
    }

    public async Task CerrarSesionAsync()
    {
        var rt = Actual?.RefreshToken;
        await CerrarLocalAsync(null);
        if (!string.IsNullOrEmpty(rt)) _ = RevocarEnServidorAsync(rt);   // sin esperar: puede no haber red
    }

    private async Task RevocarEnServidorAsync(string refreshToken)
    {
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(5));
            await factory.CreateClient("ApiAnon")
                .PostAsJsonAsync("api/auth/logout", new RefreshRequest(refreshToken), cts.Token);
        }
        catch { /* sin red: el token vencerá solo */ }
    }

    private async Task GuardarAsync(LoginResponse r)
    {
        Actual = new SesionLocal
        {
            Token = r.Token,
            ExpiraUtc = r.ExpiraUtc,
            RefreshToken = r.RefreshToken,
            RefreshExpiraUtc = r.RefreshExpiraUtc,
            UsuarioId = r.UsuarioId,
            NombreCompleto = r.NombreCompleto,
            Roles = r.Roles
        };
        MensajeSesion = null;
        await store.SetKvAsync(Clave, Actual);
    }

    // Solo borra la sesión: los registros pendientes quedan intactos
    private async Task CerrarLocalAsync(string? mensaje)
    {
        Actual = null;
        MensajeSesion = mensaje;
        await store.RemoveKvAsync(Clave);
        Cambio?.Invoke();
    }
}

public class AuthHeaderHandler(AuthService auth) : DelegatingHandler
{
    protected override async Task<HttpResponseMessage> SendAsync(
        HttpRequestMessage request, CancellationToken ct)
    {
        var ruta = request.RequestUri?.AbsolutePath ?? "";
        var anonima = ruta.StartsWith("/api/auth/", StringComparison.OrdinalIgnoreCase)
                   || ruta.StartsWith("/api/health", StringComparison.OrdinalIgnoreCase);

        if (!anonima && await auth.AsegurarTokenAsync(ct) == ResultadoToken.Ok && auth.Actual is { } s)
            request.Headers.Authorization = new("Bearer", s.Token);

        return await base.SendAsync(request, ct);
    }
}