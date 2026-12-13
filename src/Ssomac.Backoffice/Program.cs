using Hangfire;
using Hangfire.PostgreSql;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using MudBlazor.Services;
using Ssomac.Backoffice.Components;
using Ssomac.Backoffice.Services;
using Ssomac.Infrastructure;
using Ssomac.Infrastructure.Persistence;
using Ssomac.Infrastructure.Storage;
using Ssomac.Shared;


var builder = WebApplication.CreateBuilder(args);

builder.Services.AddRazorComponents().AddInteractiveServerComponents();
builder.Services.AddMudServices();
builder.Services.AddCascadingAuthenticationState();

builder.Services.AddSsomacDb(builder.Configuration.GetConnectionString("Default")!);

var storage = builder.Configuration["Storage:Path"]
    ?? throw new InvalidOperationException("Falta Storage:Path en la configuración.");
builder.Services.AddSingleton(new AlmacenArchivos(storage));

builder.Services.AddAuthentication(IdentityConstants.ApplicationScheme).AddIdentityCookies();
builder.Services.AddIdentityCore<AppUser>(o =>
{
    o.Password.RequiredLength = 8;
    o.Lockout.MaxFailedAccessAttempts = 5;
    o.Lockout.DefaultLockoutTimeSpan = TimeSpan.FromMinutes(15);
})
    .AddRoles<IdentityRole<Guid>>()
    .AddEntityFrameworkStores<AppDbContext>()
    .AddSignInManager()
    .AddDefaultTokenProviders();

// La cookie se revalida cada minuto contra el security stamp (desactivación, cambio de rol o clave)
builder.Services.Configure<SecurityStampValidatorOptions>(o => o.ValidationInterval = TimeSpan.FromMinutes(1));

builder.Services.ConfigureApplicationCookie(o =>
{
    o.LoginPath = "/login";
    o.ExpireTimeSpan = TimeSpan.FromHours(8);
    o.SlidingExpiration = true;
    o.Cookie.HttpOnly = true;
    o.Cookie.SameSite = SameSiteMode.Lax;
    o.Cookie.SecurePolicy = CookieSecurePolicy.Always;
});

// 👇 AQUÍ: llaves de cifrado persistentes (si no, cada redespliegue cierra todas las sesiones)
var dpRuta = builder.Configuration["DataProtection:Path"];
if (!string.IsNullOrWhiteSpace(dpRuta))
    builder.Services.AddDataProtection()
        .SetApplicationName("ssomac-backoffice")
        .PersistKeysToFileSystem(new DirectoryInfo(dpRuta));



builder.Services.AddAuthorizationBuilder()
    .AddPolicy(Politicas.Consulta, p => p.RequireRole(Roles.Ssomac, Roles.Supervisor, Roles.Admin))
    .AddPolicy(Politicas.Revisor, p => p.RequireRole(Roles.Ssomac, Roles.Admin))
.AddPolicy(Politicas.Admin, p => p.RequireRole(Roles.Admin));

builder.Services.AddScoped<RevisionService>();
builder.Services.AddScoped<FiltroBandejaState>();
builder.Services.AddScoped<AccionesService>();

builder.Services.AddScoped<UsuariosService>();
builder.Services.AddScoped<PdfService>();
QuestPDF.Settings.License = QuestPDF.Infrastructure.LicenseType.Community;

builder.Services.AddScoped<ActivosService>();
builder.Services.AddScoped<ImportadorActivos>();
builder.Services.AddScoped<AlertasService>();

builder.Services.AddScoped<VehiculosService>();

builder.Services.AddScoped<CumplimientoService>();
builder.Services.AddScoped<VencimientosService>();

builder.Services.AddHangfire(c => c
    .SetDataCompatibilityLevel(Hangfire.CompatibilityLevel.Version_180)
    .UseSimpleAssemblyNameTypeSerializer()
    .UseRecommendedSerializerSettings()
    .UsePostgreSqlStorage(o => o.UseNpgsqlConnection(builder.Configuration.GetConnectionString("Default")!)));
builder.Services.AddHangfireServer();

var app = builder.Build();

// Configure the HTTP request pipeline.
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Error", createScopeForErrors: true);
   
    // The default HSTS value is 30 days. You may want to change this for production scenarios, see https://aka.ms/aspnetcore-hsts.
    app.UseHsts();
}
//app.UseStatusCodePagesWithReExecute("/not-found", createScopeForStatusCodePages: true);
//


if (app.Environment.IsDevelopment()) app.UseHttpsRedirection();
app.UseAuthentication();
app.UseAuthorization();
app.UseAntiforgery();

app.MapStaticAssets();
app.MapRazorComponents<App>().AddInteractiveServerRenderMode();

app.MapPost("/cuenta/salir", async (SignInManager<AppUser> sm) =>
{
    await sm.SignOutAsync();
    return Results.Redirect("/login");
});

// Fotos y firmas: solo con sesión, y solo las que pertenecen al registro indicado
app.MapGet("/archivos/{registroId:guid}/{adjuntoId:guid}", async (
    Guid registroId, Guid adjuntoId, IDbContextFactory<AppDbContext> factory,
    AlmacenArchivos almacen, HttpContext http, CancellationToken ct) =>
{
    await using var db = await factory.CreateDbContextAsync(ct);
    var a = await db.Adjuntos.AsNoTracking()
        .FirstOrDefaultAsync(x => x.Id == adjuntoId && x.RegistroId == registroId, ct);
    if (a is null) return Results.NotFound();

    var stream = almacen.Abrir(a.Ruta);
    if (stream is null) return Results.NotFound();

    http.Response.Headers.CacheControl = "private, max-age=86400";   // el archivo nunca cambia
    http.Response.Headers.XContentTypeOptions = "nosniff";
    return Results.File(stream, a.ContentType);
}).RequireAuthorization(Politicas.Consulta);

app.MapGet("/registros/{id:guid}/pdf", async (Guid id, PdfService pdf, HttpContext http, CancellationToken ct) =>
{
    var r = await pdf.GenerarAsync(id, ct);
    if (r is null) return Results.NotFound();
    if (r.Bytes is null) return Results.BadRequest(r.Error);
    http.Response.Headers.ContentDisposition = $"inline; filename=\"{r.Nombre}\"";
    return Results.File(r.Bytes, "application/pdf");
}).RequireAuthorization(Politicas.Consulta);

app.MapHangfireDashboard("/hangfire", new DashboardOptions
{
    Authorization = [new SoloAdminDashboard()]   // solo el rol Admin
});

app.Services.GetRequiredService<IRecurringJobManager>().AddOrUpdate<AlertasService>(
    "alertas-diarias",
    s => s.EnviarResumenAsync(CancellationToken.None),
    "0 7 * * *",   // todos los días a las 7:00, hora de Lima
    new RecurringJobOptions { TimeZone = AlertasService.ZonaLima() });

app.MapGet("/activos/etiquetas", async (string? texto, bool? inactivos, Guid? id,
    ActivosService svc, HttpContext http, CancellationToken ct) =>
{
    List<FilaActivo> items;
    if (id is { } g)
    {
        var uno = await svc.ObtenerAsync(g, ct);
        items = uno is null ? [] : [uno];
    }
    else items = await svc.ListarAsync(new FiltroActivo(texto, inactivos ?? false), ct);

    if (items.Count == 0) return Results.NotFound("No hay extintores para imprimir.");
    if (items.Count > 300) return Results.BadRequest("Son demasiadas etiquetas (máximo 300 por PDF). Filtra la lista.");

    var bytes = EtiquetasPdf.Generar(items);
    http.Response.Headers.ContentDisposition = "inline; filename=\"etiquetas-qr.pdf\"";
    return Results.File(bytes, "application/pdf");
}).RequireAuthorization(Politicas.Consulta);

app.MapGet("/activos/plantilla.xlsx", () => Results.File(ImportadorActivos.Plantilla(),
    "application/vnd.openxmlformats-officedocument.spreadsheetml.sheet", "plantilla-extintores.xlsx"))
    .RequireAuthorization(Politicas.Revisor);

app.MapGet("/vehiculos/etiquetas", async (Guid id, VehiculosService svc, HttpContext http, CancellationToken ct) =>
{
    var v = await svc.ObtenerAsync(id, ct);
    if (v is null) return Results.NotFound();
    var fila = new FilaActivo(v.Id, v.Placa, $"{v.Datos.Marca} {v.Datos.Modelo}".Trim(),
        new DatosExtintor(null, null, null, null), null, true);
    http.Response.Headers.ContentDisposition = "inline; filename=\"etiqueta-vehiculo.pdf\"";
    return Results.File(EtiquetasPdf.Generar([fila]), "application/pdf");
}).RequireAuthorization(Politicas.Consulta);

app.Run();
